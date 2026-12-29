using System.Diagnostics;
using System.Text;
using AntigravityBypassUI.Core;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;
using AntigravityBypassUI.Services;

namespace AntigravityBypassUI;

public partial class MainPage : ContentPage
{
    private const string AutoStrategyOption = "Авто";

    private readonly GitHubReleaseService _releaseService;
    private readonly BypassProcessService _processService;
    private readonly ZapretService _zapretService;
    private readonly AppSelfUpdateService _selfUpdateService;
    private readonly ISettingsStore _settings;
    private readonly IAppLogger _logger;
    private readonly AppErrorHandler _errorHandler;
    private readonly TerminalOutputProcessor _terminalProcessor = new();

    private readonly StringBuilder _consoleBuffer = new();
    private readonly StringBuilder _zapretLogBuffer = new();

    private GitHubRelease? _latestRelease;
    private GitHubAsset? _selectedAsset;
    private InstalledBinaryInfo? _installedBinary;
    private ZapretInstalledInfo? _zapretInstalled;
    private List<ZapretStrategy> _zapretStrategies = new();
    private ZapretStrategy? _selectedZapretStrategy;
    private bool _isAutoZapretStrategy = true;
    private bool _isZapretMode;
    private bool _zapretYouTubeEnabled;
    private bool _zapretDiscordEnabled;
    private bool _isZapretBusy;
    private string _antigravityVersionText = "Проверка...";
    private string _zapretVersionText = "Проверка...";
    private bool _isBusy;
    private bool _isTransitioning;
    private string? _antigravityFolderPath;
    private string? _pendingPathToSync;
    private TaskCompletionSource<bool>? _menuReadyTcs;
    private TaskCompletionSource<bool>? _subMenuReadyTcs;
    private TaskCompletionSource<bool>? _pathInputPromptTcs;
    private int _themeIndex;
    private bool _initialized;

    public MainPage(
        GitHubReleaseService releaseService,
        BypassProcessService processService,
        ZapretService zapretService,
        AppSelfUpdateService selfUpdateService,
        ISettingsStore settings,
        IAppLogger logger,
        AppErrorHandler errorHandler)
    {
        InitializeComponent();

        _releaseService = releaseService;
        _processService = processService;
        _zapretService = zapretService;
        _selfUpdateService = selfUpdateService;
        _settings = settings;
        _logger = logger;
        _errorHandler = errorHandler;

        _processService.OutputReceived += OnProcessOutputReceived;
        _processService.ProcessExited += OnProcessExited;
        _errorHandler.UiErrorOccurred += OnGlobalUiError;

        _themeIndex = ThemeManager.ClampIndex(_settings.GetInt("AppThemePalette", 0));
        ApplyTheme(_themeIndex, animate: false);
        UpdateZapretTogglesVisual(animate: false);
        UpdateZapretStatusVisual();
        DetectAntigravityFolderSafe();

#if WINDOWS
        MauiProgram.WindowActiveChanged += OnWindowActiveChanged;
#endif
    }

#if WINDOWS
    private void OnWindowActiveChanged(bool isActive)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                if (isActive)
                    SnowfallOverlay.Start();
                else
                    SnowfallOverlay.Stop();
            }
            catch (Exception ex)
            {
                _logger.Warn(nameof(MainPage), $"Ошибка переключения анимации снега: {ex.Message}");
            }
        });
    }
#endif

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_initialized)
            return;

        _initialized = true;
        await _errorHandler.RunSafeAsync(
            InitializeAsync,
            "StartupInitialize",
            msg => AppendLog($"[Ошибка запуска] {msg}\n"));
    }

    private void OnGlobalUiError(string message)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_isZapretMode)
                AppendZapretLog($"[zapret] [Ошибка] {message}\n");
            else
                AppendLog($"[Ошибка] {message}\n");
        });
    }

    private void DetectAntigravityFolderSafe()
    {
        _errorHandler.RunSafe(
            () =>
            {
                _antigravityFolderPath = AntigravityLocator.DetectFolder(_settings);
                AppendLog(_antigravityFolderPath is not null
                    ? $"Папка Antigravity: {_antigravityFolderPath}\n"
                    : "Папка Antigravity не найдена — нажмите «Файлы» для выбора.\n");
            },
            "DetectAntigravityFolder",
            msg => AppendLog($"[Предупреждение] Не удалось определить папку Antigravity: {msg}\n"));
    }

    private async Task InitializeAsync()
    {
        _selfUpdateService.CleanupStaleArtifacts();

        _errorHandler.RunSafe(
            () =>
            {
                _installedBinary = _releaseService.GetInstalledBinary();
                _zapretInstalled = _zapretService.GetInstalledInfo();
                LoadZapretStrategies();

                if (_installedBinary is not null && !string.IsNullOrWhiteSpace(_installedBinary.TagName))
                    _antigravityVersionText = FormatVersionTag(_installedBinary.TagName);

                if (_zapretInstalled is not null && !string.IsNullOrWhiteSpace(_zapretInstalled.TagName))
                    _zapretVersionText = FormatVersionTag(_zapretInstalled.TagName);

                UpdateHeaderBranding();
            },
            "LoadInitialMetadata",
            msg => AppendLog($"[Предупреждение] {msg}\n"));

        if (await CheckSelfUpdateAsync())
            return;

        await CheckLatestReleaseAsync();
        await CheckAndUpdateZapretAsync(forceDownload: false);
        UpdateHeaderBranding();
        UpdateUiState();
    }

    private async Task<bool> CheckSelfUpdateAsync()
    {
        if (Debugger.IsAttached)
            return false;

        try
        {
            var exePath = AppSelfUpdateService.GetCurrentExecutablePath();
            if (string.IsNullOrWhiteSpace(exePath))
                return false;

            var check = await _selfUpdateService.CheckForUpdateAsync(exePath);
            if (!check.UpdateAvailable || check.Release is null || check.Asset is null)
                return false;

            var tagLabel = FormatVersionTag(check.Release.TagName);
            AppendLog($"[Обновление] Найдена новая версия Bypass {tagLabel}, скачивание...\n");

            DownloadProgressPanel.IsVisible = true;
            DownloadProgressBar.Progress = 0;
            DownloadProgressLabel.Text = $"Загрузка Bypass {tagLabel}...";

            var progress = new Progress<DownloadProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    DownloadProgressBar.Progress = p.Percentage;
                    var mb = p.BytesReceived / (1024.0 * 1024.0);
                    DownloadProgressLabel.Text = p.TotalBytes is > 0
                        ? $"Bypass {tagLabel}: {p.Percentage * 100:F0}% ({mb:F1} MB)"
                        : $"Bypass {tagLabel}: {mb:F1} MB";
                });
            });

            var staged = await _selfUpdateService.DownloadAndStageUpdateAsync(
                check.Release,
                check.Asset,
                check.PackageKind,
                exePath!,
                progress);

            AppendLog($"[Обновление] Установка Bypass {tagLabel} и перезапуск...\n");
            try { _processService.ForceKillAllRelatedProcesses(); } catch { }
            try { _zapretService.ForceStop(); } catch { }

            _selfUpdateService.PrepareAndLaunchUpdater(staged, Environment.ProcessId, launch: true);
#if WINDOWS
            MauiProgram.PrepareExitForSelfUpdate();
#endif
            Environment.Exit(0);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warn(nameof(MainPage), $"Не удалось проверить/установить обновление Bypass: {ex.Message}");
            AppendLog($"[Предупреждение] Не удалось обновить Bypass автоматически: {ErrorFormatter.Format(ex)}\n");
            return false;
        }
        finally
        {
            DownloadProgressPanel.IsVisible = false;
        }
    }

    private async void OnPowerButtonClicked(object? sender, EventArgs e)
    {
        if (_isZapretMode)
        {
            await _errorHandler.RunSafeAsync(
                HandleZapretPowerClickAsync,
                "ZapretPowerClick",
                msg => AppendZapretLog($"[zapret] Ошибка запуска: {msg}\n"));
            return;
        }

        if (_isBusy || _isTransitioning)
            return;

        _isTransitioning = true;
        _terminalProcessor.InPathsSubMenu = true;
        UpdateUiState();

        try
        {
            if (_processService.IsRunning)
                await TurnOffAsync();
            else
                await TurnOnAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), "Ошибка переключения Antigravity Bypass", ex);
            AppendLog($"[Ошибка] {ErrorFormatter.Format(ex)}\n");
        }
        finally
        {
            _isTransitioning = false;
            SetPowerVisual(_isZapretMode ? _zapretService.IsRunning : _processService.IsRunning, animate: true);
            UpdateUiState();
        }
    }

    private void OnZapretModeToggleClicked(object? sender, EventArgs e)
    {
        _isZapretMode = !_isZapretMode;
        AntigravityControlsGrid.IsVisible = !_isZapretMode;
        ZapretControlsPanel.IsVisible = _isZapretMode;
        ZapretModeButton.Text = _isZapretMode ? "← Antigravity" : "Zapret";
        UpdateHeaderBranding();
        SetPowerVisual(_isZapretMode ? _zapretService.IsRunning : _processService.IsRunning, animate: false);
        RefreshConsole();
        UpdateUiState();
    }

    private void UpdateHeaderBranding()
    {
        HeaderTitleLabel.Text = _isZapretMode ? "Zapret" : "Antigravity Bypass";
        ReleaseVersionLabel.Text = _isZapretMode ? _zapretVersionText : _antigravityVersionText;
    }

    private void SetPowerVisual(bool on, bool animate)
    {
        PowerButton.IsActive = on;
        PowerButton.Text = on ? "ВЫКЛ" : "ВКЛ";
    }

    private static string FormatVersionTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return "—";

        var trimmed = tag!.Trim();
        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed : $"v{trimmed}";
    }

    private async void OnCopyLogClicked(object? sender, EventArgs e)
    {
        await _errorHandler.RunSafeAsync(
            async () =>
            {
                var activeBuffer = _isZapretMode ? _zapretLogBuffer : _consoleBuffer;
                await Clipboard.Default.SetTextAsync(activeBuffer.ToString());
            },
            "CopyLog",
            msg => AppendActiveLog($"[Ошибка копирования] {msg}\n"));
    }

    private void OnClearLogClicked(object? sender, EventArgs e)
    {
        if (_isZapretMode)
        {
            _zapretLogBuffer.Clear();
            ConsoleOutputLabel.Text = string.Empty;
            return;
        }

        _consoleBuffer.Clear();
        _terminalProcessor.ClearRecentKeys();
        ConsoleOutputLabel.Text = string.Empty;
    }

    private void AppendActiveLog(string text)
    {
        if (_isZapretMode)
            AppendZapretLog(text);
        else
            AppendLog(text);
    }

    private void AppendLog(string text)
    {
        _consoleBuffer.Append(text);
        if (!_isZapretMode)
            RefreshConsole();
    }

    private void AppendZapretLog(string text)
    {
        _zapretLogBuffer.Append(text);
        if (_isZapretMode)
            RefreshConsole();
    }

    private void RefreshConsole()
    {
        var activeBuffer = _isZapretMode ? _zapretLogBuffer : _consoleBuffer;
        if (activeBuffer.Length > 12000)
            activeBuffer.Remove(0, activeBuffer.Length - 9000);

        ConsoleOutputLabel.Text = activeBuffer.Length > 0
            ? activeBuffer.ToString()
            : (_isZapretMode ? "Zapret готов к запуску..." : "Ожидание запуска...");

        _ = ConsoleScrollView.ScrollToAsync(0, double.MaxValue, animated: false);
    }

    private void SetBusy(bool isBusy)
    {
        _isBusy = isBusy;
        UpdateUiState();
    }

    private void UpdateUiState()
    {
        var isRunning = _processService.IsRunning;
        var canUseTools = isRunning && !_isTransitioning;

        SetupFilesButton.IsEnabled = !_isTransitioning;
        SetupConnectionButton.IsEnabled = canUseTools;
        PathsButton.IsEnabled = canUseTools;
        CheckStatusButton.IsEnabled = canUseTools;
        SaveDiagnosticsButton.IsEnabled = canUseTools;
        AntigravityUpdateButton.IsEnabled = !(_isBusy || _isTransitioning);

        ZapretFilesButton.IsEnabled = !_isTransitioning;
        ZapretPathsButton.IsEnabled = canUseTools;
        ZapretConnectionButton.IsEnabled = canUseTools;
        ZapretUpdateListsButton.IsEnabled = !_isZapretBusy;
        ZapretCheckButton.IsEnabled = !_isZapretBusy;

        PowerButton.IsEnabled = _isZapretMode
            ? !_isZapretBusy
            : !(_isBusy || _isTransitioning);
    }
}
