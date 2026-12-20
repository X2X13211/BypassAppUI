using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AntigravityBypassUI.Models;
using AntigravityBypassUI.Services;
#if WINDOWS
using AntigravityBypassUI.Platforms.Windows;
using WinRT.Interop;
#endif

namespace AntigravityBypassUI;

public partial class MainPage : ContentPage
{
    private readonly GitHubReleaseService _releaseService;
    private readonly BypassProcessService _processService;
    private readonly ZapretService _zapretService;
    private readonly StringBuilder _consoleBuffer = new();
    private readonly StringBuilder _zapretLogBuffer = new();
    private readonly StringBuilder _incomingLineBuffer = new();
    private bool _inStatusBox;

    private const string AutoStrategyOption = "Авто";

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
    private bool _closePromptAnswered;
    private bool _savePathPromptAnswered;
    private bool _proxyPromptAnswered;
    private bool _autofixPromptAnswered;
    private bool _inPathsSubMenu;
    private bool _errorLogMode;
    private string? _antigravityFolderPath;
    private string? _pendingPathToSync;
    private TaskCompletionSource<bool>? _menuReadyTcs;
    private TaskCompletionSource<bool>? _subMenuReadyTcs;
    private TaskCompletionSource<bool>? _pathInputPromptTcs;
    private DateTime _lastEnterSentUtc = DateTime.MinValue;
    private DateTime _lastOutputUtc = DateTime.UtcNow;
    private readonly Queue<string> _recentKeys = new();
    private readonly HashSet<string> _recentKeySet = new();
    private int _progressLineStart = -1;
    private string? _progressKey;
    private int _themeIndex;

    private sealed record GlassThemePalette(
        string Name,
        Color Swatch,
        Color CanvasBase,
        Color CanvasMid,
        Color CanvasDeep,
        Color Orb1Start,
        Color Orb1Mid,
        Color Orb2Start,
        Color Orb2Mid,
        Color Orb3Start,
        Color Orb3Mid);

    private static readonly GlassThemePalette[] Themes =
    [
        new(
            "Графит",
            Color.FromArgb("#8E9BAE"),
            Color.FromArgb("#0A0C10"),
            Color.FromArgb("#101319"),
            Color.FromArgb("#151922"),
            Color.FromArgb("#884B5568"),
            Color.FromArgb("#442E3646"),
            Color.FromArgb("#77394252"),
            Color.FromArgb("#44232A36"),
            Color.FromArgb("#66343C4A"),
            Color.FromArgb("#33202632")),
        new(
            "Океан",
            Color.FromArgb("#84B5CD"),
            Color.FromArgb("#0C192C"),
            Color.FromArgb("#142947"),
            Color.FromArgb("#1B365C"),
            Color.FromArgb("#CC84B5CD"),
            Color.FromArgb("#884A78A8"),
            Color.FromArgb("#CC395071"),
            Color.FromArgb("#AA2A466B"),
            Color.FromArgb("#BB355078"),
            Color.FromArgb("#88253A5C"))
    ];

    public MainPage(
        GitHubReleaseService releaseService,
        BypassProcessService processService,
        ZapretService zapretService)
    {
        InitializeComponent();

        _releaseService = releaseService;
        _processService = processService;
        _zapretService = zapretService;

        _processService.OutputReceived += OnProcessOutputReceived;
        _processService.ProcessExited += OnProcessExited;

        _themeIndex = Math.Clamp(Preferences.Default.Get("AppThemePalette", 0), 0, Themes.Length - 1);
        ApplyTheme(_themeIndex, animate: false);
        UpdateZapretTogglesVisual(animate: false);
        UpdateZapretStatusVisual();
        DetectAntigravityFolder();
#if WINDOWS
        MauiProgram.WindowActiveChanged += OnWindowActiveChanged;
#endif
    }

#if WINDOWS
    private void OnWindowActiveChanged(bool isActive)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (isActive)
                SnowfallOverlay.Start();
            else
                SnowfallOverlay.Stop();
        });
    }
#endif

    private void DetectAntigravityFolder()
    {
        var saved = Preferences.Default.Get("AntigravityFolderPath", string.Empty);
        if (!string.IsNullOrWhiteSpace(saved) && Directory.Exists(saved))
        {
            _antigravityFolderPath = saved;
            AppendLog($"Папка Antigravity: {_antigravityFolderPath}\n");
            return;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        var candidates = new List<string>();
        try
        {
            foreach (var proc in Process.GetProcessesByName("Antigravity"))
            {
                try
                {
                    var exePath = proc.MainModule?.FileName;
                    var dir = Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrWhiteSpace(dir))
                        candidates.Add(dir);
                }
                catch
                {
                    // Ignore inaccessible process
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore process enumeration errors
        }

        candidates.Add(Path.Combine(localAppData, "Programs", "Antigravity"));
        candidates.Add(Path.Combine(localAppData, "Antigravity"));
        candidates.Add(Path.Combine(programFiles, "Antigravity"));
        candidates.Add(Path.Combine(programFilesX86, "Antigravity"));

        foreach (var dir in candidates)
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                _antigravityFolderPath = dir;
                Preferences.Default.Set("AntigravityFolderPath", dir);
                AppendLog($"Папка Antigravity: {dir}\n");
                return;
            }
        }

        AppendLog("Папка Antigravity не найдена — нажмите «Файлы» для выбора.\n");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_latestRelease is null)
        {
            await InitializeAsync();
        }
    }

    private async void OnPixelSplashCompleted(object? sender, EventArgs e)
    {
        PixelSplashOverlay.InputTransparent = true;
        await PixelSplashOverlay.FadeTo(0, 480, Easing.CubicOut);
        PixelSplash.Stop();
        PixelSplashOverlay.IsVisible = false;
        RootGrid.Children.Remove(PixelSplashOverlay);
#if WINDOWS
        MauiProgram.TrimWorkingSet();
#endif
    }

    private async Task InitializeAsync()
    {
        _installedBinary = _releaseService.GetInstalledBinary();
        _zapretInstalled = _zapretService.GetInstalledInfo();
        LoadZapretStrategies();

        if (_installedBinary is not null && !string.IsNullOrWhiteSpace(_installedBinary.TagName))
        {
            _antigravityVersionText = FormatVersionTag(_installedBinary.TagName);
        }

        if (_zapretInstalled is not null && !string.IsNullOrWhiteSpace(_zapretInstalled.TagName))
        {
            _zapretVersionText = FormatVersionTag(_zapretInstalled.TagName);
        }

        UpdateHeaderBranding();
        await CheckLatestReleaseAsync();
        _ = CheckAndUpdateZapretAsync(forceDownload: false);
        UpdateHeaderBranding();
        UpdateUiState();
    }

    private async Task StartBinaryAsync()
    {
        if (_installedBinary is null || _processService.IsRunning)
            return;

        try
        {
            ResetTerminalState();
            await _processService.StartAsync(_installedBinary.ExecutablePath);
        }
        catch (Exception ex)
        {
            _errorLogMode = true;
            AppendLog($"[Ошибка запуска] {ex.Message}\n");
        }
    }

    private async Task CheckLatestReleaseAsync()
    {
        SetBusy(true);
        try
        {
            _latestRelease = await _releaseService.GetLatestReleaseAsync();
            if (_latestRelease is null)
            {
                _antigravityVersionText = "Релизы не найдены";
                UpdateHeaderBranding();
                AppendLog("Релизы не найдены.\n");
                return;
            }

            _selectedAsset = _releaseService.SelectAssetForCurrentOs(_latestRelease);
            _antigravityVersionText = FormatVersionTag(_latestRelease.TagName);
            UpdateHeaderBranding();

            if (_selectedAsset is not null)
            {
                AppendLog($"Найден релиз {_latestRelease.TagName}: {_selectedAsset.Name}\n");
            }
            else
            {
                AppendLog($"В релизе {_latestRelease.TagName} не найден бинарный файл для текущей ОС.\n");
            }

            // Auto-download if nothing is installed or a newer version is available
            var needsDownload = (_installedBinary is null
                || !string.Equals(_installedBinary.TagName, _latestRelease.TagName, StringComparison.OrdinalIgnoreCase))
                && _selectedAsset is not null;

            if (needsDownload)
            {
                await DownloadCurrentAssetAsync();
            }
            else if (_installedBinary is not null)
            {
                AppendLog($"Установлена актуальная версия {_installedBinary.TagName}.\n");
            }
        }
        catch (Exception ex)
        {
            _antigravityVersionText = "Ошибка сети";
            UpdateHeaderBranding();
            AppendLog($"[Ошибка] {ex.Message}\n");
        }
        finally
        {
            SetBusy(false);
            UpdateUiState();
        }
    }

    private async Task<bool> DownloadCurrentAssetAsync()
    {
        if (_latestRelease is null || _selectedAsset is null)
            return false;

        DownloadProgressPanel.IsVisible = true;
        DownloadProgressBar.Progress = 0;
        DownloadProgressLabel.Text = "Подключение...";
        SetBusy(true);

        try
        {
            AppendLog($"[Загрузка] Скачивание {_selectedAsset.Name}...\n");

            var progress = new Progress<DownloadProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    DownloadProgressBar.Progress = p.Percentage;
                    var downloadedMb = p.BytesReceived / (1024.0 * 1024.0);
                    if (p.TotalBytes is > 0)
                    {
                        var totalMb = p.TotalBytes.Value / (1024.0 * 1024.0);
                        DownloadProgressLabel.Text = $"{p.Percentage * 100:F0}% ({downloadedMb:F1} / {totalMb:F1} MB)";
                    }
                    else
                    {
                        DownloadProgressLabel.Text = $"{downloadedMb:F1} MB";
                    }
                });
            });

            _installedBinary = await _releaseService.DownloadAndPrepareAssetAsync(
                _latestRelease,
                _selectedAsset,
                progress);

            AppendLog($"[Готово] Сохранено в: {_installedBinary.ExecutablePath}\n");
            return true;
        }
        catch (Exception ex)
        {
            AppendLog($"[Ошибка загрузки] {ex.Message}\n");
            return false;
        }
        finally
        {
            DownloadProgressPanel.IsVisible = false;
            SetBusy(false);
            UpdateUiState();
        }
    }

    private async void OnPowerButtonClicked(object? sender, EventArgs e)
    {
        if (_isZapretMode)
        {
            if (_isZapretBusy)
                return;

            if (_zapretService.IsRunning)
            {
                await StopZapretAsync();
            }
            else
            {
                if (!_zapretYouTubeEnabled && !_zapretDiscordEnabled)
                {
                    AppendZapretLog("[zapret] Выберите YouTube и/или Discord перед включением.\n");
                    return;
                }

                await StartZapretAsync();
            }

            SetPowerVisual(_zapretService.IsRunning, animate: true);
            UpdateUiState();
            return;
        }

        if (_isBusy || _isTransitioning)
            return;

        _isTransitioning = true;
        _inPathsSubMenu = true;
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
            AppendLog($"[Ошибка] {ex.Message}\n");
        }
        finally
        {
            _isTransitioning = false;
            SetPowerVisual(_isZapretMode ? _zapretService.IsRunning : _processService.IsRunning, animate: true);
            UpdateUiState();
        }
    }

    private async Task TurnOnAsync()
    {
        SetPowerVisual(true, animate: true);

        if (_latestRelease is null || _selectedAsset is null)
        {
            await CheckLatestReleaseAsync();
        }

        var needsDownload = _installedBinary is null
            || (_latestRelease is not null
                && !string.Equals(_installedBinary.TagName, _latestRelease.TagName, StringComparison.OrdinalIgnoreCase));

        if (needsDownload && _selectedAsset is not null)
        {
            var ok = await DownloadCurrentAssetAsync();
            if (!ok && _installedBinary is null)
                return;
        }

        if (_installedBinary is null)
        {
            AppendLog("[Ошибка] Программа не загружена. Проверьте подключение к интернету.\n");
            return;
        }

        PrepareMenuWait();
        await StartBinaryAsync();
        if (!_processService.IsRunning)
            return;

        UpdateUiState();

        if (!await WaitForMenuAsync(TimeSpan.FromSeconds(20)))
        {
            _errorLogMode = true;
            AppendLog("[Предупреждение] Меню программы не появилось вовремя.\n");
        }

        if (!string.IsNullOrWhiteSpace(_pendingPathToSync))
        {
            var pathToSync = _pendingPathToSync;
            _pendingPathToSync = null;
            await SyncPathToCliAsync(pathToSync);
        }

        _errorLogMode = false;
        AppendLog("Включение обхода...\n");
        await SendCommandAsync("1", echoLabel: null);
        await WaitForMenuAsync(TimeSpan.FromSeconds(45));
    }

    private async Task TurnOffAsync()
    {
        if (_processService.IsRunning)
        {
            _errorLogMode = false;
            AppendLog("Отключение обхода...\n");
            await SendCommandAsync("6", echoLabel: null);
            await WaitForMenuAsync(TimeSpan.FromSeconds(25));
            await _processService.StopAsync();
        }

        ResetCliStatusCard();
        ResetTerminalState();
        AppendLog("Обход отключён.\n");
    }

    private void PrepareMenuWait()
    {
        _menuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void PrepareSubMenuWait()
    {
        _subMenuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void PreparePathInputWait()
    {
        _pathInputPromptTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task<bool> WaitForTcsAsync(TaskCompletionSource<bool>? tcs, TimeSpan timeout)
    {
        if (tcs is null)
            return false;

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        return completed == tcs.Task && tcs.Task.Result;
    }

    // Waits for the CLI menu prompt, then for the output to go quiet so the result of the command is complete.
    private async Task<bool> WaitForMenuAsync(TimeSpan timeout)
    {
        var tcs = _menuReadyTcs;
        if (tcs is null)
            return false;

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        if (completed != tcs.Task || !tcs.Task.Result)
            return false;

        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline && (DateTime.UtcNow - _lastOutputUtc).TotalMilliseconds < 1200)
        {
            await Task.Delay(150);
        }

        return true;
    }

    private async Task SendCommandAsync(string command, string? echoLabel = null)
    {
        if (!_processService.IsRunning)
            return;

        _errorLogMode = false;
        ClearRecentKeys();
        PrepareMenuWait();
        if (!string.IsNullOrWhiteSpace(echoLabel))
            AppendLog($"{echoLabel}\n");
        await _processService.SendInputAsync(command);
    }

    private async void OnAntigravityUpdateClicked(object? sender, EventArgs e)
    {
        if (_isBusy || _isTransitioning)
            return;

        AppendLog("Проверка обновлений Antigravity Bypass...\n");
        await CheckLatestReleaseAsync();
    }

    private async void OnQuickCommandClicked(object? sender, EventArgs e)
    {
        if (sender is not Controls.LiquidGlassButton btn || !_processService.IsRunning || _isTransitioning)
            return;

        var cmd = btn.CommandParameter?.ToString() ?? string.Empty;
        var label = cmd switch
        {
            "3" => "Настройка соединения...",
            "5" => "Проверка подключения...",
            "7" => "Сбор диагностики...",
            _ => null
        };

        _isTransitioning = true;
        UpdateUiState();
        try
        {
            await SendCommandAsync(cmd, label);
            if (!await WaitForMenuAsync(TimeSpan.FromSeconds(45)))
            {
                _errorLogMode = true;
                AppendLog("[Предупреждение] Операция не завершилась вовремя.\n");
            }
        }
        catch (Exception ex)
        {
            _errorLogMode = true;
            AppendLog($"[Ошибка] {ex.Message}\n");
        }
        finally
        {
            _isTransitioning = false;
            UpdateUiState();
        }
    }

    private async void OnSelectFilesFolderClicked(object? sender, EventArgs e)
    {
        if (_isTransitioning)
            return;

        string? selectedPath = null;

#if WINDOWS
        var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        var hwnd = nativeWindow is not null ? WindowNative.GetWindowHandle(nativeWindow) : IntPtr.Zero;
        selectedPath = await FolderPickerHelper.PickFolderAsync(
            hwnd,
            "Выберите папку Antigravity",
            _antigravityFolderPath);
#endif

        if (string.IsNullOrWhiteSpace(selectedPath) || !Directory.Exists(selectedPath))
            return;

        if (!IsValidAntigravityFolder(selectedPath))
        {
            AppendLog($"[Ошибка] Выбранная папка не похожа на каталог Antigravity: {selectedPath}\n");
            await DisplayAlert(
                "Ошибка",
                "В выбранной папке не найдены файлы Antigravity.\nВыберите папку, в которой установлен Antigravity.",
                "ОК");
            return;
        }

        _antigravityFolderPath = selectedPath;
        Preferences.Default.Set("AntigravityFolderPath", selectedPath);
        AppendLog($"Выбрана папка Antigravity: {selectedPath}\n");

        if (_processService.IsRunning)
        {
            _isTransitioning = true;
            UpdateUiState();
            try
            {
                await SyncPathToCliAsync(selectedPath);
                await DisplayAlert("Готово", $"Папка Antigravity успешно загружена и применена:\n{selectedPath}", "ОК");
            }
            catch (Exception ex)
            {
                _errorLogMode = true;
                AppendLog($"[Ошибка] {ex.Message}\n");
                await DisplayAlert("Ошибка", $"Не удалось применить папку Antigravity:\n{ex.Message}", "ОК");
            }
            finally
            {
                _isTransitioning = false;
                UpdateUiState();
            }
        }
        else
        {
            _pendingPathToSync = selectedPath;
            await DisplayAlert("Готово", $"Папка Antigravity успешно выбрана:\n{selectedPath}", "ОК");
        }
    }

    private static bool IsValidAntigravityFolder(string folderPath)
    {
        if (File.Exists(Path.Combine(folderPath, "Antigravity.exe"))
            || File.Exists(Path.Combine(folderPath, "antigravity.cmd"))
            || Directory.Exists(Path.Combine(folderPath, "resources"))
            || Directory.Exists(Path.Combine(folderPath, "bin")))
        {
            return true;
        }

        try
        {
            return Directory.GetFiles(folderPath, "*antigravity*", SearchOption.TopDirectoryOnly).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private async void OnSelectZapretFolderClicked(object? sender, EventArgs e)
    {
        if (_isZapretBusy)
            return;

        string? selectedPath = null;

#if WINDOWS
        var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        var hwnd = nativeWindow is not null ? WindowNative.GetWindowHandle(nativeWindow) : IntPtr.Zero;
        selectedPath = await FolderPickerHelper.PickFolderAsync(
            hwnd,
            "Выберите папку с конфигами Zapret",
            _zapretService.CurrentDirectory);
#endif

        if (string.IsNullOrWhiteSpace(selectedPath) || !Directory.Exists(selectedPath))
            return;

        var wasRunning = _zapretService.IsRunning;
        var (success, message) = _zapretService.LoadCustomConfigFolder(selectedPath);

        if (!success)
        {
            AppendZapretLog($"[zapret] Ошибка: {message}\n");
            await DisplayAlert("Ошибка", message, "ОК");
            return;
        }

        LoadZapretStrategies();
        AppendZapretLog($"[zapret] {message.Replace("\n", " ")}\n");

        if (wasRunning && (_zapretYouTubeEnabled || _zapretDiscordEnabled))
        {
            await StartZapretAsync();
        }

        await DisplayAlert("Готово", message, "ОК");
    }

    private async Task SyncPathToCliAsync(string folderPath)
    {
        _errorLogMode = false;
        ClearRecentKeys();
        PrepareSubMenuWait();
        await _processService.SendInputAsync("4");

        if (!await WaitForTcsAsync(_subMenuReadyTcs, TimeSpan.FromSeconds(8)))
            return;

        _savePathPromptAnswered = false;
        PreparePathInputWait();
        PrepareSubMenuWait();
        await _processService.SendInputAsync("1");
        await WaitForTcsAsync(_pathInputPromptTcs, TimeSpan.FromSeconds(5));
        await _processService.SendInputAsync(folderPath);
        await WaitForTcsAsync(_subMenuReadyTcs, TimeSpan.FromSeconds(15));

        PrepareMenuWait();
        await _processService.SendInputAsync("0");
        await WaitForTcsAsync(_menuReadyTcs, TimeSpan.FromSeconds(8));
    }

    private async void OnPathsClicked(object? sender, EventArgs e)
    {
        if (!_processService.IsRunning || _isTransitioning)
            return;

        _isTransitioning = true;
        _inPathsSubMenu = true;
        UpdateUiState();

        try
        {
            ClearRecentKeys();
            PrepareSubMenuWait();
            await _processService.SendInputAsync("4");

            var enteredSubMenu = await WaitForTcsAsync(_subMenuReadyTcs, TimeSpan.FromSeconds(8));
            if (!enteredSubMenu)
            {
                AppendLog("[Предупреждение] Подменю путей не открылось вовремя.\n");
                return;
            }

            // Give output a brief moment to settle so saved paths are visible in the log
            await Task.Delay(250);

            var action = await DisplayActionSheet(
                "Пути к Antigravity",
                "Назад",
                null,
                "Добавить путь",
                "Убрать сохранённый путь");

            if (action == "Добавить путь")
            {
                var path = await DisplayPromptAsync(
                    "Добавить путь",
                    "Укажите путь к папке или файлу Antigravity:",
                    "Сохранить",
                    "Отмена",
                    placeholder: @"C:\Users\...\Antigravity");

                if (!string.IsNullOrWhiteSpace(path))
                {
                    _savePathPromptAnswered = false;
                    PreparePathInputWait();
                    PrepareSubMenuWait();
                    await _processService.SendInputAsync("1");
                    await WaitForTcsAsync(_pathInputPromptTcs, TimeSpan.FromSeconds(5));
                    AppendLog($"> {path.Trim()}\n");
                    await _processService.SendInputAsync(path.Trim());
                    await WaitForTcsAsync(_subMenuReadyTcs, TimeSpan.FromSeconds(15));
                }
            }
            else if (action == "Убрать сохранённый путь")
            {
                var number = await DisplayPromptAsync(
                    "Убрать сохранённый путь",
                    "Введите номер пути из журнала событий:",
                    "Удалить",
                    "Отмена",
                    keyboard: Keyboard.Numeric);

                if (!string.IsNullOrWhiteSpace(number))
                {
                    PrepareSubMenuWait();
                    await _processService.SendInputAsync("2");
                    await Task.Delay(350);
                    AppendLog($"> {number.Trim()}\n");
                    await _processService.SendInputAsync(number.Trim());
                    await WaitForTcsAsync(_subMenuReadyTcs, TimeSpan.FromSeconds(10));
                }
            }

            // Always exit submenu back to the main menu [0-7]
            PrepareMenuWait();
            await _processService.SendInputAsync("0");
            await WaitForTcsAsync(_menuReadyTcs, TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            AppendLog($"[Ошибка] {ex.Message}\n");
        }
        finally
        {
            _inPathsSubMenu = false;
            _isTransitioning = false;
            UpdateUiState();
        }
    }

    private void SetPowerVisual(bool on, bool animate)
    {
        PowerButton.IsActive = on;
        PowerButton.Text = on ? "ВЫКЛ" : "ВКЛ";
    }

    private async void OnThemeSwitcherTapped(object? sender, TappedEventArgs e)
    {
        await ThemeToggleTrack.ScaleTo(0.95, 65, Easing.CubicOut);
        await ThemeToggleTrack.ScaleTo(1.0, 95, Easing.CubicIn);
        _themeIndex = (_themeIndex + 1) % Themes.Length;
        Preferences.Default.Set("AppThemePalette", _themeIndex);
        ApplyTheme(_themeIndex, animate: true);
    }

    private void OnThemeTogglePointerEntered(object? sender, PointerEventArgs e)
    {
        UpdateThemeToggleHoverCenter(e);
        _ = ThemeHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnThemeTogglePointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateThemeToggleHoverCenter(e);
    }

    private void OnThemeTogglePointerExited(object? sender, PointerEventArgs e)
    {
        _ = ThemeHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
    }

    private void UpdateThemeToggleHoverCenter(PointerEventArgs e)
    {
        var pos = e.GetPosition(ThemeToggleTrack);
        if (pos is null || ThemeToggleTrack.Width <= 0 || ThemeToggleTrack.Height <= 0)
            return;

        var nx = Math.Clamp(pos.Value.X / ThemeToggleTrack.Width, 0.0, 1.0);
        var ny = Math.Clamp(pos.Value.Y / ThemeToggleTrack.Height, 0.0, 1.0);
        ThemeHoverGlowBrush.Center = new Point(nx, ny);
    }

    private void ApplyTheme(int index, bool animate)
    {
        var t = Themes[index];
        var isOcean = index == 1;

        if (animate)
        {
            _ = ThemeToggleThumbContainer.TranslateTo(isOcean ? 23 : 0, 0, 200, Easing.CubicOut);
            _ = ThemeActiveGlow.FadeTo(isOcean ? 1.0 : 0.0, 220, Easing.CubicOut);
        }
        else
        {
            ThemeToggleThumbContainer.TranslationX = isOcean ? 23 : 0;
            ThemeActiveGlow.Opacity = isOcean ? 1.0 : 0.0;
        }

        ThemeToggleThumb.Fill = new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb("#FFFFFFFF"), 0.0f),
                new GradientStop(isOcean ? Color.FromArgb("#E8F4FF") : Color.FromArgb("#D8E2F0"), 0.65f),
                new GradientStop(isOcean ? Color.FromArgb("#B8D8EE") : Color.FromArgb("#9EB0C8"), 1.0f)
            ],
            new Point(0.35, 0.3),
            0.7);

        ThemeToggleTrack.Stroke = new LinearGradientBrush(
            [
                new GradientStop(isOcean ? Color.FromArgb("#EEB8DCF2") : Color.FromArgb("#D8F0F0F0"), 0.0f),
                new GradientStop(isOcean ? Color.FromArgb("#5584B5CD") : Color.FromArgb("#30FFFFFF"), 0.5f),
                new GradientStop(isOcean ? Color.FromArgb("#BB84B5CD") : Color.FromArgb("#88F0F0F0"), 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        ThemeToggleTrack.BackgroundColor = isOcean
            ? Color.FromArgb("#266098C8")
            : Color.FromArgb("#1AEBEBEB");

        CanvasBackgroundBox.Background = new LinearGradientBrush(
            [
                new GradientStop(t.CanvasBase, 0.0f),
                new GradientStop(t.CanvasMid, 0.55f),
                new GradientStop(t.CanvasDeep, 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        OrbTopRight.Fill = new RadialGradientBrush(
            [
                new GradientStop(t.Orb1Start, 0.0f),
                new GradientStop(t.Orb1Mid, 0.55f),
                new GradientStop(Colors.Transparent, 1.0f)
            ],
            new Point(0.5, 0.5),
            0.5);

        OrbLeftMid.Fill = new RadialGradientBrush(
            [
                new GradientStop(t.Orb2Start, 0.0f),
                new GradientStop(t.Orb2Mid, 0.5f),
                new GradientStop(Colors.Transparent, 1.0f)
            ],
            new Point(0.5, 0.5),
            0.5);

        OrbBottomRight.Fill = new RadialGradientBrush(
            [
                new GradientStop(t.Orb3Start, 0.0f),
                new GradientStop(t.Orb3Mid, 0.55f),
                new GradientStop(Colors.Transparent, 1.0f)
            ],
            new Point(0.5, 0.5),
            0.5);

        var modalBg = isOcean ? Color.FromArgb("#CC1D385C") : Color.FromArgb("#D6121418");
        var modalStroke = new LinearGradientBrush(
            [
                new GradientStop(isOcean ? Color.FromArgb("#CC84B5CD") : Color.FromArgb("#99FFFFFF"), 0.0f),
                new GradientStop(isOcean ? Color.FromArgb("#4484B5CD") : Color.FromArgb("#26FFFFFF"), 0.5f),
                new GradientStop(isOcean ? Color.FromArgb("#8884B5CD") : Color.FromArgb("#66FFFFFF"), 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        StrategyDropdownCard.BackgroundColor = modalBg;
        StrategyDropdownCard.Stroke = modalStroke;
        FaqCard.BackgroundColor = modalBg;
        FaqCard.Stroke = modalStroke;
        SettingsCard.BackgroundColor = modalBg;
        SettingsCard.Stroke = modalStroke;
        DonateCard.BackgroundColor = modalBg;
        DonateCard.Stroke = modalStroke;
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

    private static string FormatVersionTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return "—";

        var trimmed = tag.Trim();
        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed : $"v{trimmed}";
    }

    private async Task CheckAndUpdateZapretAsync(bool forceDownload)
    {
        if (_isZapretBusy)
            return;

        _isZapretBusy = true;
        UpdateUiState();

        try
        {
            var latest = await _zapretService.GetLatestReleaseAsync();
            if (latest is null)
            {
                if (forceDownload)
                    AppendZapretLog("[zapret] Не удалось получить список релизов.\n");
                return;
            }

            var zipAsset = _zapretService.SelectZipAsset(latest);
            if (zipAsset is null)
                return;

            var needsUpdate = forceDownload
                || _zapretInstalled is null
                || !string.Equals(_zapretInstalled.TagName, latest.TagName, StringComparison.OrdinalIgnoreCase);

            if (!needsUpdate)
            {
                _zapretVersionText = FormatVersionTag(latest.TagName);
                UpdateHeaderBranding();
                LoadZapretStrategies();
                return;
            }

            var wasRunning = _zapretService.IsRunning;

            DownloadProgressPanel.IsVisible = true;
            DownloadProgressBar.Progress = 0;
            DownloadProgressLabel.Text = $"Загрузка zapret {latest.TagName}...";

            var progress = new Progress<DownloadProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    DownloadProgressBar.Progress = p.Percentage;
                    DownloadProgressLabel.Text = p.TotalBytes is > 0
                        ? $"zapret {latest.TagName}: {p.Percentage * 100:F0}%"
                        : $"zapret {latest.TagName}: {p.BytesReceived / (1024.0 * 1024.0):F1} MB";
                });
            });

            _zapretInstalled = await _zapretService.DownloadAndInstallAsync(latest, zipAsset, progress);
            _zapretVersionText = FormatVersionTag(_zapretInstalled.TagName);
            UpdateHeaderBranding();
            LoadZapretStrategies();
            AppendZapretLog($"[zapret] Обновлён до версии {_zapretInstalled.TagName}.\n");

            if (wasRunning && (_zapretYouTubeEnabled || _zapretDiscordEnabled))
            {
                await StartZapretAsync();
            }
        }
        catch (Exception ex)
        {
            AppendZapretLog($"[zapret] Ошибка обновления: {ex.Message}\n");
        }
        finally
        {
            DownloadProgressPanel.IsVisible = false;
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private void LoadZapretStrategies()
    {
        _zapretStrategies = _zapretService.GetAvailableStrategies();
        if (_zapretStrategies.Count == 0)
        {
            _selectedZapretStrategy = null;
            ZapretStrategyButton.Text = _isAutoZapretStrategy ? "Стратегия: Авто ▾" : "Стратегия: нет ▾";
            return;
        }

        var savedName = Preferences.Default.Get("ZapretStrategyName", AutoStrategyOption);
        if (string.Equals(savedName, AutoStrategyOption, StringComparison.OrdinalIgnoreCase))
        {
            _isAutoZapretStrategy = true;
            _selectedZapretStrategy = null;
            ZapretStrategyButton.Text = "Стратегия: Авто ▾";
            return;
        }

        _isAutoZapretStrategy = false;
        _selectedZapretStrategy =
            _zapretStrategies.FirstOrDefault(s => string.Equals(s.DisplayName, savedName, StringComparison.OrdinalIgnoreCase))
            ?? _zapretStrategies.FirstOrDefault(s => s.DisplayName.Contains("ALT", StringComparison.OrdinalIgnoreCase))
            ?? _zapretStrategies[0];

        ZapretStrategyButton.Text = $"Стратегия: {_selectedZapretStrategy.DisplayName} ▾";
    }

    private async void OnYouTubeToggleTapped(object? sender, TappedEventArgs e)
    {
        if (_isZapretBusy)
            return;

        await YouTubeToggleTrack.ScaleTo(0.95, 60, Easing.CubicOut);
        await YouTubeToggleTrack.ScaleTo(1.0, 90, Easing.CubicIn);
        _zapretYouTubeEnabled = !_zapretYouTubeEnabled;
        UpdateZapretTogglesVisual(animate: true);

        if (_zapretService.IsRunning)
        {
            if (!_zapretYouTubeEnabled && !_zapretDiscordEnabled)
                await StopZapretAsync();
            else
                UpdateZapretStatusVisual();
        }
    }

    private async void OnDiscordToggleTapped(object? sender, TappedEventArgs e)
    {
        if (_isZapretBusy)
            return;

        await DiscordToggleTrack.ScaleTo(0.95, 60, Easing.CubicOut);
        await DiscordToggleTrack.ScaleTo(1.0, 90, Easing.CubicIn);
        _zapretDiscordEnabled = !_zapretDiscordEnabled;
        UpdateZapretTogglesVisual(animate: true);

        if (_zapretService.IsRunning)
        {
            if (!_zapretYouTubeEnabled && !_zapretDiscordEnabled)
                await StopZapretAsync();
            else
                UpdateZapretStatusVisual();
        }
    }

    private void OnYouTubeTogglePointerEntered(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(YouTubeToggleTrack, YouTubeHoverGlowBrush, e);
        _ = YouTubeHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnYouTubeTogglePointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(YouTubeToggleTrack, YouTubeHoverGlowBrush, e);
    }

    private void OnYouTubeTogglePointerExited(object? sender, PointerEventArgs e)
    {
        _ = YouTubeHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
    }

    private void OnDiscordTogglePointerEntered(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(DiscordToggleTrack, DiscordHoverGlowBrush, e);
        _ = DiscordHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnDiscordTogglePointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(DiscordToggleTrack, DiscordHoverGlowBrush, e);
    }

    private void OnDiscordTogglePointerExited(object? sender, PointerEventArgs e)
    {
        _ = DiscordHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
    }

    private void OnStrategyClosePointerEntered(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(StrategyCloseButton, StrategyCloseHoverGlowBrush, e);
        _ = StrategyCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnStrategyClosePointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(StrategyCloseButton, StrategyCloseHoverGlowBrush, e);
    }

    private void OnStrategyClosePointerExited(object? sender, PointerEventArgs e)
    {
        _ = StrategyCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
    }

    private static void UpdateHoverBrushCenter(VisualElement target, RadialGradientBrush brush, PointerEventArgs e)
    {
        var pos = e.GetPosition(target);
        if (pos is null || target.Width <= 0 || target.Height <= 0)
            return;

        var nx = Math.Clamp(pos.Value.X / target.Width, 0.0, 1.0);
        var ny = Math.Clamp(pos.Value.Y / target.Height, 0.0, 1.0);
        brush.Center = new Point(nx, ny);
    }

    private async Task StopZapretAsync()
    {
        _isZapretBusy = true;
        UpdateUiState();
        try
        {
            await _zapretService.StopAsync();
            AppendZapretLog("[zapret] Остановлен.\n");
            UpdateZapretStatusVisual();
            if (_isZapretMode)
                SetPowerVisual(false, animate: true);
        }
        finally
        {
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private async Task StartZapretAsync()
    {
        _isZapretBusy = true;
        UpdateUiState();

        try
        {
            if (_zapretStrategies.Count == 0)
            {
                _isZapretBusy = false;
                await CheckAndUpdateZapretAsync(forceDownload: true);
                _isZapretBusy = true;
            }

            if (_zapretStrategies.Count == 0)
            {
                AppendZapretLog("[zapret] Стратегии не найдены. Нажмите «Обновить».\n");
                UpdateZapretStatusVisual();
                if (_isZapretMode)
                    SetPowerVisual(false, animate: true);
                return;
            }

            var servicesText = (_zapretYouTubeEnabled, _zapretDiscordEnabled) switch
            {
                (true, true) => "YouTube и Discord",
                (true, false) => "YouTube",
                _ => "Discord"
            };

            if (_isAutoZapretStrategy)
            {
                AppendZapretLog($"[zapret] Автоподбор самой быстрой стратегии для {servicesText}...\n");
                var (best, bestMs) = await _zapretService.FindAndStartFastestStrategyAsync(
                    _zapretStrategies,
                    _zapretYouTubeEnabled,
                    _zapretDiscordEnabled,
                    msg => MainThread.BeginInvokeOnMainThread(() => AppendZapretLog(msg)));

                if (best is not null && _zapretService.IsRunning)
                {
                    ZapretStrategyButton.Text = $"Стратегия: Авто ({best.DisplayName}) ▾";
                    var msPart = bestMs >= 0 ? $" ({bestMs} мс)" : string.Empty;
                    AppendZapretLog($"[zapret] Выбрана стратегия: {best.DisplayName}{msPart}\n");
                }
                else
                {
                    AppendZapretLog("[zapret] Не удалось запустить winws2.exe.\n");
                }
            }
            else if (_selectedZapretStrategy is not null)
            {
                AppendZapretLog($"[zapret] Запуск стратегии {_selectedZapretStrategy.DisplayName} для {servicesText}...\n");
                var started = await _zapretService.StartStrategyAsync(_selectedZapretStrategy);
                if (!started)
                {
                    AppendZapretLog("[zapret] Не удалось запустить winws2.exe.\n");
                }
            }

            if (_zapretService.IsRunning)
            {
                if (_zapretYouTubeEnabled)
                    AppendZapretLog("[zapret] YouTube: Активен\n");
                if (_zapretDiscordEnabled)
                    AppendZapretLog("[zapret] Discord: Активен\n");
            }

            UpdateZapretStatusVisual();
            if (_isZapretMode)
                SetPowerVisual(_zapretService.IsRunning, animate: true);
        }
        catch (Exception ex)
        {
            AppendZapretLog($"[zapret] Ошибка запуска: {ex.Message}\n");
            UpdateZapretStatusVisual();
            if (_isZapretMode)
                SetPowerVisual(false, animate: true);
        }
        finally
        {
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private void OnZapretStrategyPickerClicked(object? sender, EventArgs e)
    {
        if (_isZapretBusy)
            return;

        if (_zapretStrategies.Count == 0)
        {
            LoadZapretStrategies();
        }

        BuildStrategyDropdownItems();
        StrategyDropdownOverlay.IsVisible = true;
    }

    private void OnStrategyDropdownBackdropTapped(object? sender, TappedEventArgs e)
    {
        StrategyDropdownOverlay.IsVisible = false;
    }

    private void BuildStrategyDropdownItems()
    {
        StrategyDropdownList.Children.Clear();

        StrategyDropdownList.Children.Add(CreateStrategyOptionView(
            "Авто (самый быстрый)",
            isSelected: _isAutoZapretStrategy,
            onSelected: async () =>
            {
                StrategyDropdownOverlay.IsVisible = false;
                _isAutoZapretStrategy = true;
                _selectedZapretStrategy = null;
                Preferences.Default.Set("ZapretStrategyName", AutoStrategyOption);
                ZapretStrategyButton.Text = "Стратегия: Авто ▾";
                if (_zapretService.IsRunning)
                    await StartZapretAsync();
            }));

        foreach (var strategy in _zapretStrategies)
        {
            var captured = strategy;
            var isSelected = !_isAutoZapretStrategy
                && _selectedZapretStrategy is not null
                && string.Equals(_selectedZapretStrategy.DisplayName, captured.DisplayName, StringComparison.OrdinalIgnoreCase);

            StrategyDropdownList.Children.Add(CreateStrategyOptionView(
                captured.DisplayName,
                isSelected: isSelected,
                onSelected: async () =>
                {
                    StrategyDropdownOverlay.IsVisible = false;
                    _isAutoZapretStrategy = false;
                    _selectedZapretStrategy = captured;
                    Preferences.Default.Set("ZapretStrategyName", captured.DisplayName);
                    ZapretStrategyButton.Text = $"Стратегия: {captured.DisplayName} ▾";
                    if (_zapretService.IsRunning)
                        await StartZapretAsync();
                }));
        }
    }

    private static View CreateStrategyOptionView(string title, bool isSelected, Func<Task> onSelected)
    {
        var btn = new Controls.LiquidGlassButton
        {
            Text = isSelected ? $"✓  {title}" : title,
            CornerRadius = 16,
            WidthRequest = 248,
            HorizontalOptions = LayoutOptions.Center
        };

        btn.Clicked += async (_, _) => await onSelected();
        return btn;
    }

    private async void OnZapretUpdateListsClicked(object? sender, EventArgs e)
    {
        await CheckAndUpdateZapretAsync(forceDownload: true);
    }

    private async void OnZapretCheckClicked(object? sender, EventArgs e)
    {
        if (_isZapretBusy)
            return;

        _isZapretBusy = true;
        UpdateUiState();
        try
        {
            AppendZapretLog("[zapret] Проверка доступности YouTube и Discord...\n");
            var (ytOk, dcOk) = await _zapretService.CheckConnectivityAsync();
            AppendZapretLog($"[zapret] YouTube: {(ytOk ? "Доступен" : "Нет связи")}\n");
            AppendZapretLog($"[zapret] Discord: {(dcOk ? "Доступен" : "Нет связи")}\n");
        }
        catch (Exception ex)
        {
            AppendZapretLog($"[zapret] Ошибка проверки: {ex.Message}\n");
        }
        finally
        {
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private void UpdateZapretTogglesVisual(bool animate)
    {
        SetGreenToggle(YouTubeToggleTrack, YouTubeActiveGlow, YouTubeToggleThumb, _zapretYouTubeEnabled, animate);
        SetGreenToggle(DiscordToggleTrack, DiscordActiveGlow, DiscordToggleThumb, _zapretDiscordEnabled, animate);
    }

    private static void SetGreenToggle(
        Border track,
        Border activeGlow,
        Microsoft.Maui.Controls.Shapes.Ellipse thumb,
        bool on,
        bool animate)
    {
        if (animate)
        {
            _ = thumb.TranslateTo(on ? 20 : 0, 0, 190, Easing.CubicOut);
            _ = activeGlow.FadeTo(on ? 1.0 : 0.0, 210, Easing.CubicOut);
        }
        else
        {
            thumb.TranslationX = on ? 20 : 0;
            activeGlow.Opacity = on ? 1.0 : 0.0;
        }

        thumb.Fill = new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb("#FFFFFFFF"), 0.0f),
                new GradientStop(on ? Color.FromArgb("#ECFDF5") : Color.FromArgb("#D8E2F0"), 0.65f),
                new GradientStop(on ? Color.FromArgb("#BBF7D0") : Color.FromArgb("#9EB0C8"), 1.0f)
            ],
            new Point(0.35, 0.3),
            0.7);

        track.Stroke = new LinearGradientBrush(
            [
                new GradientStop(on ? Color.FromArgb("#EE86EFAC") : Color.FromArgb("#D8F0F0F0"), 0.0f),
                new GradientStop(on ? Color.FromArgb("#5522C55E") : Color.FromArgb("#30FFFFFF"), 0.5f),
                new GradientStop(on ? Color.FromArgb("#BB4ADE80") : Color.FromArgb("#88F0F0F0"), 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        track.BackgroundColor = on
            ? Color.FromArgb("#2822C55E")
            : Color.FromArgb("#1AEBEBEB");
    }

    private void UpdateZapretStatusVisual()
    {
        var activeColor = Color.FromArgb("#22C55E");
        var mintText = (Color)Application.Current!.Resources["AccentMint"];
        var dimDot = Color.FromArgb("#64748B");
        var dimText = (Color)Application.Current!.Resources["TextDim"];

        var ytActive = _zapretService.IsRunning && _zapretYouTubeEnabled;
        var dcActive = _zapretService.IsRunning && _zapretDiscordEnabled;

        YouTubeStatusDot.Fill = new SolidColorBrush(ytActive ? activeColor : dimDot);
        YouTubeStatusLabel.Text = ytActive ? "Активен" : "Отключён";
        YouTubeStatusLabel.TextColor = ytActive ? mintText : dimText;

        DiscordStatusDot.Fill = new SolidColorBrush(dcActive ? activeColor : dimDot);
        DiscordStatusLabel.Text = dcActive ? "Активен" : "Отключён";
        DiscordStatusLabel.TextColor = dcActive ? mintText : dimText;
    }

    private async void OnCopyLogClicked(object? sender, EventArgs e)
    {
        var activeBuffer = _isZapretMode ? _zapretLogBuffer : _consoleBuffer;
        await Clipboard.Default.SetTextAsync(activeBuffer.ToString());
    }

    private async void OnSupportClicked(object? sender, EventArgs e)
    {
        try
        {
            await Launcher.Default.OpenAsync(new Uri("https://t.me/Xapt28X"));
        }
        catch (Exception ex)
        {
            _errorLogMode = true;
            AppendLog($"[Ошибка] Не удалось открыть ссылку поддержки: {ex.Message}\n");
        }
    }

    private void OnFaqClicked(object? sender, EventArgs e)
    {
        FaqAntigravityLabel.Text =
            "1. Как включить обход?\n" +
            "Нажмите круглую кнопку питания в правом верхнем углу. Программа автоматически настроит файлы и запустит фоновую службу.\n\n" +
            "2. Antigravity не найден автоматически?\n" +
            "Нажмите «Файлы» и укажите папку с установленным Antigravity через проводник Windows.\n\n" +
            "3. Ошибки подключения?\n" +
            "Временно отключите VPN и «Безопасный DNS» (DoH), затем нажмите «Проверка» или «Диагностика».\n\n" +
            "4. Источник обновлений:\n" +
            "В разделе «Настройки» вставьте ссылку на релизы GitHub вида https://github.com/owner/repo/releases в поле Antigravity Bypass.";

        FaqZapretLabel.Text =
            "1. Как включить Zapret?\n" +
            "Перейдите на вкладку «Zapret», включите нужные тумблеры (YouTube и/или Discord) и нажмите кнопку питания.\n\n" +
            "2. Какую стратегию выбрать?\n" +
            "Рекомендуется режим «Авто (самый быстрый)» — программа сама проверит доступные конфиги и запустит самый быстрый. При желании стратегию можно выбрать вручную.\n\n" +
            "3. Обновление и свои конфиги:\n" +
            "«Обновить» скачивает свежий релиз Zapret. Через «Файлы» можно загрузить свою папку со стратегиями (*.bat) или списками (*.txt). «Проверить» тестирует доступность YouTube и Discord.\n\n" +
            "4. Источник обновлений:\n" +
            "В разделе «Настройки» вставьте ссылку на релизы GitHub вида https://github.com/owner/repo/releases в поле Zapret.\n\n" +
            "5. Закрытие программы:\n" +
            "При закрытии окна все связанные процессы (Antigravity Bypass и Zapret) завершаются автоматически.";

        FaqOverlay.IsVisible = true;
    }

    private void OnFaqBackdropTapped(object? sender, TappedEventArgs e)
    {
        FaqOverlay.IsVisible = false;
    }

    private void OnSettingsClicked(object? sender, EventArgs e)
    {
        AntigravityRepoEntry.Text = string.Empty;
        ZapretRepoEntry.Text = string.Empty;
        SettingsOverlay.IsVisible = true;
    }

    private void OnGlassEntryHandlerChanged(object? sender, EventArgs e)
    {
#if WINDOWS
        if (sender is Entry entry && entry.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox textBox)
        {
            textBox.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
            textBox.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            textBox.Resources["TextControlBorderThemeThickness"] = new Microsoft.UI.Xaml.Thickness(0);
            textBox.Resources["TextControlBorderThemeThicknessFocused"] = new Microsoft.UI.Xaml.Thickness(0);
            textBox.Resources["TextControlBackground"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            textBox.Resources["TextControlBackgroundPointerOver"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            textBox.Resources["TextControlBackgroundFocused"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            textBox.Resources["TextControlBorderBrush"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            textBox.Resources["TextControlBorderBrushPointerOver"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            textBox.Resources["TextControlBorderBrushFocused"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
#endif
    }

    private void OnSettingsBackdropTapped(object? sender, TappedEventArgs e)
    {
        SettingsOverlay.IsVisible = false;
    }

    private async void OnSettingsSaveClicked(object? sender, EventArgs e)
    {
        var agUrl = AntigravityRepoEntry.Text?.Trim() ?? string.Empty;
        var zapUrl = ZapretRepoEntry.Text?.Trim() ?? string.Empty;

        var agChanged = false;
        var zapChanged = false;

        if (!string.IsNullOrEmpty(agUrl))
        {
            if (!_releaseService.SetRepoUrl(agUrl))
            {
                await DisplayAlert("Ошибка", "Некорректная ссылка для Antigravity Bypass.\nПример: https://github.com/owner/repo/releases", "ОК");
                return;
            }
            agChanged = true;
        }

        if (!string.IsNullOrEmpty(zapUrl))
        {
            if (!_zapretService.SetRepoUrl(zapUrl))
            {
                await DisplayAlert("Ошибка", "Некорректная ссылка для Zapret.\nПример: https://github.com/owner/repo/releases", "ОК");
                return;
            }
            zapChanged = true;
        }

        SettingsOverlay.IsVisible = false;

        if (agChanged)
        {
            AppendLog($"Источник обновлений: {_releaseService.CurrentRepoUrl}\n");
            await CheckLatestReleaseAsync();
        }

        if (zapChanged)
        {
            AppendZapretLog($"[zapret] Источник обновлений: {_zapretService.CurrentRepoUrl}\n");
            await CheckAndUpdateZapretAsync(forceDownload: true);
        }
    }

    private void OnSettingsClosePointerEntered(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(SettingsCloseButton, SettingsCloseHoverGlowBrush, e);
        _ = SettingsCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnSettingsClosePointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(SettingsCloseButton, SettingsCloseHoverGlowBrush, e);
    }

    private void OnSettingsClosePointerExited(object? sender, PointerEventArgs e)
    {
        _ = SettingsCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
    }

    private void OnDonateClicked(object? sender, EventArgs e)
    {
        DonateOverlay.IsVisible = true;
    }

    private void OnDonateBackdropTapped(object? sender, TappedEventArgs e)
    {
        DonateOverlay.IsVisible = false;
    }

    private async void OnCopyWalletClicked(object? sender, EventArgs e)
    {
        if (sender is not Controls.LiquidGlassButton btn)
            return;

        var address = btn.CommandParameter?.ToString();
        if (string.IsNullOrWhiteSpace(address))
            return;

        await Clipboard.Default.SetTextAsync(address);
        btn.IconSource = "icon_check.png";
        await Task.Delay(1400);
        btn.IconSource = "icon_copy.png";
    }

    private void OnDonateClosePointerEntered(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(DonateCloseButton, DonateCloseHoverGlowBrush, e);
        _ = DonateCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnDonateClosePointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(DonateCloseButton, DonateCloseHoverGlowBrush, e);
    }

    private void OnDonateClosePointerExited(object? sender, PointerEventArgs e)
    {
        _ = DonateCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
    }

    private void OnFaqClosePointerEntered(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(FaqCloseButton, FaqCloseHoverGlowBrush, e);
        _ = FaqCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnFaqClosePointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateHoverBrushCenter(FaqCloseButton, FaqCloseHoverGlowBrush, e);
    }

    private void OnFaqClosePointerExited(object? sender, PointerEventArgs e)
    {
        _ = FaqCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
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
        _progressLineStart = -1;
        _progressKey = null;
        ClearRecentKeys();
        ConsoleOutputLabel.Text = string.Empty;
    }

    private void OnProcessOutputReceived(string chunk)
    {
        MainThread.BeginInvokeOnMainThread(() => ProcessTerminalChunk(chunk));
    }

    private void OnProcessExited(int? exitCode)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            FlushRemainingLineBuffer();
            ResetCliStatusCard();
            _menuReadyTcs?.TrySetResult(false);
            _subMenuReadyTcs?.TrySetResult(false);
            _pathInputPromptTcs?.TrySetResult(false);
            _closePromptAnswered = false;
            _savePathPromptAnswered = false;
            _proxyPromptAnswered = false;
            _autofixPromptAnswered = false;
            _inPathsSubMenu = false;
            if (!_isTransitioning && !_isZapretMode)
            {
                SetPowerVisual(false, animate: true);
            }
            if (exitCode is not null and not 0)
            {
                _errorLogMode = true;
                AppendLog($"[Ошибка] Процесс завершился с кодом {exitCode}.\n");
            }
            UpdateUiState();
        });
    }

    private void ProcessTerminalChunk(string chunk)
    {
        _lastOutputUtc = DateTime.UtcNow;

        _incomingLineBuffer.Append(chunk);
        var content = _incomingLineBuffer.ToString();
        var cleanContent = StripSpinner(content);

        // Handle interactive prompts immediately even if the CLI did not emit a trailing newline
        if (cleanContent.Contains("Закрыть Antigravity", StringComparison.OrdinalIgnoreCase) && !_closePromptAnswered)
        {
            _closePromptAnswered = true;
            _ = _processService.SendInputAsync("1");
        }

        if (cleanContent.Contains("Сохранить путь", StringComparison.OrdinalIgnoreCase) && !_savePathPromptAnswered)
        {
            _savePathPromptAnswered = true;
            _ = _processService.SendInputAsync("1");
        }

        if (cleanContent.Contains("Отключить/удалить неработающие прокси", StringComparison.OrdinalIgnoreCase) && !_proxyPromptAnswered)
        {
            _proxyPromptAnswered = true;
            AppendLog("[Прокси] Обнаружены мешающие локальные прокси — отключаю автоматически.\n");
            _ = _processService.SendInputAsync("1");
        }

        if (cleanContent.Contains("Применить указанные исправления", StringComparison.OrdinalIgnoreCase) && !_autofixPromptAnswered)
        {
            _autofixPromptAnswered = true;
            AppendLog("[Auto-Doctor] Применяю безопасные автоисправления...\n");
            _ = _processService.SendInputAsync("1");
        }

        var menuSubReady = cleanContent.Contains("Выберите действие [0-2]", StringComparison.OrdinalIgnoreCase);
        var menuMainReady = !menuSubReady && (cleanContent.Contains("Выберите действие [0-7]", StringComparison.OrdinalIgnoreCase)
                                             || cleanContent.Contains("Выберите действие:", StringComparison.OrdinalIgnoreCase));
        var pathPromptReady = cleanContent.Contains("Путь к папке или файлу Antigravity", StringComparison.OrdinalIgnoreCase);

        var lastNewline = content.LastIndexOf('\n');
        if (lastNewline >= 0)
        {
            var completePart = content[..lastNewline];
            _incomingLineBuffer.Clear();
            if (lastNewline + 1 < content.Length)
            {
                _incomingLineBuffer.Append(content[(lastNewline + 1)..]);
            }

            foreach (var rawLine in completePart.Split('\n'))
            {
                HandleTerminalLine(rawLine);
            }
        }

        if (menuSubReady)
        {
            _incomingLineBuffer.Clear();
            _subMenuReadyTcs?.TrySetResult(true);
            return;
        }

        if (menuMainReady)
        {
            _incomingLineBuffer.Clear();
            _closePromptAnswered = false;
            _savePathPromptAnswered = false;
            _proxyPromptAnswered = false;
            _autofixPromptAnswered = false;
            _menuReadyTcs?.TrySetResult(true);
            return;
        }

        if (pathPromptReady)
        {
            _incomingLineBuffer.Clear();
            _pathInputPromptTcs?.TrySetResult(true);
            return;
        }

        // Handle trailing "Нажмите Enter" prompt even when it has no trailing newline
        var tail = StripSpinner(_incomingLineBuffer.ToString());
        if (!string.IsNullOrEmpty(tail) && tail.Contains("Нажмите Enter", StringComparison.OrdinalIgnoreCase))
        {
            _incomingLineBuffer.Clear();
            if ((DateTime.UtcNow - _lastEnterSentUtc).TotalMilliseconds > 1200)
            {
                _lastEnterSentUtc = DateTime.UtcNow;
                _ = _processService.SendInputAsync(string.Empty);
            }
        }
    }

    private void FlushRemainingLineBuffer()
    {
        if (_incomingLineBuffer.Length == 0)
            return;

        var remaining = _incomingLineBuffer.ToString();
        _incomingLineBuffer.Clear();
        HandleTerminalLine(remaining);
    }

    private void HandleTerminalLine(string rawLine)
    {
        var trimmed = StripSpinner(rawLine).Trim();

        // Always catch status box borders/rows so they never leak into the Event Log
        if (trimmed.StartsWith("╭", StringComparison.Ordinal))
        {
            if (trimmed.Contains("Текущий статус", StringComparison.OrdinalIgnoreCase))
                _inStatusBox = true;
            return;
        }

        if (trimmed.StartsWith("╰", StringComparison.Ordinal)
            || trimmed.StartsWith("┌", StringComparison.Ordinal)
            || trimmed.StartsWith("└", StringComparison.Ordinal)
            || trimmed.StartsWith("├", StringComparison.Ordinal)
            || trimmed.StartsWith("─", StringComparison.Ordinal))
        {
            if (trimmed.StartsWith("╰", StringComparison.Ordinal))
                _inStatusBox = false;
            return;
        }

        if (trimmed.StartsWith("│", StringComparison.Ordinal) || trimmed.EndsWith("│", StringComparison.Ordinal))
        {
            var inner = trimmed.Trim('│', ' ');
            if (!string.IsNullOrEmpty(inner))
            {
                TryUpdateCliStatusField(inner);
            }
            return;
        }

        if (_inStatusBox)
        {
            TryUpdateCliStatusField(trimmed);
            return;
        }

        if (IsMenuOrBannerLine(trimmed))
            return;

        // "Antigravity is open" prompt: close it automatically, no extra window.
        if (trimmed.StartsWith("[1]", StringComparison.Ordinal) && trimmed.Contains("Закрыть Antigravity", StringComparison.OrdinalIgnoreCase))
        {
            if (!_closePromptAnswered)
            {
                _closePromptAnswered = true;
                _ = _processService.SendInputAsync("1");
            }
            return;
        }

        // Confirm saving added path automatically when user confirmed in our dialog.
        if (trimmed.StartsWith("[1]", StringComparison.Ordinal) && trimmed.Contains("Сохранить путь", StringComparison.OrdinalIgnoreCase))
        {
            if (!_savePathPromptAnswered)
            {
                _savePathPromptAnswered = true;
                _ = _processService.SendInputAsync("1");
            }
            return;
        }

        if (trimmed.StartsWith("[0]", StringComparison.Ordinal)
            && (trimmed.Contains("Отмена", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("Оставить как есть", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("Пропустить", StringComparison.OrdinalIgnoreCase)))
            return;

        if (trimmed.StartsWith("[1]", StringComparison.Ordinal)
            && (trimmed.Contains("Отключить/удалить неработающие прокси", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("Применить указанные исправления", StringComparison.OrdinalIgnoreCase)))
            return;

        if (trimmed.StartsWith("Введите", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("нажмите Enter", StringComparison.OrdinalIgnoreCase))
            return;

        if (trimmed.Contains("Нажмите Enter", StringComparison.OrdinalIgnoreCase))
        {
            if ((DateTime.UtcNow - _lastEnterSentUtc).TotalMilliseconds > 1200)
            {
                _lastEnterSentUtc = DateTime.UtcNow;
                _ = _processService.SendInputAsync(string.Empty);
            }
            return;
        }

        if (string.IsNullOrWhiteSpace(trimmed))
            return;

        // Suppress stray CLI menu echo errors
        if (trimmed.Equals("Неверный выбор.", StringComparison.OrdinalIgnoreCase))
            return;

        // Detect any error/problem and enable full diagnostic output for the current operation
        if (IsErrorOrProblemLine(trimmed))
        {
            _errorLogMode = true;
        }

        // Drop lines that were already printed recently (ConPTY redraws)
        var normalized = TimerSuffixRegex().Replace(trimmed, string.Empty);
        if (_recentKeySet.Contains(normalized))
            return;

        RememberKey(normalized);

        if (_errorLogMode || (_inPathsSubMenu && (trimmed.Contains("Сохранённые пути", StringComparison.OrdinalIgnoreCase) || char.IsDigit(trimmed[0]))))
        {
            AppendLog(trimmed + "\n");
            return;
        }

        // In normal (non-error) mode, show only clean, minimal milestone lines
        if (ShouldShowInMinimalLog(trimmed))
        {
            var cleanLine = CleanElapsedSuffixRegex().Replace(trimmed, string.Empty).Trim();
            AppendLog(cleanLine + "\n");
        }
    }

    private static bool IsErrorOrProblemLine(string line)
    {
        if (line.Contains("Проблем не найдено", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Критических проблем обхода не обнаружено", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Antigravity сейчас открыт", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Обнаружены неработающие локальные прокси", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return line.Contains('✗')
            || line.Contains("Ошибка", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Не удалось", StringComparison.OrdinalIgnoreCase)
            || line.Contains("неисправ", StringComparison.OrdinalIgnoreCase)
            || line.Contains("заблокирован", StringComparison.OrdinalIgnoreCase)
            || line.Contains("нет связи", StringComparison.OrdinalIgnoreCase)
            || line.Contains("недоступ", StringComparison.OrdinalIgnoreCase)
            || line.Contains("error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
            || line.Contains("panic", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("!", StringComparison.Ordinal);
    }

    private static bool ShouldShowInMinimalLog(string line)
    {
        return line.StartsWith("✓ Готово", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Готово —", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("✓ Проблем не найдено", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("✓ Критических проблем", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("✓ Серверы Antigravity", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("✓ Веб-сервисы", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Очищено неработающих настроек прокси", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Резервная копия настроек прокси", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Диагностика сохранена", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Путь сохранён", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Путь удалён", StringComparison.OrdinalIgnoreCase)
            || line.Contains(@":\", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\d+:\d{2}$")]
    private static partial Regex CleanElapsedSuffixRegex();

    [GeneratedRegex(@"^\d+/\d+\s")]
    private static partial Regex ProgressLineRegex();

    [GeneratedRegex(@"\s+\d+\s?(с|сек|s)$")]
    private static partial Regex TimerSuffixRegex();

    private static string StripSpinner(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c >= '\u2800' && c <= '\u28FF')
                continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private void RememberKey(string key)
    {
        if (!_recentKeySet.Add(key))
            return;

        _recentKeys.Enqueue(key);
        while (_recentKeys.Count > 80)
        {
            _recentKeySet.Remove(_recentKeys.Dequeue());
        }
    }

    private void ClearRecentKeys()
    {
        _recentKeys.Clear();
        _recentKeySet.Clear();
        _progressLineStart = -1;
        _progressKey = null;
    }

    private void ResetTerminalState()
    {
        _incomingLineBuffer.Clear();
        _inStatusBox = false;
        _closePromptAnswered = false;
        _savePathPromptAnswered = false;
        _proxyPromptAnswered = false;
        _autofixPromptAnswered = false;
        _inPathsSubMenu = false;
        _lastOutputUtc = DateTime.UtcNow;
        ClearRecentKeys();
    }

    private void AppendProgressLine(string text, string key)
    {
        if (_progressLineStart >= 0
            && _progressLineStart <= _consoleBuffer.Length
            && string.Equals(_progressKey, key, StringComparison.Ordinal))
        {
            _consoleBuffer.Length = _progressLineStart;
        }
        else
        {
            _progressLineStart = _consoleBuffer.Length;
            _progressKey = key;
        }

        _consoleBuffer.Append(text).Append('\n');
        RefreshConsole();
    }

    private static bool IsMenuOrBannerLine(string trimmed)
    {
        if (trimmed.StartsWith("ANTIGRAVITY BYPASS RUSSIA", StringComparison.OrdinalIgnoreCase))
            return true;
        if (trimmed.StartsWith("Открытая утилита обхода блокировок", StringComparison.OrdinalIgnoreCase))
            return true;
        if (trimmed.StartsWith("Выберите действие", StringComparison.OrdinalIgnoreCase))
            return true;

        if (trimmed.Length >= 3 && trimmed[0] == '[' && char.IsDigit(trimmed[1]) && trimmed[2] == ']')
        {
            var rest = trimmed[3..].Trim();
            if (rest.StartsWith("Включить обход", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Настроить только", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Пути к Antigravity", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Проверить подключение", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Отключить обход", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Сохранить диагностику", StringComparison.OrdinalIgnoreCase)
                || rest.Equals("Выход", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void TryUpdateCliStatusField(string line)
    {
        if (TryExtractStatusValue(line, "Обход", out var bypassVal))
        {
            ApplyStatusLabel(CliBypassStatusLabel, CliBypassStatusIcon, bypassVal);
        }
        else if (TryExtractStatusValue(line, "Фоновая служба", out var serviceVal))
        {
            ApplyStatusLabel(CliServiceStatusLabel, CliServiceStatusIcon, serviceVal);
        }
        else if (TryExtractStatusValue(line, "Antigravity IDE", out var ideVal))
        {
            ApplyStatusLabel(CliIdeStatusLabel, CliIdeStatusIcon, ideVal);
        }
        else if (TryExtractStatusValue(line, "Antigravity CLI", out var cliVal))
        {
            ApplyStatusLabel(CliCliStatusLabel, CliCliStatusIcon, cliVal);
        }
        else if (TryExtractStatusValue(line, "Antigravity", out var appVal))
        {
            ApplyStatusLabel(CliAppStatusLabel, CliAppStatusIcon, appVal);
        }
    }

    private static bool TryExtractStatusValue(string line, string key, out string value)
    {
        value = string.Empty;
        if (!line.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            return false;

        if (line.Length > key.Length && char.IsLetterOrDigit(line[key.Length]))
            return false;

        value = line[key.Length..].Trim();
        return !string.IsNullOrEmpty(value);
    }

    private void ApplyStatusLabel(Label label, Image icon, string value)
    {
        var cleaned = value.TrimStart('✓', '✔', '✗', '✕', '×', '–', '—', '-', ' ');
        var dotIdx = cleaned.IndexOf(" · ", StringComparison.Ordinal);
        if (dotIdx > 0)
            cleaned = cleaned[..dotIdx].Trim();

        label.Text = string.IsNullOrEmpty(cleaned) ? value : cleaned;
        if (value.Contains('✓') || value.Contains("Включ", StringComparison.OrdinalIgnoreCase) || value.Contains("Работает", StringComparison.OrdinalIgnoreCase) || value.Contains("Настроено", StringComparison.OrdinalIgnoreCase))
        {
            label.TextColor = (Color)Application.Current!.Resources["AccentMint"];
            icon.Source = "icon_check.png";
        }
        else if (value.Contains('✗') || value.Contains("Отключ", StringComparison.OrdinalIgnoreCase) || value.Contains("Не ", StringComparison.OrdinalIgnoreCase) || value.Contains("Ошиб", StringComparison.OrdinalIgnoreCase))
        {
            label.TextColor = (Color)Application.Current!.Resources["AccentAmber"];
            icon.Source = "icon_dash.png";
        }
        else
        {
            label.TextColor = (Color)Application.Current!.Resources["TextDim"];
            icon.Source = "icon_dash.png";
        }
    }

    private void ResetCliStatusCard()
    {
        var dim = (Color)Application.Current!.Resources["TextDim"];
        foreach (var (label, icon) in new[]
        {
            (CliBypassStatusLabel, CliBypassStatusIcon),
            (CliServiceStatusLabel, CliServiceStatusIcon),
            (CliAppStatusLabel, CliAppStatusIcon),
            (CliIdeStatusLabel, CliIdeStatusIcon),
            (CliCliStatusLabel, CliCliStatusIcon)
        })
        {
            label.Text = "Нет данных";
            label.TextColor = dim;
            icon.Source = "icon_dash.png";
        }
    }

    private void AppendLog(string text)
    {
        _progressLineStart = -1;
        _progressKey = null;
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
        {
            activeBuffer.Remove(0, activeBuffer.Length - 9000);
            if (!_isZapretMode)
            {
                _progressLineStart = -1;
                _progressKey = null;
            }
        }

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
