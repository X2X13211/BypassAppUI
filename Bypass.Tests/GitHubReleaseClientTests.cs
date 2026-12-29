using System.Net;
using System.Net.Http;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;

namespace Bypass.Tests;

public sealed class GitHubReleaseClientTests
{
    [Fact]
    public void GitHubUrlParser_ParsesRepoAndTagCorrectly()
    {
        Assert.True(GitHubUrlParser.TryParseRepo("https://github.com/Flowseal/zapret-discord-youtube/releases", out var owner, out var repo));
        Assert.Equal("Flowseal", owner);
        Assert.Equal("zapret-discord-youtube", repo);

        Assert.True(GitHubUrlParser.TryParseRepo("https://www.github.com/X2X13211/BypassAppUI.git", out owner, out repo));
        Assert.Equal("X2X13211", owner);
        Assert.Equal("BypassAppUI", repo);

        Assert.False(GitHubUrlParser.TryParseRepo("https://gitlab.com/foo/bar", out _, out _));
        Assert.Equal("v1.0.2", GitHubUrlParser.ExtractTagFromReleaseUrl("https://github.com/X2X13211/BypassAppUI/releases/tag/v1.0.2?foo=1"));
    }

    [Fact]
    public void JsonCodec_RoundTripsGitHubReleaseAcrossTargetFrameworks()
    {
        const string sampleJson = """
            {
              "tag_name": "2.0.0",
              "name": "2.0.0",
              "body": "Release notes",
              "published_at": "2026-12-03T11:34:31+00:00",
              "prerelease": false,
              "assets": [
                {
                  "name": "zapret-discord-youtube-2.0.0.zip",
                  "size": 1795254,
                  "browser_download_url": "https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip",
                  "content_type": "application/zip"
                }
              ]
            }
            """;

        var parsed = JsonCodec.DeserializeGitHubRelease(sampleJson);
        Assert.NotNull(parsed);
        Assert.Equal("2.0.0", parsed!.TagName);
        Assert.Single(parsed.Assets);
        Assert.Equal(1795254, parsed.Assets[0].Size);
        Assert.Equal(2026, parsed.PublishedAt.Year);

        var serialized = JsonCodec.SerializeGitHubRelease(parsed);
        var reparsed = JsonCodec.DeserializeGitHubRelease(serialized);
        Assert.NotNull(reparsed);
        Assert.Equal("2.0.0", reparsed!.TagName);
        Assert.Equal("zapret-discord-youtube-2.0.0.zip", reparsed.Assets[0].Name);
    }

    [Fact]
    public async Task GetLatestReleaseAsync_FallsBackFromRateLimitedApiToWebHtml()
    {
        using var temp = new TempDirectoryScope();
        var handler = new FakeHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? string.Empty;
            if (url.IndexOf("api.github.com", StringComparison.OrdinalIgnoreCase) >= 0)
                return new HttpResponseMessage(HttpStatusCode.Forbidden);

            if (url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                return FakeHttpMessageHandler.Html(
                    HttpStatusCode.OK,
                    "<a href=\"/Flowseal/zapret-discord-youtube/releases/tag/2.0.0\">2.0.0</a>");
            }

            if (url.IndexOf("/releases/expanded_assets/2.0.0", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return FakeHttpMessageHandler.Html(
                    HttpStatusCode.OK,
                    "<a href=\"/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip\">zip</a>");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var service = new GitHubReleaseService(
            temp.SubPath("AppData"),
            new InMemorySettingsStore(),
            new NullAppLogger(),
            httpClient);

        service.SetRepoUrl("https://github.com/Flowseal/zapret-discord-youtube/releases");
        var release = await service.GetLatestReleaseAsync();

        Assert.NotNull(release);
        Assert.Equal("2.0.0", release!.TagName);
        Assert.Single(release.Assets);
        Assert.Equal("zapret-discord-youtube-2.0.0.zip", release.Assets[0].Name);
    }

    [Fact]
    public async Task GetLatestReleaseAsync_WhenOfflineUsesCachedReleaseJson()
    {
        using var temp = new TempDirectoryScope();
        var appData = temp.SubPath("AppData");
        var online = true;

        var handler = new FakeHttpMessageHandler(_ =>
        {
            if (!online)
                throw new HttpRequestException("Network down");

            return FakeHttpMessageHandler.Json(
                HttpStatusCode.OK,
                "{\"tag_name\":\"v3.2.2\",\"name\":\"v3.2.2\",\"assets\":[{\"name\":\"antigravity-bypass-windows.exe\",\"size\":1024,\"browser_download_url\":\"https://example.test/app.exe\"}]}");
        });

        using var httpClient = new HttpClient(handler);
        using var service = new GitHubReleaseService(appData, new InMemorySettingsStore(), new NullAppLogger(), httpClient);

        var first = await service.GetLatestReleaseAsync();
        Assert.NotNull(first);
        Assert.Equal("v3.2.2", first!.TagName);

        online = false;
        var cached = await service.GetLatestReleaseAsync();
        Assert.NotNull(cached);
        Assert.Equal("v3.2.2", cached!.TagName);
    }

    [Fact]
    public void ReleaseAssetSelector_ScoresWindowsAssetsCorrectly()
    {
        var release = new GitHubRelease
        {
            TagName = "v3.2.2",
            Assets =
            [
                new GitHubAsset { Name = "antigravity-bypass-linux-x64" },
                new GitHubAsset { Name = "antigravity-bypass-macos-arm64.dmg" },
                new GitHubAsset { Name = "antigravity-bypass-windows-x64.exe" }
            ]
        };

        var selected = ReleaseAssetSelector.SelectForCurrentOs(release);
        Assert.NotNull(selected);
        Assert.Equal("antigravity-bypass-windows-x64.exe", selected!.Name);
    }
}
