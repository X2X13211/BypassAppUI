using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Core.Services;

public abstract class GitHubClientBase : IDisposable
{
    private readonly ISettingsStore _settings;
    private readonly string _repoUrlPreferenceKey;
    private readonly string _defaultRepoUrl;
    private readonly string _releaseCachePath;
    private readonly IAppLogger _logger;
    private readonly bool _ownsHttpClient;

    protected HttpClient HttpClient { get; }
    protected string RepoOwner { get; private set; }
    protected string RepoName { get; private set; }

    protected GitHubClientBase(
        string defaultOwner,
        string defaultRepo,
        string repoUrlPreferenceKey,
        string releaseCachePath,
        ISettingsStore settings,
        IAppLogger logger,
        HttpClient? httpClient = null)
    {
        NetFxPolyfills.EnsureTls12Enabled();

        RepoOwner = defaultOwner;
        RepoName = defaultRepo;
        _repoUrlPreferenceKey = repoUrlPreferenceKey;
        _defaultRepoUrl = $"https://github.com/{defaultOwner}/{defaultRepo}/releases";
        _releaseCachePath = releaseCachePath;
        _settings = settings;
        _logger = logger;

        if (httpClient is not null)
        {
            HttpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            HttpClient = CreateDefaultHttpClient();
            _ownsHttpClient = true;
        }

        var savedUrl = _settings.Get(_repoUrlPreferenceKey, _defaultRepoUrl);
        if (GitHubUrlParser.TryParseRepo(savedUrl, out var owner, out var repo))
        {
            RepoOwner = owner;
            RepoName = repo;
        }
    }

    public string CurrentRepoUrl => $"https://github.com/{RepoOwner}/{RepoName}/releases";

    public bool SetRepoUrl(string url)
    {
        if (!GitHubUrlParser.TryParseRepo(url, out var owner, out var repo))
            return false;

        RepoOwner = owner;
        RepoName = repo;
        _settings.Set(_repoUrlPreferenceKey, CurrentRepoUrl);
        return true;
    }

    public async Task<GitHubRelease?> GetLatestReleaseAsync(
        bool includeReleasesListFallback = true,
        CancellationToken ct = default,
        bool allowCacheFallback = true)
    {
        try
        {
            var latestUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
            using var response = await HttpClient.GetAsync(latestUrl, ct).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var release = JsonCodec.DeserializeGitHubRelease(json);
                if (release is not null)
                {
                    await SaveReleaseCacheAsync(release, ct).ConfigureAwait(false);
                    return release;
                }
            }

            if (includeReleasesListFallback && response.StatusCode == HttpStatusCode.NotFound)
            {
                var listUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases";
                using var listResponse = await HttpClient.GetAsync(listUrl, ct).ConfigureAwait(false);
                if (listResponse.IsSuccessStatusCode)
                {
                    var listJson = await listResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var first = JsonCodec.DeserializeGitHubReleases(listJson)?.FirstOrDefault();
                    if (first is not null)
                    {
                        await SaveReleaseCacheAsync(first, ct).ConfigureAwait(false);
                        return first;
                    }
                }
            }

            var webRelease = await GetLatestReleaseFromWebAsync(ct).ConfigureAwait(false);
            if (webRelease is not null)
            {
                await SaveReleaseCacheAsync(webRelease, ct).ConfigureAwait(false);
                return webRelease;
            }

            return allowCacheFallback ? TryLoadReleaseCache() : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn(GetType().Name, $"Не удалось получить релиз с GitHub ({RepoOwner}/{RepoName}): {ex.Message}");
            return allowCacheFallback ? TryLoadReleaseCache() : null;
        }
    }

    protected async Task DownloadFileAsync(
        string downloadUrl,
        string destinationFilePath,
        long? fallbackSize,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl))
            throw new InvalidOperationException("Ссылка для скачивания релиза пустая.");

        var parentDir = Path.GetDirectoryName(destinationFilePath);
        if (!string.IsNullOrWhiteSpace(parentDir))
            Directory.CreateDirectory(parentDir);

        var tempFile = destinationFilePath + ".part";
        try
        {
            using (var response = await HttpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var totalBytes = response.Content.Headers.ContentLength ?? (fallbackSize is > 0 ? fallbackSize : null);

                using var contentStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, bytesRead, ct).ConfigureAwait(false);
                    totalRead += bytesRead;
                    progress?.Report(new DownloadProgress(totalRead, totalBytes));
                }
            }

            if (File.Exists(destinationFilePath))
                File.Delete(destinationFilePath);

            File.Move(tempFile, destinationFilePath);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch { }
            }
        }
    }

    private async Task<GitHubRelease?> GetLatestReleaseFromWebAsync(CancellationToken ct)
    {
        var latestWebUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";
        using var latestRequest = new HttpRequestMessage(HttpMethod.Get, latestWebUrl);
        latestRequest.Headers.Accept.ParseAdd("text/html");

        using var latestResponse = await HttpClient.SendAsync(latestRequest, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!latestResponse.IsSuccessStatusCode)
            return null;

        var finalUri = latestResponse.RequestMessage?.RequestUri?.ToString();
        var tag = GitHubUrlParser.ExtractTagFromReleaseUrl(finalUri);

        if (string.IsNullOrWhiteSpace(tag))
        {
            var html = await latestResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var tagMatch = Regex.Match(
                html,
                $@"/{Regex.Escape(RepoOwner)}/{Regex.Escape(RepoName)}/releases/tag/([^""'/?#\s<>]+)",
                RegexOptions.IgnoreCase);
            if (tagMatch.Success)
                tag = Uri.UnescapeDataString(tagMatch.Groups[1].Value);
        }

        if (string.IsNullOrWhiteSpace(tag))
            return null;

        var assetsUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/expanded_assets/{Uri.EscapeDataString(tag!)}";
        using var assetsRequest = new HttpRequestMessage(HttpMethod.Get, assetsUrl);
        assetsRequest.Headers.Accept.ParseAdd("text/html");

        using var assetsResponse = await HttpClient.SendAsync(assetsRequest, ct).ConfigureAwait(false);
        if (!assetsResponse.IsSuccessStatusCode)
            return null;

        var assetsHtml = await assetsResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var downloadPrefix = $"/{RepoOwner}/{RepoName}/releases/download/{tag}/";
        var assetRegex = new Regex($@"href=""({Regex.Escape(downloadPrefix)}([^""?#]+))""", RegexOptions.IgnoreCase);

        var assets = new List<GitHubAsset>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in assetRegex.Matches(assetsHtml))
        {
            var relativePath = match.Groups[1].Value;
            var fileName = Uri.UnescapeDataString(match.Groups[2].Value);
            if (!seenNames.Add(fileName))
                continue;

            assets.Add(new GitHubAsset
            {
                Name = fileName,
                BrowserDownloadUrl = $"https://github.com{relativePath}",
                Size = 0
            });
        }

        if (assets.Count == 0)
            return null;

        return new GitHubRelease
        {
            TagName = tag!,
            Name = tag!,
            Assets = assets
        };
    }

    private async Task SaveReleaseCacheAsync(GitHubRelease release, CancellationToken ct)
    {
        try
        {
            var dir = Path.GetDirectoryName(_releaseCachePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            await FrameworkExtensions.WriteAllTextAsync(
                _releaseCachePath,
                JsonCodec.SerializeGitHubRelease(release),
                ct).ConfigureAwait(false);
        }
        catch
        {
            // Cache write failures are non-fatal.
        }
    }

    private GitHubRelease? TryLoadReleaseCache()
    {
        try
        {
            if (!File.Exists(_releaseCachePath))
                return null;

            return JsonCodec.DeserializeGitHubRelease(File.ReadAllText(_releaseCachePath));
        }
        catch
        {
            return null;
        }
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AntigravityBypassUI/1.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public virtual void Dispose()
    {
        if (_ownsHttpClient)
            HttpClient.Dispose();
    }
}
