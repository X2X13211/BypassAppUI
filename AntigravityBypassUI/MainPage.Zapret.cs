using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Models;
using AntigravityBypassUI.Services;
#if WINDOWS
using AntigravityBypassUI.Platforms.Windows;
using WinRT.Interop;
#endif

namespace AntigravityBypassUI;

public partial class MainPage
{
    private async Task HandleZapretPowerClickAsync()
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
    }

    private async Task CheckAndUpdateZapretAsync(bool forceDownload)
    {
        if (_isZapretBusy)
            return;

        _isZapretBusy = true;
        UpdateUiState();
        try
        {
            await CheckAndUpdateZapretCoreAsync(forceDownload);
        }
        finally
        {
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private async Task CheckAndUpdateZapretCoreAsync(bool forceDownload)
    {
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

            // Re-validate installed files on disk so a broken current\ folder auto-heals.
            _zapretInstalled = _zapretService.GetInstalledInfo();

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
                await StartZapretCoreAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), "Ошибка обновления Zapret", ex);
            AppendZapretLog($"[zapret] Ошибка обновления: {ErrorFormatter.Format(ex)}\n");
        }
        finally
        {
            DownloadProgressPanel.IsVisible = false;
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

        var savedName = _settings.Get("ZapretStrategyName", AutoStrategyOption);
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
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), "Ошибка остановки Zapret", ex);
            AppendZapretLog($"[zapret] Ошибка остановки: {ErrorFormatter.Format(ex)}\n");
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
            await StartZapretCoreAsync();
        }
        finally
        {
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private async Task StartZapretCoreAsync()
    {
        try
        {
            if (_zapretStrategies.Count == 0)
            {
                await CheckAndUpdateZapretCoreAsync(forceDownload: true);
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
                var autoResult = await _zapretService.FindAndStartFastestStrategyAsync(
                    _zapretStrategies,
                    _zapretYouTubeEnabled,
                    _zapretDiscordEnabled,
                    msg => MainThread.BeginInvokeOnMainThread(() => AppendZapretLog(msg)));

                if (autoResult.BestStrategy is not null && _zapretService.IsRunning)
                {
                    ZapretStrategyButton.Text = $"Стратегия: Авто ({autoResult.BestStrategy.DisplayName}) ▾";
                    var msPart = autoResult.BestMs >= 0 ? $" ({autoResult.BestMs} мс)" : string.Empty;
                    AppendZapretLog($"[zapret] Выбрана стратегия: {autoResult.BestStrategy.DisplayName}{msPart}\n");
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
                    AppendZapretLog("[zapret] Не удалось запустить winws2.exe.\n");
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
            _logger.Error(nameof(MainPage), "Ошибка запуска Zapret", ex);
            AppendZapretLog($"[zapret] Ошибка запуска: {ErrorFormatter.Format(ex)}\n");
            UpdateZapretStatusVisual();
            if (_isZapretMode)
                SetPowerVisual(false, animate: true);
        }
    }

    private async void OnSelectZapretFolderClicked(object? sender, EventArgs e)
    {
        if (_isZapretBusy)
            return;

        await _errorHandler.RunSafeAsync(
            SelectZapretFolderCoreAsync,
            "SelectZapretFolder",
            msg => AppendZapretLog($"[zapret] Ошибка: {msg}\n"));
    }

    private async Task SelectZapretFolderCoreAsync()
    {
        string? selectedPath = null;
#if WINDOWS
        var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        var hwnd = nativeWindow is not null ? WindowNative.GetWindowHandle(nativeWindow) : IntPtr.Zero;
        selectedPath = await FolderPickerHelper.PickFolderAsync(hwnd, "Выберите папку с конфигами Zapret", _zapretService.CurrentDirectory);
#endif

        if (string.IsNullOrWhiteSpace(selectedPath) || !Directory.Exists(selectedPath))
            return;

        var wasRunning = _zapretService.IsRunning;
        var loadResult = _zapretService.LoadCustomConfigFolder(selectedPath);

        if (!loadResult.Success)
        {
            AppendZapretLog($"[zapret] Ошибка: {loadResult.Message}\n");
            await DisplayAlert("Ошибка", loadResult.Message, "ОК");
            return;
        }

        LoadZapretStrategies();
        AppendZapretLog($"[zapret] {loadResult.Message.Replace("\n", " ")}\n");

        if (wasRunning && (_zapretYouTubeEnabled || _zapretDiscordEnabled))
            await StartZapretAsync();

        await DisplayAlert("Готово", loadResult.Message, "ОК");
    }

    private void OnZapretStrategyPickerClicked(object? sender, EventArgs e)
    {
        if (_isZapretBusy)
            return;

        if (_zapretStrategies.Count == 0)
            LoadZapretStrategies();

        BuildStrategyDropdownItems();
        StrategyDropdownOverlay.IsVisible = true;
    }

    private void OnStrategyDropdownBackdropTapped(object? sender, TappedEventArgs e) =>
        StrategyDropdownOverlay.IsVisible = false;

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
                _settings.Set("ZapretStrategyName", AutoStrategyOption);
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
                    _settings.Set("ZapretStrategyName", captured.DisplayName);
                    ZapretStrategyButton.Text = $"Стратегия: {captured.DisplayName} ▾";
                    if (_zapretService.IsRunning)
                        await StartZapretAsync();
                }));
        }
    }

    private View CreateStrategyOptionView(string title, bool isSelected, Func<Task> onSelected)
    {
        var btn = new Controls.LiquidGlassButton
        {
            Text = isSelected ? $"✓  {title}" : title,
            CornerRadius = 16,
            WidthRequest = 248,
            HorizontalOptions = LayoutOptions.Center
        };

        btn.Clicked += async (_, _) => await _errorHandler.RunSafeAsync(
            onSelected,
            "StrategySelect",
            msg => AppendZapretLog($"[zapret] Ошибка выбора стратегии: {msg}\n"));

        return btn;
    }

    private async void OnZapretUpdateListsClicked(object? sender, EventArgs e)
    {
        await _errorHandler.RunSafeAsync(
            () => CheckAndUpdateZapretAsync(forceDownload: true),
            "ZapretUpdateLists",
            msg => AppendZapretLog($"[zapret] Ошибка обновления: {msg}\n"));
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
            var status = await _zapretService.CheckConnectivityAsync();
            AppendZapretLog($"[zapret] YouTube: {(status.YouTubeOk ? "Доступен" : "Нет связи")}\n");
            AppendZapretLog($"[zapret] Discord: {(status.DiscordOk ? "Доступен" : "Нет связи")}\n");
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), "Ошибка проверки YouTube/Discord", ex);
            AppendZapretLog($"[zapret] Ошибка проверки: {ErrorFormatter.Format(ex)}\n");
        }
        finally
        {
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private async void OnYouTubeToggleTapped(object? sender, TappedEventArgs e)
    {
        if (_isZapretBusy)
            return;

        await _errorHandler.RunSafeAsync(
            async () =>
            {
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
            },
            "YouTubeToggle",
            msg => AppendZapretLog($"[zapret] Ошибка: {msg}\n"));
    }

    private async void OnDiscordToggleTapped(object? sender, TappedEventArgs e)
    {
        if (_isZapretBusy)
            return;

        await _errorHandler.RunSafeAsync(
            async () =>
            {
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
            },
            "DiscordToggle",
            msg => AppendZapretLog($"[zapret] Ошибка: {msg}\n"));
    }

    private void UpdateZapretTogglesVisual(bool animate)
    {
        ThemeManager.SetGreenToggle(YouTubeToggleTrack, YouTubeActiveGlow, YouTubeToggleThumb, _zapretYouTubeEnabled, animate);
        ThemeManager.SetGreenToggle(DiscordToggleTrack, DiscordActiveGlow, DiscordToggleThumb, _zapretDiscordEnabled, animate);
    }

    private void UpdateZapretStatusVisual()
    {
        var activeColor = Color.FromArgb("#22C55E");
        var mintText = ThemeManager.GetResourceColor("AccentMint", Color.FromArgb("#A4E4CE"));
        var dimDot = Color.FromArgb("#64748B");
        var dimText = ThemeManager.GetResourceColor("TextDim", Color.FromArgb("#A5B3CC"));

        var ytActive = _zapretService.IsRunning && _zapretYouTubeEnabled;
        var dcActive = _zapretService.IsRunning && _zapretDiscordEnabled;

        YouTubeStatusDot.Fill = new SolidColorBrush(ytActive ? activeColor : dimDot);
        YouTubeStatusLabel.Text = ytActive ? "Активен" : "Отключён";
        YouTubeStatusLabel.TextColor = ytActive ? mintText : dimText;

        DiscordStatusDot.Fill = new SolidColorBrush(dcActive ? activeColor : dimDot);
        DiscordStatusLabel.Text = dcActive ? "Активен" : "Отключён";
        DiscordStatusLabel.TextColor = dcActive ? mintText : dimText;
    }
}
