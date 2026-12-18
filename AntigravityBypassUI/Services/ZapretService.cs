using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Services;

public sealed record ZapretStrategy(string DisplayName, string FilePath);

public sealed class ZapretInstalledInfo
{
    public string TagName { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public string InstallDirectory { get; set; } = string.Empty;
    public DateTimeOffset DownloadedAt { get; set; }
}

public sealed partial class ZapretService : IDisposable
{
    private string _repoOwner = "Flowseal";
    private string _repoName = "zapret-discord-youtube";
    private const string DefaultRepoUrl = "https://github.com/Flowseal/zapret-discord-youtube/releases";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly HttpClient _httpClient;
    private readonly string _zapretRootDir;
    private readonly string _defaultCurrentDir;
    private string _currentDir;
    private readonly string _metadataPath;
    private readonly string _releaseCachePath;
    private Process? _winwsProcess;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public bool IsRunning => _winwsProcess is { HasExited: false };
    public string? ActiveStrategyName { get; private set; }
    public string CurrentDirectory => _currentDir;

    public ZapretService()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("AntigravityBypassUI/1.0");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        _zapretRootDir = Path.Combine(FileSystem.AppDataDirectory, "zapret");
        _defaultCurrentDir = Path.Combine(_zapretRootDir, "current");
        _currentDir = _defaultCurrentDir;
        var customDir = Preferences.Default.Get("ZapretCustomFolder", string.Empty);
        if (!string.IsNullOrWhiteSpace(customDir)
            && Directory.Exists(customDir)
            && Directory.GetFiles(customDir, "general*.bat", SearchOption.TopDirectoryOnly).Length > 0)
        {
            _currentDir = customDir;
        }
        else if (!string.IsNullOrWhiteSpace(customDir))
        {
            Preferences.Default.Remove("ZapretCustomFolder");
        }
        _metadataPath = Path.Combine(_zapretRootDir, "installed.json");
        _releaseCachePath = Path.Combine(_zapretRootDir, "latest-release.json");
        Directory.CreateDirectory(_zapretRootDir);

        var savedUrl = Preferences.Default.Get("ZapretRepoUrl", DefaultRepoUrl);
        if (GitHubReleaseService.TryParseGitHubRepo(savedUrl, out var owner, out var repo))
        {
            _repoOwner = owner;
            _repoName = repo;
        }
    }

    public string CurrentRepoUrl => $"https://github.com/{_repoOwner}/{_repoName}/releases";

    public bool SetRepoUrl(string url)
    {
        if (!GitHubReleaseService.TryParseGitHubRepo(url, out var owner, out var repo))
            return false;

        _repoOwner = owner;
        _repoName = repo;
        Preferences.Default.Set("ZapretRepoUrl", CurrentRepoUrl);
        return true;
    }

    public (bool Success, string Message) LoadCustomConfigFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return (false, "Указанная папка не существует.");

        var batFiles = Directory.GetFiles(folderPath, "general*.bat", SearchOption.TopDirectoryOnly);
        var hasWinws = File.Exists(Path.Combine(folderPath, "bin", "winws2.exe"))
            || File.Exists(Path.Combine(folderPath, "bin", "winws.exe"))
            || Directory.GetFiles(folderPath, "winws*.exe", SearchOption.AllDirectories).Length > 0;

        // Case 1: Full Zapret folder with strategies and winws binary
        if (batFiles.Length > 0 && hasWinws)
        {
            StopInternal(killAllSystemWinws: false);
            _currentDir = folderPath;
            Preferences.Default.Set("ZapretCustomFolder", folderPath);
            return (true, $"Загружена папка Zapret ({batFiles.Length} стратегий):\n{folderPath}");
        }

        // Case 2: Folder containing strategy .bat files and/or list .txt files to import into current Zapret dir
        var txtFiles = Directory.GetFiles(folderPath, "*.txt", SearchOption.TopDirectoryOnly);
        var listsSubdir = Path.Combine(folderPath, "lists");
        var subTxtFiles = Directory.Exists(listsSubdir)
            ? Directory.GetFiles(listsSubdir, "*.txt", SearchOption.TopDirectoryOnly)
            : Array.Empty<string>();

        if (batFiles.Length == 0 && txtFiles.Length == 0 && subTxtFiles.Length == 0)
        {
            return (false, "В выбранной папке не найдены конфиги Zapret (файлы general*.bat, списки *.txt или bin\\winws2.exe).");
        }

        Directory.CreateDirectory(_currentDir);
        var targetListsDir = Path.Combine(_currentDir, "lists");
        Directory.CreateDirectory(targetListsDir);

        var importedBats = 0;
        foreach (var bat in batFiles)
        {
            File.Copy(bat, Path.Combine(_currentDir, Path.GetFileName(bat)), overwrite: true);
            importedBats++;
        }

        var importedLists = 0;
        foreach (var txt in txtFiles.Concat(subTxtFiles))
        {
            File.Copy(txt, Path.Combine(targetListsDir, Path.GetFileName(txt)), overwrite: true);
            importedLists++;
        }

        return (true, $"Конфиги успешно загружены (стратегий: {importedBats}, списков: {importedLists}).");
    }

    public ZapretInstalledInfo? GetInstalledInfo()
    {
        if (!File.Exists(_metadataPath))
            return null;

        try
        {
            var json = File.ReadAllText(_metadataPath);
            var info = JsonSerializer.Deserialize<ZapretInstalledInfo>(json, JsonOptions);
            if (info is null || string.IsNullOrWhiteSpace(info.InstallDirectory) || !Directory.Exists(info.InstallDirectory))
                return null;

            return info;
        }
        catch
        {
            return null;
        }
    }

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

            var webRelease = await GetLatestReleaseFromWebAsync(ct);
            if (webRelease is not null)
            {
                await SaveReleaseCacheAsync(webRelease, ct);
                return webRelease;
            }

            return TryLoadReleaseCache();
        }
        catch
        {
            return TryLoadReleaseCache();
        }
    }

    public GitHubAsset? SelectZipAsset(GitHubRelease release)
    {
        return release.Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ZapretInstalledInfo> DownloadAndInstallAsync(
        GitHubRelease release,
        GitHubAsset asset,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(_zapretRootDir);

            var tempZip = Path.Combine(_zapretRootDir, $"{asset.Name}.part");
            var finalZip = Path.Combine(_zapretRootDir, asset.Name);

            using (var response = await _httpClient.GetAsync(asset.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var totalBytes = response.Content.Headers.ContentLength ?? (asset.Size > 0 ? asset.Size : null);

                await using var contentStream = await response.Content.ReadAsStreamAsync(ct);
                await using var fileStream = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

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

            if (File.Exists(finalZip))
                File.Delete(finalZip);
            File.Move(tempZip, finalZip);

            var wasRunning = IsRunning;
            StopInternal();

            var extractTemp = Path.Combine(_zapretRootDir, "extract_tmp");
            if (Directory.Exists(extractTemp))
                Directory.Delete(extractTemp, recursive: true);

            ZipFile.ExtractToDirectory(finalZip, extractTemp, overwriteFiles: true);

            // If zip contains a single top-level directory, unwrap it
            var subDirs = Directory.GetDirectories(extractTemp);
            var topFiles = Directory.GetFiles(extractTemp);
            var sourceDir = (subDirs.Length == 1 && topFiles.Length == 0) ? subDirs[0] : extractTemp;

            if (Directory.Exists(_currentDir))
                Directory.Delete(_currentDir, recursive: true);

            Directory.Move(sourceDir, _currentDir);

            if (Directory.Exists(extractTemp))
                Directory.Delete(extractTemp, recursive: true);

            var info = new ZapretInstalledInfo
            {
                TagName = release.TagName,
                AssetName = asset.Name,
                InstallDirectory = _currentDir,
                DownloadedAt = DateTimeOffset.Now
            };

            await File.WriteAllTextAsync(_metadataPath, JsonSerializer.Serialize(info, JsonOptions), ct);
            return info;
        }
        finally
        {
            _lock.Release();
        }
    }

    public List<ZapretStrategy> GetAvailableStrategies()
    {
        var result = new List<ZapretStrategy>();
        var searchDir = _currentDir;
        if (!Directory.Exists(searchDir)
            || Directory.GetFiles(searchDir, "general*.bat", SearchOption.TopDirectoryOnly).Length == 0)
        {
            if (Directory.Exists(_defaultCurrentDir))
            {
                _currentDir = _defaultCurrentDir;
                searchDir = _defaultCurrentDir;
            }
            else
            {
                return result;
            }
        }

        var batFiles = Directory.GetFiles(searchDir, "general*.bat", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f.Length)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase);

        foreach (var file in batFiles)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            result.Add(new ZapretStrategy(name, file));
        }

        return result;
    }

    public async Task<bool> StartStrategyAsync(ZapretStrategy strategy, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            // Stop any existing winws/winws2 process or zapret service that holds the same WinDivert filter
            StopInternal(killAllSystemWinws: true);
            await Task.Delay(300, ct);

            if (!File.Exists(strategy.FilePath))
                return false;

            var binDir = Path.Combine(_currentDir, "bin");
            var winwsExe = Path.Combine(binDir, "winws2.exe");
            if (!File.Exists(winwsExe))
                winwsExe = Path.Combine(binDir, "winws.exe");
            if (!File.Exists(winwsExe))
            {
                winwsExe = Directory.GetFiles(_currentDir, "winws*.exe", SearchOption.AllDirectories)
                    .OrderByDescending(f => f.EndsWith("winws2.exe", StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(winwsExe) || !File.Exists(winwsExe))
                throw new FileNotFoundException("Файл winws2.exe / winws.exe не найден в каталоге Zapret.");

            EnsureUserListFilesExist(_currentDir);

            var args = ExtractWinwsArguments(strategy.FilePath, _currentDir);
            if (string.IsNullOrWhiteSpace(args))
                throw new InvalidOperationException($"Не удалось разобрать параметры стратегии {strategy.DisplayName}.");

            var startInfo = new ProcessStartInfo
            {
                FileName = winwsExe,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(winwsExe) ?? _currentDir,
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            _winwsProcess = Process.Start(startInfo);
            ActiveStrategyName = strategy.DisplayName;

            await Task.Delay(450, ct);
            if (_winwsProcess is null || _winwsProcess.HasExited)
            {
                var err = string.Empty;
                try
                {
                    if (_winwsProcess is not null)
                        err = await _winwsProcess.StandardError.ReadToEndAsync(ct);
                }
                catch { }

                StopInternal();
                if (!string.IsNullOrWhiteSpace(err))
                    throw new InvalidOperationException(err.Trim());
                return false;
            }

            return true;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lock.WaitAsync();
        try
        {
            StopInternal();
        }
        finally
        {
            _lock.Release();
        }
    }

    public void ForceStop()
    {
        StopInternal(killAllSystemWinws: false, waitForExit: false);
    }

    private void StopInternal(bool killAllSystemWinws = false, bool waitForExit = true)
    {
        try
        {
            if (_winwsProcess is { HasExited: false })
            {
                _winwsProcess.Kill(entireProcessTree: true);
                if (waitForExit)
                    _winwsProcess.WaitForExit(600);
            }
        }
        catch
        {
            // Ignore
        }
        finally
        {
            _winwsProcess?.Dispose();
            _winwsProcess = null;
            ActiveStrategyName = null;
        }

        if (killAllSystemWinws)
        {
            TryStopWindowsZapretService();
        }

        // Clean up any winws/winws2 processes (either ours or conflicting external copies when starting)
        foreach (var procName in new[] { "winws2", "winws" })
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(procName))
                {
                    try
                    {
                        var shouldKill = killAllSystemWinws;
                        if (!shouldKill)
                        {
                            var path = proc.MainModule?.FileName;
                            shouldKill = !string.IsNullOrWhiteSpace(path)
                                && (path.StartsWith(_zapretRootDir, StringComparison.OrdinalIgnoreCase)
                                    || path.StartsWith(_currentDir, StringComparison.OrdinalIgnoreCase));
                        }

                        if (shouldKill && !proc.HasExited)
                        {
                            proc.Kill(entireProcessTree: true);
                            if (waitForExit)
                                proc.WaitForExit(500);
                        }
                    }
                    catch
                    {
                        // Ignore
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }
    }

    private static void TryStopWindowsZapretService()
    {
        try
        {
            using var sc = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "stop zapret",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            sc?.WaitForExit(2000);
        }
        catch
        {
            // Ignore if service does not exist
        }
    }

    public async Task<(bool YouTubeOk, bool DiscordOk)> CheckConnectivityAsync(CancellationToken ct = default)
    {
        using var probeClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(4)
        };
        probeClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

        var ytTask = ProbeUrlAsync(probeClient, "https://www.youtube.com/generate_204", ct);
        var dcTask = ProbeUrlAsync(probeClient, "https://discord.com/api/v10/gateway", ct);

        await Task.WhenAll(ytTask, dcTask);
        return (ytTask.Result, dcTask.Result);
    }

    public async Task<(ZapretStrategy? BestStrategy, long BestMs)> FindAndStartFastestStrategyAsync(
        IReadOnlyList<ZapretStrategy> allStrategies,
        bool checkYouTube,
        bool checkDiscord,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        if (allStrategies.Count == 0)
            return (null, -1);

        // Prioritize the most reliable configs first so auto-selection is fast and thorough
        var preferredOrder = new[]
        {
            "general (ALT)",
            "general (FAKE TLS AUTO)",
            "general (ALT2)",
            "general (SIMPLE FAKE)",
            "general (ALT3)",
            "general (FAKE TLS AUTO ALT)",
            "general"
        };

        var candidates = new List<ZapretStrategy>();
        foreach (var pref in preferredOrder)
        {
            var found = allStrategies.FirstOrDefault(s => string.Equals(s.DisplayName, pref, StringComparison.OrdinalIgnoreCase));
            if (found is not null)
                candidates.Add(found);
        }
        foreach (var s in allStrategies)
        {
            if (candidates.Count >= 8)
                break;
            if (!candidates.Contains(s))
                candidates.Add(s);
        }

        ZapretStrategy? best = null;
        var bestMs = long.MaxValue;

        using var probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        probeClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            onProgress?.Invoke($"[zapret] Авто: проверка {candidate.DisplayName}...\n");

            bool started;
            try
            {
                started = await StartStrategyAsync(candidate, ct);
            }
            catch
            {
                continue;
            }

            if (!started)
                continue;

            var sw = Stopwatch.StartNew();
            var ytOk = !checkYouTube || await ProbeUrlAsync(probeClient, "https://www.youtube.com/generate_204", ct);
            var dcOk = !checkDiscord || await ProbeUrlAsync(probeClient, "https://discord.com/api/v10/gateway", ct);
            sw.Stop();

            if (ytOk && dcOk && sw.ElapsedMilliseconds < bestMs)
            {
                bestMs = sw.ElapsedMilliseconds;
                best = candidate;
                // If we already found a super fast config (< 450 ms), stop testing early
                if (bestMs < 450)
                    break;
            }
        }

        best ??= candidates[0];
        if (!string.Equals(ActiveStrategyName, best.DisplayName, StringComparison.OrdinalIgnoreCase) || !IsRunning)
        {
            await StartStrategyAsync(best, ct);
        }

        return (best, bestMs == long.MaxValue ? -1 : bestMs);
    }

    private static async Task<bool> ProbeUrlAsync(HttpClient client, string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            return (int)res.StatusCode >= 200 && (int)res.StatusCode < 500;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureUserListFilesExist(string rootDir)
    {
        var listsDir = Path.Combine(rootDir, "lists");
        if (!Directory.Exists(listsDir))
            return;

        foreach (var fileName in new[] { "list-general-user.txt", "list-exclude-user.txt", "ipset-exclude-user.txt" })
        {
            var fullPath = Path.Combine(listsDir, fileName);
            if (!File.Exists(fullPath))
            {
                try { File.WriteAllText(fullPath, string.Empty); } catch { }
            }
        }
    }

    private static string ExtractWinwsArguments(string batPath, string rootDir)
    {
        var rawLines = File.ReadAllLines(batPath);
        var joinedLines = new List<string>();
        var current = string.Empty;
        var continuing = false;

        foreach (var raw in rawLines)
        {
            var trimmed = raw.Trim();
            if (continuing && string.IsNullOrEmpty(trimmed))
            {
                // In Windows .bat files, a blank line after '^' continues to the next non-empty line
                continue;
            }

            if (trimmed.EndsWith('^'))
            {
                current += trimmed[..^1].Trim() + " ";
                continuing = true;
            }
            else
            {
                current += trimmed;
                if (!string.IsNullOrWhiteSpace(current))
                    joinedLines.Add(current);
                current = string.Empty;
                continuing = false;
            }
        }
        if (!string.IsNullOrWhiteSpace(current))
            joinedLines.Add(current);

        var winwsLine = joinedLines.FirstOrDefault(l =>
            (l.Contains("winws2.exe", StringComparison.OrdinalIgnoreCase)
             || l.Contains("winws.exe", StringComparison.OrdinalIgnoreCase))
            && !l.TrimStart().StartsWith("rem ", StringComparison.OrdinalIgnoreCase)
            && !l.TrimStart().StartsWith("::", StringComparison.Ordinal));

        if (string.IsNullOrWhiteSpace(winwsLine))
            return string.Empty;

        var exeToken = winwsLine.Contains("winws2.exe", StringComparison.OrdinalIgnoreCase)
            ? "winws2.exe"
            : "winws.exe";
        var idx = winwsLine.IndexOf(exeToken, StringComparison.OrdinalIgnoreCase);
        var args = winwsLine[(idx + exeToken.Length)..].Trim();
        if (args.StartsWith('"'))
            args = args[1..].TrimStart();

        var binDir = Path.Combine(rootDir, "bin") + Path.DirectorySeparatorChar;
        var listsDir = Path.Combine(rootDir, "lists") + Path.DirectorySeparatorChar;
        var luaDir = Path.Combine(rootDir, "lua") + Path.DirectorySeparatorChar;

        args = args
            .Replace("%BIN%", binDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%LISTS%", listsDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%LUA%", luaDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilter%", "12", StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilterTCP%", "12", StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilterUDP%", "12", StringComparison.OrdinalIgnoreCase)
            .Replace("%YoutubeWSOptions%", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("%YoutubeWSProfile%", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("%~dp0", rootDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        args = MultiSpaceRegex().Replace(args, " ").Trim();
        return args;
    }

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();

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
            await File.WriteAllTextAsync(_releaseCachePath, JsonSerializer.Serialize(release, JsonOptions), ct);
        }
        catch
        {
            // Ignore
        }
    }

    private GitHubRelease? TryLoadReleaseCache()
    {
        try
        {
            if (!File.Exists(_releaseCachePath))
                return null;

            return JsonSerializer.Deserialize<GitHubRelease>(File.ReadAllText(_releaseCachePath), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        ForceStop();
        _httpClient.Dispose();
        _lock.Dispose();
    }
}
