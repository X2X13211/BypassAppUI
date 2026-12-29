using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;

namespace Bypass.Tests;

public sealed class AppSelfUpdateServiceTests
{
    [Theory]
    [InlineData("1.0.3", "v2.0.0", true)]
    [InlineData("2.0.0", "v2.0.0", false)]
    [InlineData("2.0.0", "2.0.0", false)]
    [InlineData("2.0.0", "v1.0.3", false)]
    [InlineData("2.0.0-rc1", "v2.0.0", true)]
    [InlineData("2.0.0", "v2.0.1", true)]
    [InlineData("2.0.0", "v2.1", true)]
    [InlineData("2.0.0", "invalid-tag", false)]
    public void AppVersionComparer_ComparesVersionsCorrectly(string current, string remote, bool expectedNewer)
    {
        Assert.Equal(expectedNewer, AppVersionComparer.IsNewerVersion(current, remote));
    }

    [Fact]
    public void SelectSelfUpdateAsset_MatchesSingleFileFolderAndWin7Correctly()
    {
        using var temp = new TempDirectoryScope();
        var release = new GitHubRelease
        {
            TagName = "v2.0.0",
            Assets =
            [
                new GitHubAsset { Name = "Bypass.exe", BrowserDownloadUrl = "https://example.test/Bypass.exe" },
                new GitHubAsset { Name = "Bypass-win-x64.zip", BrowserDownloadUrl = "https://example.test/Bypass-win-x64.zip" },
                new GitHubAsset { Name = "Bypass-Win7.exe", BrowserDownloadUrl = "https://example.test/Bypass-Win7.exe" }
            ]
        };

        using var win7Updater = new AppSelfUpdateService(temp.SubPath("Win7Data"), new InMemorySettingsStore(), isWin7Edition: true, "1.0.3", new NullAppLogger());
        var (win7Asset, win7Kind) = win7Updater.SelectSelfUpdateAsset(release, isFolderInstall: false);
        Assert.Equal("Bypass-Win7.exe", win7Asset?.Name);
        Assert.Equal(SelfUpdatePackageKind.SingleFileExe, win7Kind);

        using var win10Updater = new AppSelfUpdateService(temp.SubPath("Win10Data"), new InMemorySettingsStore(), isWin7Edition: false, "1.0.3", new NullAppLogger());
        var (singleAsset, singleKind) = win10Updater.SelectSelfUpdateAsset(release, isFolderInstall: false);
        Assert.Equal("Bypass.exe", singleAsset?.Name);
        Assert.Equal(SelfUpdatePackageKind.SingleFileExe, singleKind);

        var (folderAsset, folderKind) = win10Updater.SelectSelfUpdateAsset(release, isFolderInstall: true);
        Assert.Equal("Bypass-win-x64.zip", folderAsset?.Name);
        Assert.Equal(SelfUpdatePackageKind.FolderArchiveZip, folderKind);
    }

    [Fact]
    public async Task CheckAndStageUpdate_ForSingleFileExe_DownloadsValidatesAndBuildsScript()
    {
        using var temp = new TempDirectoryScope();
        var appData = temp.SubPath("AppData");
        var targetExe = temp.SubPath("Portable", "Bypass.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(targetExe)!);
        File.WriteAllBytes(targetExe, BuildFakePeBytes());

        var newExeBytes = BuildFakePeBytes();
        var handler = new FakeHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? string.Empty;
            if (url.IndexOf("api.github.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return FakeHttpMessageHandler.Json(
                    HttpStatusCode.OK,
                    "{\"tag_name\":\"v2.0.0\",\"name\":\"Bypass v2.0.0\",\"assets\":[{\"name\":\"Bypass.exe\",\"size\":" + newExeBytes.Length + ",\"browser_download_url\":\"https://github.com/X2X13211/BypassAppUI/releases/download/v2.0.0/Bypass.exe\"},{\"name\":\"Bypass-win-x64.zip\",\"size\":100,\"browser_download_url\":\"https://github.com/X2X13211/BypassAppUI/releases/download/v2.0.0/Bypass-win-x64.zip\"}]}");
            }

            return FakeHttpMessageHandler.Bytes(HttpStatusCode.OK, newExeBytes);
        });

        using var client = new HttpClient(handler);
        using var service = new AppSelfUpdateService(appData, new InMemorySettingsStore(), isWin7Edition: false, "1.0.3", new NullAppLogger(), client);

        var check = await service.CheckForUpdateAsync(targetExe);
        Assert.True(check.UpdateAvailable);
        Assert.Equal(SelfUpdatePackageKind.SingleFileExe, check.PackageKind);
        Assert.Equal("Bypass.exe", check.Asset!.Name);

        var staged = await service.DownloadAndStageUpdateAsync(check.Release!, check.Asset, check.PackageKind, targetExe);
        Assert.True(File.Exists(staged.StagedPath));

        var scriptPath = service.PrepareAndLaunchUpdater(staged, currentProcessId: 99999, launch: false);
        Assert.True(File.Exists(scriptPath));
        var script = File.ReadAllText(scriptPath);
        Assert.Contains($"copy /Y \"{staged.StagedPath}\" \"{targetExe}\"", script);
        Assert.Contains($"start \"\" \"{targetExe}\"", script);

        service.CleanupStaleArtifacts();
        Assert.False(File.Exists(scriptPath));
        Assert.False(File.Exists(staged.StagedPath));
    }

    [Fact]
    public async Task CheckAndStageUpdate_ForFolderInstall_SelectsZipAndExtractsCleanly()
    {
        using var temp = new TempDirectoryScope();
        var appData = temp.SubPath("AppData");
        var appDir = temp.SubPath("InstallDir");
        Directory.CreateDirectory(appDir);
        var targetExe = Path.Combine(appDir, "Bypass.exe");
        File.WriteAllBytes(targetExe, BuildFakePeBytes());
        File.WriteAllText(Path.Combine(appDir, "Bypass.dll"), "folder-marker");

        var zipBytes = BuildFakeFolderZip(BuildFakePeBytes());
        var handler = new FakeHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? string.Empty;
            if (url.IndexOf("api.github.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return FakeHttpMessageHandler.Json(
                    HttpStatusCode.OK,
                    "{\"tag_name\":\"v2.0.0\",\"name\":\"Bypass v2.0.0\",\"assets\":[{\"name\":\"Bypass.exe\",\"size\":100,\"browser_download_url\":\"https://example.test/Bypass.exe\"},{\"name\":\"Bypass-win-x64.zip\",\"size\":" + zipBytes.Length + ",\"browser_download_url\":\"https://example.test/Bypass-win-x64.zip\"}]}");
            }

            return FakeHttpMessageHandler.Bytes(HttpStatusCode.OK, zipBytes);
        });

        using var client = new HttpClient(handler);
        using var service = new AppSelfUpdateService(appData, new InMemorySettingsStore(), isWin7Edition: false, "1.0.3", new NullAppLogger(), client);

        var check = await service.CheckForUpdateAsync(targetExe);
        Assert.True(check.UpdateAvailable);
        Assert.Equal(SelfUpdatePackageKind.FolderArchiveZip, check.PackageKind);

        var staged = await service.DownloadAndStageUpdateAsync(check.Release!, check.Asset!, check.PackageKind, targetExe);
        Assert.True(File.Exists(Path.Combine(staged.StagedPath, "Bypass.exe")));

        var scriptPath = service.PrepareAndLaunchUpdater(staged, currentProcessId: 12345, launch: false);
        var script = File.ReadAllText(scriptPath);
        Assert.Contains($"robocopy \"{staged.StagedPath}\" \"{appDir}\"", script);
    }

    [Fact]
    public async Task DownloadAndStageUpdate_RejectsCorruptNonPeExecutable()
    {
        using var temp = new TempDirectoryScope();
        var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Bytes(HttpStatusCode.OK, Encoding.UTF8.GetBytes("<html>Not Found</html>")));
        using var client = new HttpClient(handler);
        using var service = new AppSelfUpdateService(temp.SubPath("AppData"), new InMemorySettingsStore(), isWin7Edition: true, "1.0.3", new NullAppLogger(), client);

        var release = new GitHubRelease { TagName = "v2.0.0" };
        var asset = new GitHubAsset { Name = "Bypass-Win7.exe", BrowserDownloadUrl = "https://example.test/Bypass-Win7.exe" };

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAndStageUpdateAsync(release, asset, SelfUpdatePackageKind.SingleFileExe, temp.SubPath("Bypass-Win7.exe")));
    }

    private static byte[] BuildFakePeBytes()
    {
        var bytes = new byte[2048];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        return bytes;
    }

    private static byte[] BuildFakeFolderZip(byte[] exeBytes)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var exeEntry = archive.CreateEntry("Bypass.exe");
            using (var s = exeEntry.Open())
                s.Write(exeBytes, 0, exeBytes.Length);

            var dllEntry = archive.CreateEntry("Bypass.dll");
            using (var s = dllEntry.Open())
            {
                var d = Encoding.UTF8.GetBytes("dll");
                s.Write(d, 0, d.Length);
            }
        }

        return ms.ToArray();
    }
}
