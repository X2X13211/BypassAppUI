using System.Text;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;

namespace Bypass.Tests;

public sealed class ZapretPackageInstallerTests
{
    [Fact]
    public async Task InstallFromZip_UnwrapsTopDirectoryAndValidatesInstallation()
    {
        using var temp = new TempDirectoryScope();
        var rootDir = temp.SubPath("zapret");
        var currentDir = Path.Combine(rootDir, "current");
        var metadataPath = Path.Combine(rootDir, "installed.json");
        Directory.CreateDirectory(rootDir);

        var zipPath = temp.SubPath("zapret-2.0.0.zip");
        File.WriteAllBytes(zipPath, ZapretArchiveBuilder.BuildZapretArchiveBytes("zapret-discord-youtube-2.0.0"));

        var driver = new FakeWinDivertDriverController();
        var installer = new ZapretPackageInstaller(rootDir, currentDir, metadataPath, driver, new NullAppLogger());

        var release = new GitHubRelease { TagName = "2.0.0" };
        var asset = new GitHubAsset { Name = "zapret-2.0.0.zip" };

        var info = await installer.InstallFromZipAsync(zipPath, release, asset);

        Assert.Equal("2.0.0", info.TagName);
        Assert.Equal(1, driver.StopCalls);
        Assert.True(driver.LastKillAllFlag);
        Assert.True(File.Exists(Path.Combine(currentDir, "general.bat")));
        Assert.True(File.Exists(Path.Combine(currentDir, "bin", "winws2.exe")));
        Assert.False(Directory.Exists(Path.Combine(rootDir, "extract_tmp")));
        Assert.NotNull(installer.GetValidInstalledInfo());
    }

    [Fact]
    public async Task InstallFromZip_WhenWinDivert64SysIsLockedWithSameHash_SucceedsAndRestoresBrokenStrategies()
    {
        using var temp = new TempDirectoryScope();
        var rootDir = temp.SubPath("zapret");
        var currentDir = Path.Combine(rootDir, "current");
        var binDir = Path.Combine(currentDir, "bin");
        var metadataPath = Path.Combine(rootDir, "installed.json");
        Directory.CreateDirectory(binDir);

        // Simulate the exact broken state seen on user's machine: only WinDivert64.sys left and locked by kernel.
        var driverBytes = Encoding.ASCII.GetBytes("WINDIVERT_DRIVER_V2");
        var sysPath = Path.Combine(binDir, "WinDivert64.sys");
        File.WriteAllBytes(sysPath, driverBytes);

        // Before update, GetValidInstalledInfo MUST detect the installation is incomplete (returns null).
        File.WriteAllText(metadataPath, $"{{\"TagName\":\"2.0.0\",\"AssetName\":\"z.zip\",\"InstallDirectory\":\"{currentDir.Replace("\\", "\\\\")}\"}}");
        var driver = new FakeWinDivertDriverController { DriverRunning = true };
        var installer = new ZapretPackageInstaller(rootDir, currentDir, metadataPath, driver, new NullAppLogger());
        Assert.Null(installer.GetValidInstalledInfo());

        var zipPath = temp.SubPath("zapret-2.0.0.zip");
        File.WriteAllBytes(zipPath, ZapretArchiveBuilder.BuildZapretArchiveBytes("zapret-discord-youtube-2.0.0", winDivertSysBytes: driverBytes));

        // Hold an open handle on WinDivert64.sys so Directory.Move and File.Copy(overwrite) fail on that file.
        using (new FileStream(sysPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var info = await installer.InstallFromZipAsync(
                zipPath,
                new GitHubRelease { TagName = "2.0.0" },
                new GitHubAsset { Name = "zapret-2.0.0.zip" });

            Assert.Equal("2.0.0", info.TagName);
        }

        Assert.True(File.Exists(Path.Combine(currentDir, "general.bat")));
        Assert.True(File.Exists(Path.Combine(currentDir, "general (ALT).bat")));
        Assert.True(File.Exists(Path.Combine(currentDir, "bin", "winws2.exe")));
        Assert.NotNull(installer.GetValidInstalledInfo());
        Assert.False(Directory.Exists(Path.Combine(rootDir, "extract_tmp")));
    }

    [Fact]
    public async Task InstallFromZip_WhenWinDivert64SysIsLockedWithDifferentContent_PreservesExistingStrategiesAndThrowsDescriptiveError()
    {
        using var temp = new TempDirectoryScope();
        var rootDir = temp.SubPath("zapret");
        var currentDir = Path.Combine(rootDir, "current");
        var binDir = Path.Combine(currentDir, "bin");
        var metadataPath = Path.Combine(rootDir, "installed.json");
        Directory.CreateDirectory(binDir);

        var existingBat = Path.Combine(currentDir, "general.bat");
        var existingExe = Path.Combine(binDir, "winws2.exe");
        var sysPath = Path.Combine(binDir, "WinDivert64.sys");
        File.WriteAllText(existingBat, "existing strategy");
        File.WriteAllText(existingExe, "existing exe");
        File.WriteAllBytes(sysPath, Encoding.ASCII.GetBytes("OLD_WINDIVERT_V1"));

        var zipPath = temp.SubPath("zapret-new.zip");
        File.WriteAllBytes(zipPath, ZapretArchiveBuilder.BuildZapretArchiveBytes(
            "zapret-discord-youtube-2.0.0",
            winDivertSysBytes: Encoding.ASCII.GetBytes("NEW_WINDIVERT_V2")));

        var driver = new FakeWinDivertDriverController { DriverRunning = true };
        var installer = new ZapretPackageInstaller(rootDir, currentDir, metadataPath, driver, new NullAppLogger());

        using (new FileStream(sysPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var ex = await Assert.ThrowsAsync<IOException>(() =>
                installer.InstallFromZipAsync(
                    zipPath,
                    new GitHubRelease { TagName = "2.0.0" },
                    new GitHubAsset { Name = "zapret-new.zip" }));

            Assert.Contains("WinDivert64.sys", ex.Message);
            Assert.Contains("WinDivert", ex.Message);
        }

        // Critical guarantee: existing strategies MUST NOT be wiped when update aborts!
        Assert.True(File.Exists(existingBat));
        Assert.Equal("existing strategy", File.ReadAllText(existingBat));
        Assert.True(File.Exists(existingExe));
        Assert.False(Directory.Exists(Path.Combine(rootDir, "extract_tmp")));
    }

    [Fact]
    public async Task InstallFromZip_WithZipSlipTraversal_ThrowsInvalidDataException()
    {
        using var temp = new TempDirectoryScope();
        var rootDir = temp.SubPath("zapret");
        var currentDir = Path.Combine(rootDir, "current");
        var metadataPath = Path.Combine(rootDir, "installed.json");
        Directory.CreateDirectory(rootDir);

        var zipPath = temp.SubPath("evil.zip");
        File.WriteAllBytes(zipPath, ZapretArchiveBuilder.BuildZapretArchiveBytes("zapret-2.0.0", includeMaliciousZipSlipEntry: true));

        var installer = new ZapretPackageInstaller(rootDir, currentDir, metadataPath, new FakeWinDivertDriverController(), new NullAppLogger());

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            installer.InstallFromZipAsync(zipPath, new GitHubRelease { TagName = "2.0.0" }, new GitHubAsset { Name = "evil.zip" }));

        Assert.False(File.Exists(Path.Combine(temp.Path, "evil.txt")));
    }
}
