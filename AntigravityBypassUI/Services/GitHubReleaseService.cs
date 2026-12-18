using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Services;

public sealed class GitHubReleaseService
{
    private string _repoOwner = "vezlin1";
    private string _repoName = "antigravity-bypass-russia";
    private const string DefaultRepoUrl = "https://github.com/vezlin1/antigravity-bypass-russia/releases";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly HttpClient _httpClient;
    private readonly string _binDirectory;
    private readonly string _metadataPath;
    private readonly string _releaseCachePath;

    public GitHubReleaseService()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("AntigravityBypassUI/1.0");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        _binDirectory = Path.Combine(FileSystem.AppDataDirectory, "bin");
        _metadataPath = Path.Combine(_binDirectory, "installed.json");
        _releaseCachePath = Path.Combine(_binDirectory, "latest-release.json");
        Directory.CreateDirectory(_binDirectory);

        var savedUrl = Preferences.Default.Get("AntigravityRepoUrl", DefaultRepoUrl);
        if (TryParseGitHubRepo(savedUrl, out var owner, out var repo))
        {
            _repoOwner = owner;
            _repoName = repo;
        }
    }

    public string CurrentRepoUrl => $"https://github.com/{_repoOwner}/{_repoName}/releases";

    public bool SetRepoUrl(string url)
    {
        if (!TryParseGitHubRepo(url, out var owner, out var repo))
            return false;

        _repoOwner = owner;
        _repoName = repo;
        Preferences.Default.Set("AntigravityRepoUrl", CurrentRepoUrl);
        return true;
    }

    public static bool TryParseGitHubRepo(string? url, out string owner, out string repo)
    {
        owner = string.Empty;
        repo = string.Empty;
        if (string.IsNullOrWhiteSpace(url))
            return false;

        var match = Regex.Match(
            url.Trim(),
            @"^https?://(?:www\.)?github\.com/([^/\s]+)/([^/\s?#]+)",
            RegexOptions.IgnoreCase);

        if (!match.Success)
            return false;

        owner = match.Groups[1].Value;
        repo = match.Groups[2].Value.TrimEnd('/');
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            repo = repo[..^4];

        return !string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repo);
    }

    public string CurrentPlatformLabel =>
        $"{GetOsName()} • {RuntimeInformation.ProcessArchitecture}";

    public async Task<GitHubRelease?> GetLatestReleaseAsync(CancellationToken ct = default)
    {
        try
        {
            var latestUrl = $"https://api.github.com/repos/{_repoOwner}/{_repoName}/releases/latest";
            using var response = await _httpClient.GetAsync(latestUrl, ct);

            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                var release = await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, JsonOptions, ct);
                if (release is not null)
                {
                    await SaveReleaseCacheAsync(release, ct);
                    return release;
                }
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // Fallback to /releases list if there is no non-prerelease "latest"
                var listUrl = $"https://api.github.com/repos/{_repoOwner}/{_repoName}/releases";
                using var listResponse = await _httpClient.GetAsync(listUrl, ct);
                if (listResponse.IsSuccessStatusCode)
                {
                    await using var listStream = await listResponse.Content.ReadAsStreamAsync(ct);
                    var releases = await JsonSerializer.DeserializeAsync<List<GitHubRelease>>(listStream, JsonOptions, ct);
                    var first = releases?.FirstOrDefault();
                    if (first is not null)
                    {
                        await SaveReleaseCacheAsync(first, ct);
                        return first;
                    }
                }
            }

            // On rate limit (403/429) or other API errors, fall back to public GitHub web release pages
            var webRelease = await GetLatestReleaseFromWebAsync(ct);
            if (webRelease is not null)
            {
                await SaveReleaseCacheAsync(webRelease, ct);
                return webRelease;
            }

            response.EnsureSuccessStatusCode();
            return null;
        }
        catch when (TryLoadReleaseCache() is { } cached)
        {
            return cached;
        }
    }

    private async Task<GitHubRelease?> GetLatestReleaseFromWebAsync(CancellationToken ct)
    {
        var latestWebUrl = $"https://github.com/{_repoOwner}/{_repoName}/releases/latest";
        using var latestRequest = new HttpRequestMessage(HttpMethod.Get, latestWebUrl);
        latestRequest.Headers.Accept.ParseAdd("text/html");

        using var latestResponse = await _httpClient.SendAsync(latestRequest, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!latestResponse.IsSuccessStatusCode)
            return null;

        var finalUri = latestResponse.RequestMessage?.RequestUri?.ToString();
        var tag = ExtractTagFromReleaseUrl(finalUri);

        if (string.IsNullOrWhiteSpace(tag))
        {
            var html = await latestResponse.Content.ReadAsStringAsync(ct);
            var tagMatch = Regex.Match(
                html,
                $@"/{Regex.Escape(_repoOwner)}/{Regex.Escape(_repoName)}/releases/tag/([^""'/?#\s<>]+)",
                RegexOptions.IgnoreCase);
            if (tagMatch.Success)
                tag = Uri.UnescapeDataString(tagMatch.Groups[1].Value);
        }

        if (string.IsNullOrWhiteSpace(tag))
            return null;

        var assetsUrl = $"https://github.com/{_repoOwner}/{_repoName}/releases/expanded_assets/{Uri.EscapeDataString(tag)}";
        using var assetsRequest = new HttpRequestMessage(HttpMethod.Get, assetsUrl);
        assetsRequest.Headers.Accept.ParseAdd("text/html");

        using var assetsResponse = await _httpClient.SendAsync(assetsRequest, ct);
        if (!assetsResponse.IsSuccessStatusCode)
            return null;

        var assetsHtml = await assetsResponse.Content.ReadAsStringAsync(ct);
        var downloadPrefix = $"/{_repoOwner}/{_repoName}/releases/download/{tag}/";
        var assetRegex = new Regex(
            $@"href=""({Regex.Escape(downloadPrefix)}([^""?#]+))""",
            RegexOptions.IgnoreCase);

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
            TagName = tag,
            Name = tag,
            Assets = assets
        };
    }

    private static string? ExtractTagFromReleaseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        const string marker = "/releases/tag/";
        var idx = url.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;

        var tagPart = url[(idx + marker.Length)..].Split(['?', '#', '/'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(tagPart) ? null : Uri.UnescapeDataString(tagPart);
    }

    private async Task SaveReleaseCacheAsync(GitHubRelease release, CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(release, JsonOptions);
            await File.WriteAllTextAsync(_releaseCachePath, json, ct);
        }
        catch
        {
            // Ignore cache write errors
        }
    }

    private GitHubRelease? TryLoadReleaseCache()
    {
        try
        {
            if (!File.Exists(_releaseCachePath))
                return null;

            var json = File.ReadAllText(_releaseCachePath);
            return JsonSerializer.Deserialize<GitHubRelease>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public GitHubAsset? SelectAssetForCurrentOs(GitHubRelease release)
    {
        if (release.Assets.Count == 0)
            return null;

        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var archAliases = arch switch
        {
            "x64" => new[] { "x64", "amd64", "x86_64" },
            "arm64" => new[] { "arm64", "aarch64" },
            "x86" => new[] { "x86", "i386", "32" },
            _ => new[] { arch }
        };

        if (OperatingSystem.IsWindows())
        {
            return release.Assets
                .OrderByDescending(a => ScoreWindowsAsset(a.Name, archAliases))
                .FirstOrDefault(a => ScoreWindowsAsset(a.Name, archAliases) > 0);
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            return release.Assets
                .OrderByDescending(a => ScoreMacAsset(a.Name, archAliases))
                .FirstOrDefault(a => ScoreMacAsset(a.Name, archAliases) > 0);
        }

        return release.Assets
            .OrderByDescending(a => ScoreLinuxAsset(a.Name, archAliases))
            .FirstOrDefault(a => ScoreLinuxAsset(a.Name, archAliases) > 0);
    }

    public InstalledBinaryInfo? GetInstalledBinary()
    {
        if (!File.Exists(_metadataPath))
            return null;

        try
        {
            var json = File.ReadAllText(_metadataPath);
            var info = JsonSerializer.Deserialize<InstalledBinaryInfo>(json, JsonOptions);
            if (info is null || string.IsNullOrWhiteSpace(info.ExecutablePath) || !File.Exists(info.ExecutablePath))
                return null;

            return info;
        }
        catch
        {
            return null;
        }
    }

    public async Task<InstalledBinaryInfo> DownloadAndPrepareAssetAsync(
        GitHubRelease release,
        GitHubAsset asset,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(_binDirectory);

        var tempFile = Path.Combine(_binDirectory, $"{asset.Name}.part");
        var targetFile = Path.Combine(_binDirectory, asset.Name);

        using (var response = await _httpClient.GetAsync(asset.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var totalBytes = response.Content.Headers.ContentLength ?? (asset.Size > 0 ? asset.Size : null);

            await using var contentStream = await response.Content.ReadAsStreamAsync(ct);
            await using var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            var buffer = new byte[81920];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await contentStream.ReadAsync(buffer, ct)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                totalRead += bytesRead;
                progress?.Report(new DownloadProgress(totalRead, totalBytes));
            }
        }

        if (File.Exists(targetFile))
            File.Delete(targetFile);

        File.Move(tempFile, targetFile);

        var executablePath = ResolveExecutablePath(targetFile);

        if (!OperatingSystem.IsWindows())
        {
            EnsureUnixExecutable(executablePath);
        }

        var info = new InstalledBinaryInfo
        {
            TagName = release.TagName,
            AssetName = asset.Name,
            ExecutablePath = executablePath,
            DownloadedAt = DateTimeOffset.Now
        };

        var metadataJson = JsonSerializer.Serialize(info, JsonOptions);
        await File.WriteAllTextAsync(_metadataPath, metadataJson, ct);

        return info;
    }

    private string ResolveExecutablePath(string downloadedFile)
    {
        if (!downloadedFile.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return downloadedFile;

        var extractDir = Path.Combine(_binDirectory, "extracted");
        if (Directory.Exists(extractDir))
            Directory.Delete(extractDir, recursive: true);

        ZipFile.ExtractToDirectory(downloadedFile, extractDir);

        if (OperatingSystem.IsWindows())
        {
            var exe = Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (exe is not null)
                return exe;
        }

        var firstFile = Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories).FirstOrDefault();
        return firstFile ?? downloadedFile;
    }

    private static void EnsureUnixExecutable(string path)
    {
        if (OperatingSystem.IsWindows() || !File.Exists(path))
            return;

        try
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute);
        }
        catch
        {
            // Ignore on unsupported filesystems
        }
    }

    private static int ScoreWindowsAsset(string fileName, string[] archAliases)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".dmg") || lower.EndsWith(".tar.gz") || lower.Contains("macos") || lower.Contains("darwin") || lower.Contains("linux"))
            return 0;

        var score = 0;
        if (lower.EndsWith(".exe")) score += 100;
        else if (lower.EndsWith(".zip")) score += 40;
        else return 0;

        if (lower.Contains("win") || lower.Contains("windows")) score += 50;
        if (archAliases.Any(lower.Contains)) score += 20;
        return score;
    }

    private static int ScoreMacAsset(string fileName, string[] archAliases)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".exe") || lower.Contains("win") || lower.Contains("linux"))
            return 0;

        var score = 0;
        if (lower.Contains("mac") || lower.Contains("darwin") || lower.Contains("apple")) score += 80;
        if (lower.EndsWith(".zip") || lower.EndsWith(".tar.gz") || !lower.Contains('.')) score += 40;
        if (lower.EndsWith(".dmg")) score += 30;
        if (archAliases.Any(lower.Contains)) score += 20;
        return score;
    }

    private static int ScoreLinuxAsset(string fileName, string[] archAliases)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".exe") || lower.EndsWith(".dmg") || lower.Contains("win") || lower.Contains("mac"))
            return 0;

        var score = 0;
        if (lower.Contains("linux")) score += 80;
        if (lower.EndsWith(".tar.gz") || lower.EndsWith(".appimage") || !lower.Contains('.')) score += 40;
        if (archAliases.Any(lower.Contains)) score += 20;
        return score;
    }

    private static string GetOsName()
    {
        if (OperatingSystem.IsWindows()) return "Windows";
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst()) return "macOS";
        if (OperatingSystem.IsLinux()) return "Linux";
        return "Unknown OS";
    }
}
