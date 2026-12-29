using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Media;
using AntigravityBypassUI.Core;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;

namespace BypassAppUI.Win7;

public partial class MainWindow : Window
{
    private const string AutoStrategyOption = "Авто";

    private readonly GitHubReleaseService _releaseService;
    private readonly BypassProcessService _processService;
    private readonly ZapretService _zapretService;
    private readonly AppSelfUpdateService _selfUpdateService;
    private readonly ISettingsStore _settings;
    private readonly IAppLogger _logger;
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
    private bool _isBusy;
    private bool _isTransitioning;
    private bool _isZapretBusy;
    private bool _suppressStrategyEvent;
    private string _antigravityVersionText = "Проверка...";
    private string _zapretVersionText = "Проверка...";
    private string? _antigravityFolderPath;
    private string? _pendingPathToSync;
    private TaskCompletionSource<bool>? _menuReadyTcs;
    private TaskCompletionSource<bool>? _subMenuReadyTcs;
    private TaskCompletionSource<bool>? _pathInputPromptTcs;
    private int _themeIndex;
    private bool _initialized;

    public MainWindow(
        GitHubReleaseService releaseService,
        BypassProcessService processService,
        ZapretService zapretService,
        AppSelfUpdateService selfUpdateService,
        ISettingsStore settings,
        IAppLogger logger)
    {
        InitializeComponent();

        _releaseService = releaseService;
        _processService = processService;
        _zapretService = zapretService;
        _selfUpdateService = selfUpdateService;
        _settings = settings;
        _logger = logger;

        _processService.OutputReceived += OnProcessOutputReceived;
        _processService.ProcessExited += OnProcessExited;

        _themeIndex = Math.Max(0, Math.Min(1, _settings.GetInt("AppThemePalette", 0)));
        ApplyTheme(_themeIndex);
        UpdateZapretStatusVisual();
        DetectAntigravityFolderSafe();

        Loaded += async (_, _) =>
        {
            if (_initialized)
                return;

            _initialized = true;
            await RunSafeAsync(InitializeAsync, "Win7Startup", msg => AppendLog($"[Ошибка запуска] {msg}\n"));
        };
    }

    private void DetectAntigravityFolderSafe()
    {
        try
        {
            _antigravityFolderPath = AntigravityLocator.DetectFolder(_settings);
            AppendLog(_antigravityFolderPath is not null
                ? $"Папка Antigravity: {_antigravityFolderPath}\n"
                : "Папка Antigravity не найдена — нажмите «Файлы» для выбора.\n");
        }
        catch (Exception ex)
        {
            _logger.Warn(nameof(MainWindow), $"Не удалось определить папку Antigravity: {ex.Message}");
        }
    }

    private async Task InitializeAsync()
    {
        _selfUpdateService.CleanupStaleArtifacts();

        if (PlatformCompat.IsWindows7OrOlder())
        {
            AppendLog("[Windows 7] Включён режим совместимости Windows 7 SP1. Режим Zapret поддерживается полностью.\n");
        }

        _installedBinary = _releaseService.GetInstalledBinary();
        _zapretInstalled = _zapretService.GetInstalledInfo();
        LoadZapretStrategies();

        if (_installedBinary is not null && !string.IsNullOrWhiteSpace(_installedBinary.TagName))
            _antigravityVersionText = FormatVersionTag(_installedBinary.TagName);
        if (_zapretInstalled is not null && !string.IsNullOrWhiteSpace(_zapretInstalled.TagName))
            _zapretVersionText = FormatVersionTag(_zapretInstalled.TagName);

        UpdateHeaderBranding();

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

            DownloadProgressPanel.Visibility = Visibility.Visible;
            DownloadProgressBar.Value = 0;
            DownloadProgressLabel.Text = $"Загрузка Bypass {tagLabel}...";

            var progress = new Progress<DownloadProgress>(p =>
            {
                Dispatcher.Invoke(() =>
                {
                    DownloadProgressBar.Value = p.Percentage;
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

            _selfUpdateService.PrepareAndLaunchUpdater(staged, Process.GetCurrentProcess().Id, launch: true);
            Application.Current.Shutdown();
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warn(nameof(MainWindow), $"Не удалось обновить Bypass автоматически: {ex.Message}");
            AppendLog($"[Предупреждение] Не удалось обновить Bypass автоматически: {ErrorFormatter.Format(ex)}\n");
            return false;
        }
        finally
        {
            DownloadProgressPanel.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnPowerButtonClicked(object sender, RoutedEventArgs e)
    {
        if (_isZapretMode)
        {
            await RunSafeAsync(HandleZapretPowerClickAsync, "ZapretPower", msg => AppendZapretLog($"[zapret] Ошибка: {msg}\n"));
            return;
        }

        if (_isBusy || _isTransitioning)
            return;

        _isTransitioning = true;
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
            _logger.Error(nameof(MainWindow), "Ошибка переключения Antigravity Bypass", ex);
            AppendLog($"[Ошибка] {ErrorFormatter.Format(ex)}\n");
        }
        finally
        {
            _isTransitioning = false;
            UpdatePowerVisual();
            UpdateUiState();
        }
    }

    private void OnZapretModeToggleClicked(object sender, RoutedEventArgs e)
    {
        _isZapretMode = !_isZapretMode;
        AntigravityControlsGrid.Visibility = _isZapretMode ? Visibility.Collapsed : Visibility.Visible;
        ZapretControlsPanel.Visibility = _isZapretMode ? Visibility.Visible : Visibility.Collapsed;
        ZapretModeButton.Content = _isZapretMode ? "← Antigravity" : "Zapret";
        UpdateHeaderBranding();
        UpdatePowerVisual();
        RefreshConsole();
        UpdateUiState();
    }

    private void OnThemeSwitchClicked(object sender, RoutedEventArgs e)
    {
        _themeIndex = (_themeIndex + 1) % 2;
        _settings.SetInt("AppThemePalette", _themeIndex);
        ApplyTheme(_themeIndex);
    }

    private void ApplyTheme(int index)
    {
        var isOcean = index == 1;
        ThemeButton.Content = isOcean ? "Тема: Океан" : "Тема: Графит";

        CanvasBgBrush.GradientStops[0].Color = (Color)ColorConverter.ConvertFromString(isOcean ? "#0C192C" : "#0A0C10");
        CanvasBgBrush.GradientStops[1].Color = (Color)ColorConverter.ConvertFromString(isOcean ? "#142947" : "#101319");
        CanvasBgBrush.GradientStops[2].Color = (Color)ColorConverter.ConvertFromString(isOcean ? "#1B365C" : "#151922");
    }

    private void OnSettingsClicked(object sender, RoutedEventArgs e)
    {
        var agUrl = PromptText("Настройки Antigravity Bypass", "GitHub Releases URL (оставьте пустым, чтобы не менять):", _releaseService.CurrentRepoUrl);
        if (agUrl is not null && !string.IsNullOrWhiteSpace(agUrl) && !string.Equals(agUrl.Trim(), _releaseService.CurrentRepoUrl, StringComparison.OrdinalIgnoreCase))
        {
            if (!_releaseService.SetRepoUrl(agUrl))
            {
                MessageBox.Show("Некорректная ссылка GitHub.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                AppendLog($"Источник обновлений: {_releaseService.CurrentRepoUrl}\n");
                _ = RunSafeAsync(CheckLatestReleaseAsync, "SettingsAgUpdate");
            }
        }

        var zapUrl = PromptText("Настройки Zapret", "GitHub Releases URL (оставьте пустым, чтобы не менять):", _zapretService.CurrentRepoUrl);
        if (zapUrl is not null && !string.IsNullOrWhiteSpace(zapUrl) && !string.Equals(zapUrl.Trim(), _zapretService.CurrentRepoUrl, StringComparison.OrdinalIgnoreCase))
        {
            if (!_zapretService.SetRepoUrl(zapUrl))
            {
                MessageBox.Show("Некорректная ссылка GitHub.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                AppendZapretLog($"[zapret] Источник обновлений: {_zapretService.CurrentRepoUrl}\n");
                _ = RunSafeAsync(() => CheckAndUpdateZapretAsync(forceDownload: true), "SettingsZapUpdate");
            }
        }
    }

    private void OnFaqClicked(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "1. Режим Zapret (YouTube / Discord):\n" +
            "Переключитесь на вкладку «Zapret», выберите YouTube и/или Discord и нажмите «ВКЛ».\n" +
            "Если стратегия не найдена или WinDivert занят, программа автоматически остановит службу WinDivert и безопасно обновит файлы.\n\n" +
            "2. Windows 7 SP1:\n" +
            "Режим Zapret работает на Windows 7 SP1 (требуется .NET Framework 4.7.2+ и права администратора).\n" +
            "Консольный Antigravity Bypass CLI (v3.2+) использует системные API Windows 8+ и на Windows 7 может не запускаться.",
            "FAQ — Bypass (Windows 7 Edition)",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void OnCopyLogClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var activeBuffer = _isZapretMode ? _zapretLogBuffer : _consoleBuffer;
            Clipboard.SetText(activeBuffer.ToString());
        }
        catch (Exception ex)
        {
            _logger.Warn(nameof(MainWindow), $"Ошибка копирования в буфер обмена: {ex.Message}");
        }
    }

    private void OnClearLogClicked(object sender, RoutedEventArgs e)
    {
        if (_isZapretMode)
            _zapretLogBuffer.Clear();
        else
        {
            _consoleBuffer.Clear();
            _terminalProcessor.ClearRecentKeys();
        }

        RefreshConsole();
    }

    private void UpdateHeaderBranding()
    {
        HeaderTitleLabel.Text = _isZapretMode ? "Zapret" : "Antigravity Bypass";
        ReleaseVersionLabel.Text = _isZapretMode ? _zapretVersionText : _antigravityVersionText;
    }

    private void UpdatePowerVisual()
    {
        var active = _isZapretMode ? _zapretService.IsRunning : _processService.IsRunning;
        PowerButton.Content = active ? "ВЫКЛ" : "ВКЛ";
        PowerButton.Background = active
            ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#44EF4444"))
            : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#22DCEBFF"));
    }

    private static string FormatVersionTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return "—";

        var trimmed = tag!.Trim();
        return trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? trimmed : $"v{trimmed}";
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

        ConsoleOutputBox.Text = activeBuffer.Length > 0
            ? activeBuffer.ToString()
            : (_isZapretMode ? "Zapret готов к запуску..." : "Ожидание запуска...");
        ConsoleOutputBox.ScrollToEnd();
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

        ZapretFilesButton.IsEnabled = !_isZapretBusy;
        ZapretUpdateButton.IsEnabled = !_isZapretBusy;
        ZapretCheckButton.IsEnabled = !_isZapretBusy;
        ZapretStrategyCombo.IsEnabled = !_isZapretBusy;

        PowerButton.IsEnabled = _isZapretMode ? !_isZapretBusy : !(_isBusy || _isTransitioning);
    }

    private async Task RunSafeAsync(Func<Task> action, string context, Action<string>? onError = null)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            _logger.Info(context, "Операция отменена.");
        }
        catch (Exception ex)
        {
            _logger.Error(context, $"Ошибка в {context}", ex);
            var formatted = ErrorFormatter.Format(ex);
            if (onError is not null)
                onError(formatted);
            else
                AppendLog($"[Ошибка] {formatted}\n");
        }
    }

    private static string? PickFolder(string description, string? initialDir)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = description,
            ShowNewFolderButton = false
        };
        if (!string.IsNullOrWhiteSpace(initialDir) && System.IO.Directory.Exists(initialDir))
            dialog.SelectedPath = initialDir!;

        return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK
            ? dialog.SelectedPath
            : null;
    }

    private static string? PromptText(string title, string caption, string initialValue = "")
    {
        var prompt = new Window
        {
            Title = title,
            Width = 460,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#101319")),
            Foreground = Brushes.White
        };

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = caption, Margin = new Thickness(0, 0, 0, 8) });

        var input = new System.Windows.Controls.TextBox { Text = initialValue, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(6) };
        panel.Children.Add(input);

        var buttons = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new System.Windows.Controls.Button { Content = "ОК", Width = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new System.Windows.Controls.Button { Content = "Отмена", Width = 80, IsCancel = true };
        ok.Click += (_, _) => prompt.DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        prompt.Content = panel;
        return prompt.ShowDialog() == true ? input.Text : null;
    }
}
