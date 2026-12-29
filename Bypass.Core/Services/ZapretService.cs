using System.Diagnostics;
using System.Net.Http;
using System.Text;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Core.Services;

public sealed class ZapretService : GitHubClientBase
{
    private const string DefaultOwner = "Flowseal";
    private const string DefaultRepo = "zapret-discord-youtube";
    private const string CustomFolderPreferenceKey = "ZapretCustomFolder";

    private readonly ISettingsStore _settings;
    private readonly IWinDivertDriverController _driverController;
    private readonly IAppLogger _logger;
    private readonly ZapretPackageInstaller _installer;
    private readonly HttpClient _probeClient;
    private readonly bool _ownsProbeClient;
    private readonly string _zapretRootDir;
    private readonly string _managedCurrentDir;
    private string _currentDir;
    private Process? _winwsProcess;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public bool IsRunning => _winwsProcess is { HasExited: false };
    public string? ActiveStrategyName { get; private set; }
    public string CurrentDirectory => _currentDir;

    public ZapretService(
        string appDataDirectory,
        ISettingsStore settings,
        IWinDivertDriverController? driverController = null,
        IAppLogger? logger = null,
        HttpClient? httpClient = null,
        HttpClient? probeClient = null)
        : base(
            DefaultOwner,
            DefaultRepo,
            "ZapretRepoUrl",
            Path.Combine(appDataDirectory, "zapret", "latest-release.json"),
            settings,
            logger ?? new FileAppLogger(),
            httpClient)
    {
        _settings = settings;
        _logger = logger ?? new FileAppLogger();
        _driverController = driverController ?? new WinDivertDriverController(logger: _logger);

        _zapretRootDir = Path.Combine(appDataDirectory, "zapret");
        _managedCurrentDir = Path.Combine(_zapretRootDir, "current");
        Directory.CreateDirectory(_zapretRootDir);

        _currentDir = _managedCurrentDir;
        var customDir = _settings.Get(CustomFolderPreferenceKey, string.Empty);
        if (!string.IsNullOrWhiteSpace(customDir)
            && Directory.Exists(customDir)
            && ZapretStrategyParser.ScanStrategies(customDir).Count > 0)
        {
            _currentDir = customDir;
        }
        else if (!string.IsNullOrWhiteSpace(customDir))
        {
            _settings.Remove(CustomFolderPreferenceKey);
        }

        var metadataPath = Path.Combine(_zapretRootDir, "installed.json");
        _installer = new ZapretPackageInstaller(_zapretRootDir, _managedCurrentDir, metadataPath, _driverController, _logger);

        if (probeClient is not null)
        {
            _probeClient = probeClient;
            _ownsProbeClient = false;
        }
        else
        {
            _probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            _probeClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
            _ownsProbeClient = true;
        }
    }

    public ZapretInstalledInfo? GetInstalledInfo() => _installer.GetValidInstalledInfo();

    public GitHubAsset? SelectZipAsset(GitHubRelease release) =>
        ReleaseAssetSelector.SelectZipAsset(release);

    public Task<GitHubRelease?> GetLatestReleaseAsync(CancellationToken ct = default) =>
        base.GetLatestReleaseAsync(includeReleasesListFallback: false, ct);

    public ZapretFolderLoadResult LoadCustomConfigFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return new ZapretFolderLoadResult(false, "Указанная папка не существует.");

        var batFiles = Directory.GetFiles(folderPath, "general*.bat", SearchOption.TopDirectoryOnly);
        var hasWinws = ZapretStrategyParser.FindWinwsExecutable(folderPath) is not null;

        if (batFiles.Length > 0 && hasWinws)
        {
            StopInternal(killAllSystemWinws: true);
            _currentDir = folderPath;
            _settings.Set(CustomFolderPreferenceKey, folderPath);
            return new ZapretFolderLoadResult(true, $"Загружена папка Zapret ({batFiles.Length} стратегий):\n{folderPath}");
        }

        var txtFiles = Directory.GetFiles(folderPath, "*.txt", SearchOption.TopDirectoryOnly);
        var listsSubdir = Path.Combine(folderPath, "lists");
        var subTxtFiles = Directory.Exists(listsSubdir)
            ? Directory.GetFiles(listsSubdir, "*.txt", SearchOption.TopDirectoryOnly)
            : Array.Empty<string>();

        if (batFiles.Length == 0 && txtFiles.Length == 0 && subTxtFiles.Length == 0)
        {
            return new ZapretFolderLoadResult(false, "В выбранной папке не найдены конфиги Zapret (файлы general*.bat, списки *.txt или bin\\winws2.exe).");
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

        return new ZapretFolderLoadResult(true, $"Конфиги успешно загружены (стратегий: {importedBats}, списков: {importedLists}).");
    }

    public async Task<ZapretInstalledInfo> DownloadAndInstallAsync(
        GitHubRelease release,
        GitHubAsset asset,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_zapretRootDir);
            var finalZip = Path.Combine(_zapretRootDir, Path.GetFileName(asset.Name));

            await DownloadFileAsync(asset.BrowserDownloadUrl, finalZip, asset.Size, progress, ct).ConfigureAwait(false);

            StopInternal(killAllSystemWinws: true);
            var info = await _installer.InstallFromZipAsync(finalZip, release, asset, ct).ConfigureAwait(false);

            // Switch to managed directory without ever wiping a user's custom folder.
            _currentDir = _managedCurrentDir;
            _settings.Remove(CustomFolderPreferenceKey);
            return info;
        }
        finally
        {
            _lock.Release();
        }
    }

    public List<ZapretStrategy> GetAvailableStrategies()
    {
        var searchDir = _currentDir;
        if (ZapretStrategyParser.ScanStrategies(searchDir).Count == 0)
        {
            if (!string.Equals(_currentDir, _managedCurrentDir, StringComparison.OrdinalIgnoreCase)
                && ZapretStrategyParser.ScanStrategies(_managedCurrentDir).Count > 0)
            {
                _currentDir = _managedCurrentDir;
                _settings.Remove(CustomFolderPreferenceKey);
                searchDir = _managedCurrentDir;
            }
            else
            {
                return [];
            }
        }

        return ZapretStrategyParser.ScanStrategies(searchDir).ToList();
    }

    public async Task<bool> StartStrategyAsync(ZapretStrategy strategy, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await StartStrategyCoreAsync(strategy, ct).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<bool> StartStrategyCoreAsync(ZapretStrategy strategy, CancellationToken ct)
    {
        StopInternal(killAllSystemWinws: true);
        await Task.Delay(300, ct).ConfigureAwait(false);

        if (!File.Exists(strategy.FilePath))
            return false;

        var winwsExe = ZapretStrategyParser.FindWinwsExecutable(_currentDir);
        if (string.IsNullOrWhiteSpace(winwsExe) || !File.Exists(winwsExe))
            throw new FileNotFoundException("Файл winws2.exe / winws.exe не найден в каталоге Zapret.");

        ZapretStrategyParser.EnsureUserListFilesExist(_currentDir);

        var args = ZapretStrategyParser.ExtractWinwsArguments(strategy.FilePath, _currentDir);
        if (string.IsNullOrWhiteSpace(args))
            throw new InvalidOperationException($"Не удалось разобрать параметры стратегии {strategy.DisplayName}.");

        var startInfo = new ProcessStartInfo
        {
            FileName = winwsExe,
            Arguments = args,
            WorkingDirectory = Path.GetDirectoryName(winwsExe) ?? _currentDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        var stderrBuilder = new StringBuilder();
        var stdoutBuilder = new StringBuilder();

        _winwsProcess = new Process { StartInfo = startInfo };
        _winwsProcess.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null && stderrBuilder.Length < 4000)
                stderrBuilder.AppendLine(e.Data);
        };
        _winwsProcess.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null && stdoutBuilder.Length < 4000)
                stdoutBuilder.AppendLine(e.Data);
        };

        if (!_winwsProcess.Start())
        {
            StopInternal(killAllSystemWinws: false);
            return false;
        }

        _winwsProcess.BeginOutputReadLine();
        _winwsProcess.BeginErrorReadLine();
        ActiveStrategyName = strategy.DisplayName;

        await Task.Delay(450, ct).ConfigureAwait(false);
        if (_winwsProcess is null || _winwsProcess.HasExited)
        {
            var err = stderrBuilder.ToString().Trim();
            if (string.IsNullOrWhiteSpace(err))
                err = stdoutBuilder.ToString().Trim();

            StopInternal(killAllSystemWinws: true);
            if (!string.IsNullOrWhiteSpace(err))
                throw new InvalidOperationException(err);
            return false;
        }

        return true;
    }

    public async Task StopAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            StopInternal(killAllSystemWinws: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void ForceStop() => StopInternal(killAllSystemWinws: true, waitForExit: false);

    private void StopInternal(bool killAllSystemWinws = false, bool waitForExit = true)
    {
        try
        {
            if (_winwsProcess is { HasExited: false })
            {
                _winwsProcess.KillProcessTree();
                if (waitForExit)
                    _winwsProcess.WaitForExit(600);
            }
        }
        catch
        {
            // Ignore process kill failures when exiting.
        }
        finally
        {
            _winwsProcess?.Dispose();
            _winwsProcess = null;
            ActiveStrategyName = null;
        }

        _driverController.StopZapretAndDrivers(killAllSystemWinws, _zapretRootDir, _currentDir);
    }

    public async Task<ZapretConnectivityResult> CheckConnectivityAsync(CancellationToken ct = default)
    {
        var ytTask = ProbeUrlAsync(_probeClient, "https://www.youtube.com/generate_204", ct);
        var dcTask = ProbeUrlAsync(_probeClient, "https://discord.com/api/v10/gateway", ct);
        await Task.WhenAll(ytTask, dcTask).ConfigureAwait(false);
        return new ZapretConnectivityResult(ytTask.Result, dcTask.Result);
    }

    public async Task<ZapretAutoSelectionResult> FindAndStartFastestStrategyAsync(
        IReadOnlyList<ZapretStrategy> allStrategies,
        bool checkYouTube,
        bool checkDiscord,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        if (allStrategies.Count == 0)
            return new ZapretAutoSelectionResult(null, -1);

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

        foreach (var strategy in allStrategies)
        {
            if (candidates.Count >= 8)
                break;
            if (!candidates.Contains(strategy))
                candidates.Add(strategy);
        }

        ZapretStrategy? best = null;
        var bestMs = long.MaxValue;
        Exception? lastStartupError = null;
        var anyStarted = false;

        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            onProgress?.Invoke($"[zapret] Авто: проверка {candidate.DisplayName}...\n");

            bool started;
            try
            {
                started = await StartStrategyAsync(candidate, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastStartupError = ex;
                _logger.Warn(nameof(ZapretService), $"Стратегия {candidate.DisplayName} не запустилась: {ex.Message}");
                continue;
            }

            if (!started)
                continue;

            anyStarted = true;
            var sw = Stopwatch.StartNew();
            var ytOk = !checkYouTube || await ProbeUrlAsync(_probeClient, "https://www.youtube.com/generate_204", ct).ConfigureAwait(false);
            var dcOk = !checkDiscord || await ProbeUrlAsync(_probeClient, "https://discord.com/api/v10/gateway", ct).ConfigureAwait(false);
            sw.Stop();

            if (ytOk && dcOk && sw.ElapsedMilliseconds < bestMs)
            {
                bestMs = sw.ElapsedMilliseconds;
                best = candidate;
                if (bestMs < 450)
                    break;
            }
        }

        if (!anyStarted && lastStartupError is not null)
            throw lastStartupError;

        best ??= candidates[0];
        if (!string.Equals(ActiveStrategyName, best.DisplayName, StringComparison.OrdinalIgnoreCase) || !IsRunning)
        {
            await StartStrategyAsync(best, ct).ConfigureAwait(false);
        }

        return new ZapretAutoSelectionResult(best, bestMs == long.MaxValue ? -1 : bestMs);
    }

    private static async Task<bool> ProbeUrlAsync(HttpClient client, string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return (int)res.StatusCode >= 200 && (int)res.StatusCode < 500;
        }
        catch
        {
            return false;
        }
    }

    public override void Dispose()
    {
        StopInternal(killAllSystemWinws: false, waitForExit: false);
        if (_ownsProbeClient)
            _probeClient.Dispose();
        _lock.Dispose();
        base.Dispose();
    }
}
