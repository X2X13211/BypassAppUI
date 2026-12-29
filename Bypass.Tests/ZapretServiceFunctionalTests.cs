using System.Net;
using System.Net.Http;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;

namespace Bypass.Tests;

public sealed class ZapretServiceFunctionalTests
{
    [Fact]
    public void ExtractWinwsArguments_ResolvesMultilineCaretAndVariables()
    {
        using var temp = new TempDirectoryScope();
        var root = temp.SubPath("zapret-2.0.0");
        Directory.CreateDirectory(root);

        var batPath = Path.Combine(root, "general (ALT).bat");
        File.WriteAllText(batPath, """
            @echo off
            rem "%BIN%winws2.exe" should be ignored
            :: "%BIN%winws2.exe" also ignored
            start "zapret: %~n0" /min "%BIN%winws2.exe" --wf-tcp-out=80,443,%GameFilterTCP% --wf-udp-out=443,%GameFilterUDP% %YoutubeWSOptions% ^

            --lua-init=@"%LUA%blobs.lua" ^
            %YoutubeWSProfile% ^
            --hostlist="%LISTS%list-general.txt" --hostlist-exclude="%~dp0lists\list-exclude.txt"
            """);

        var args = ZapretStrategyParser.ExtractWinwsArguments(batPath, root);

        Assert.Contains("--wf-tcp-out=80,443,12", args);
        Assert.Contains("--wf-udp-out=443,12", args);
        Assert.Contains($"--lua-init=@\"{Path.Combine(root, "lua")}{Path.DirectorySeparatorChar}blobs.lua\"", args);
        Assert.Contains($"--hostlist=\"{Path.Combine(root, "lists")}{Path.DirectorySeparatorChar}list-general.txt\"", args);
        Assert.Contains($"--hostlist-exclude=\"{root}{Path.DirectorySeparatorChar}lists\\list-exclude.txt\"", args);
        Assert.DoesNotContain("%BIN%", args);
        Assert.DoesNotContain("%YoutubeWSProfile%", args);
        Assert.DoesNotContain("should be ignored", args);
    }

    [Fact]
    public void EnsureUserListFilesExist_CreatesAllMissingUserLists()
    {
        using var temp = new TempDirectoryScope();
        var root = temp.SubPath("zapret");
        var lists = Path.Combine(root, "lists");
        Directory.CreateDirectory(lists);

        ZapretStrategyParser.EnsureUserListFilesExist(root);

        Assert.True(File.Exists(Path.Combine(lists, "list-general-user.txt")));
        Assert.True(File.Exists(Path.Combine(lists, "list-exclude-user.txt")));
        Assert.True(File.Exists(Path.Combine(lists, "ipset-exclude-user.txt")));
    }

    [Fact]
    public async Task DownloadAndInstallAsync_DownloadsArchiveAndSwitchesAwayFromCustomFolderWithoutDeletingCustomFolder()
    {
        using var temp = new TempDirectoryScope();
        var appData = temp.SubPath("AppData");
        var customDir = temp.SubPath("DesktopZapretCustom");
        Directory.CreateDirectory(Path.Combine(customDir, "bin"));
        File.WriteAllText(Path.Combine(customDir, "general.bat"), "custom strategy");
        File.WriteAllText(Path.Combine(customDir, "bin", "winws2.exe"), "custom exe");

        var zipBytes = ZapretArchiveBuilder.BuildZapretArchiveBytes("zapret-discord-youtube-2.0.0");
        var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Bytes(HttpStatusCode.OK, zipBytes));
        using var httpClient = new HttpClient(handler);

        var settings = new InMemorySettingsStore();
        settings.Set("ZapretCustomFolder", customDir);

        var driver = new FakeWinDivertDriverController();
        using var service = new ZapretService(appData, settings, driver, new NullAppLogger(), httpClient);

        Assert.Equal(customDir, service.CurrentDirectory);

        var progressReports = new List<double>();
        var release = new GitHubRelease { TagName = "2.0.0" };
        var asset = new GitHubAsset
        {
            Name = "zapret-discord-youtube-2.0.0.zip",
            Size = zipBytes.Length,
            BrowserDownloadUrl = "https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip"
        };

        var info = await service.DownloadAndInstallAsync(
            release,
            asset,
            new Progress<DownloadProgress>(p => progressReports.Add(p.Percentage)));

        Assert.Equal("2.0.0", info.TagName);
        Assert.True(Directory.Exists(customDir));
        Assert.True(File.Exists(Path.Combine(customDir, "general.bat")));
        Assert.NotEqual(customDir, service.CurrentDirectory);
        Assert.Equal(2, service.GetAvailableStrategies().Count);
        Assert.NotEmpty(progressReports);
    }

    [Fact]
    public async Task CheckConnectivityAsync_ReportsPerServiceReachability()
    {
        using var temp = new TempDirectoryScope();
        var handler = new FakeHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? string.Empty;
            if (url.IndexOf("youtube.com", StringComparison.OrdinalIgnoreCase) >= 0)
                return new HttpResponseMessage(HttpStatusCode.NoContent);

            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        using var probeClient = new HttpClient(handler);
        using var service = new ZapretService(
            temp.SubPath("AppData"),
            new InMemorySettingsStore(),
            new FakeWinDivertDriverController(),
            new NullAppLogger(),
            probeClient: probeClient);

        var result = await service.CheckConnectivityAsync();

        Assert.True(result.YouTubeOk);
        Assert.False(result.DiscordOk);
    }

    [Fact]
    public void LoadCustomConfigFolder_HandlesFullFolderAndPartialImport()
    {
        using var temp = new TempDirectoryScope();
        var appData = temp.SubPath("AppData");
        using var service = new ZapretService(
            appData,
            new InMemorySettingsStore(),
            new FakeWinDivertDriverController(),
            new NullAppLogger());

        // Invalid empty folder
        var emptyDir = temp.SubPath("Empty");
        Directory.CreateDirectory(emptyDir);
        var fail = service.LoadCustomConfigFolder(emptyDir);
        Assert.False(fail.Success);

        // Case 2: Partial folder with .bat and lists/*.txt
        var partialDir = temp.SubPath("Partial");
        Directory.CreateDirectory(Path.Combine(partialDir, "lists"));
        File.WriteAllText(Path.Combine(partialDir, "general (CUSTOM).bat"), "\"%BIN%winws2.exe\" --wf-tcp-out=443");
        File.WriteAllText(Path.Combine(partialDir, "lists", "list-custom.txt"), "example.com");

        var imported = service.LoadCustomConfigFolder(partialDir);
        Assert.True(imported.Success);
        Assert.Single(service.GetAvailableStrategies());
        Assert.True(File.Exists(Path.Combine(service.CurrentDirectory, "lists", "list-custom.txt")));
    }

    [Fact]
    public async Task StartStrategyAsync_WhenWinwsMissing_ThrowsFileNotFoundException()
    {
        using var temp = new TempDirectoryScope();
        var appData = temp.SubPath("AppData");
        var currentDir = Path.Combine(appData, "zapret", "current");
        Directory.CreateDirectory(currentDir);
        var bat = Path.Combine(currentDir, "general.bat");
        File.WriteAllText(bat, "\"%BIN%winws2.exe\" --wf-tcp-out=443");

        using var service = new ZapretService(
            appData,
            new InMemorySettingsStore(),
            new FakeWinDivertDriverController(),
            new NullAppLogger());

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            service.StartStrategyAsync(new AntigravityBypassUI.Core.Models.ZapretStrategy("general", bat)));
    }

    [Fact]
    public async Task FindAndStartFastestStrategyAsync_WhenAllCandidatesFailToStart_SurfacesStartupError()
    {
        using var temp = new TempDirectoryScope();
        var appData = temp.SubPath("AppData");
        var currentDir = Path.Combine(appData, "zapret", "current");
        Directory.CreateDirectory(Path.Combine(currentDir, "bin"));

        var bat1 = Path.Combine(currentDir, "general.bat");
        var bat2 = Path.Combine(currentDir, "general (ALT).bat");
        File.WriteAllText(bat1, "\"%BIN%winws2.exe\" --wf-tcp-out=443");
        File.WriteAllText(bat2, "\"%BIN%winws2.exe\" --wf-tcp-out=80,443");

        // Invalid non-PE binary so Process.Start throws Win32Exception on every candidate.
        File.WriteAllText(Path.Combine(currentDir, "bin", "winws2.exe"), "not a valid exe");

        using var service = new ZapretService(
            appData,
            new InMemorySettingsStore(),
            new FakeWinDivertDriverController(),
            new NullAppLogger());

        var strategies = service.GetAvailableStrategies();
        Assert.Equal(2, strategies.Count);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            service.FindAndStartFastestStrategyAsync(strategies, checkYouTube: true, checkDiscord: true));
    }
}
