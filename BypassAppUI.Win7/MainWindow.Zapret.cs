using System.Windows;
using System.Windows.Media;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Models;

namespace BypassAppUI.Win7;

public partial class MainWindow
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
            if (YouTubeCheckBox.IsChecked != true && DiscordCheckBox.IsChecked != true)
            {
                AppendZapretLog("[zapret] Выберите YouTube и/или Discord перед включением.\n");
                return;
            }

            await StartZapretAsync();
        }

        UpdatePowerVisual();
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

            DownloadProgressPanel.Visibility = Visibility.Visible;
            DownloadProgressBar.Value = 0;
            DownloadProgressLabel.Text = $"Загрузка zapret {latest.TagName}...";

            var progress = new Progress<DownloadProgress>(p =>
            {
                Dispatcher.Invoke(() =>
                {
                    DownloadProgressBar.Value = p.Percentage;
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

            if (wasRunning && (YouTubeCheckBox.IsChecked == true || DiscordCheckBox.IsChecked == true))
                await StartZapretCoreAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainWindow), "Ошибка обновления Zapret", ex);
            AppendZapretLog($"[zapret] Ошибка обновления: {ErrorFormatter.Format(ex)}\n");
        }
        finally
        {
            DownloadProgressPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void LoadZapretStrategies()
    {
        _suppressStrategyEvent = true;
        try
        {
            _zapretStrategies = _zapretService.GetAvailableStrategies();
            ZapretStrategyCombo.Items.Clear();
            ZapretStrategyCombo.Items.Add("Авто (самый быстрый)");

            foreach (var strategy in _zapretStrategies)
                ZapretStrategyCombo.Items.Add(strategy.DisplayName);

            if (_zapretStrategies.Count == 0)
            {
                _selectedZapretStrategy = null;
                ZapretStrategyCombo.SelectedIndex = 0;
                return;
            }

            var savedName = _settings.Get("ZapretStrategyName", AutoStrategyOption);
            if (string.Equals(savedName, AutoStrategyOption, StringComparison.OrdinalIgnoreCase))
            {
                _isAutoZapretStrategy = true;
                _selectedZapretStrategy = null;
                ZapretStrategyCombo.SelectedIndex = 0;
                return;
            }

            _isAutoZapretStrategy = false;
            _selectedZapretStrategy =
                _zapretStrategies.FirstOrDefault(s => string.Equals(s.DisplayName, savedName, StringComparison.OrdinalIgnoreCase))
                ?? _zapretStrategies.FirstOrDefault(s => s.DisplayName.IndexOf("ALT", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? _zapretStrategies[0];

            var idx = _zapretStrategies.IndexOf(_selectedZapretStrategy);
            ZapretStrategyCombo.SelectedIndex = idx >= 0 ? idx + 1 : 0;
        }
        finally
        {
            _suppressStrategyEvent = false;
        }
    }

    private async void OnZapretStrategySelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_suppressStrategyEvent || ZapretStrategyCombo.SelectedIndex < 0)
            return;

        if (ZapretStrategyCombo.SelectedIndex == 0)
        {
            _isAutoZapretStrategy = true;
            _selectedZapretStrategy = null;
            _settings.Set("ZapretStrategyName", AutoStrategyOption);
        }
        else
        {
            var idx = ZapretStrategyCombo.SelectedIndex - 1;
            if (idx >= 0 && idx < _zapretStrategies.Count)
            {
                _isAutoZapretStrategy = false;
                _selectedZapretStrategy = _zapretStrategies[idx];
                _settings.Set("ZapretStrategyName", _selectedZapretStrategy.DisplayName);
            }
        }

        if (_zapretService.IsRunning)
            await RunSafeAsync(StartZapretAsync, "ZapretStrategyRestart");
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
            UpdatePowerVisual();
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
                await CheckAndUpdateZapretCoreAsync(forceDownload: true);

            if (_zapretStrategies.Count == 0)
            {
                AppendZapretLog("[zapret] Стратегии не найдены. Нажмите «Обновить».\n");
                UpdateZapretStatusVisual();
                UpdatePowerVisual();
                return;
            }

            var yt = YouTubeCheckBox.IsChecked == true;
            var dc = DiscordCheckBox.IsChecked == true;

            if (_isAutoZapretStrategy)
            {
                AppendZapretLog("[zapret] Автоподбор самой быстрой стратегии...\n");
                var autoResult = await _zapretService.FindAndStartFastestStrategyAsync(
                    _zapretStrategies,
                    yt,
                    dc,
                    msg => Dispatcher.Invoke(() => AppendZapretLog(msg)));

                if (autoResult.BestStrategy is not null && _zapretService.IsRunning)
                {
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
                AppendZapretLog($"[zapret] Запуск стратегии {_selectedZapretStrategy.DisplayName}...\n");
                if (!await _zapretService.StartStrategyAsync(_selectedZapretStrategy))
                    AppendZapretLog("[zapret] Не удалось запустить winws2.exe.\n");
            }

            if (_zapretService.IsRunning)
            {
                if (yt) AppendZapretLog("[zapret] YouTube: Активен\n");
                if (dc) AppendZapretLog("[zapret] Discord: Активен\n");
            }

            UpdateZapretStatusVisual();
            UpdatePowerVisual();
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainWindow), "Ошибка запуска Zapret", ex);
            AppendZapretLog($"[zapret] Ошибка запуска: {ErrorFormatter.Format(ex)}\n");
            UpdateZapretStatusVisual();
            UpdatePowerVisual();
        }
    }

    private async void OnZapretServiceToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_zapretService.IsRunning)
            return;

        if (YouTubeCheckBox.IsChecked != true && DiscordCheckBox.IsChecked != true)
            await RunSafeAsync(StopZapretAsync, "ZapretToggleStop");
        else
            UpdateZapretStatusVisual();
    }

    private async void OnZapretUpdateClicked(object sender, RoutedEventArgs e) =>
        await RunSafeAsync(() => CheckAndUpdateZapretAsync(forceDownload: true), "ZapretUpdate", msg => AppendZapretLog($"[zapret] Ошибка: {msg}\n"));

    private async void OnZapretCheckClicked(object sender, RoutedEventArgs e)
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
            AppendZapretLog($"[zapret] Ошибка проверки: {ErrorFormatter.Format(ex)}\n");
        }
        finally
        {
            _isZapretBusy = false;
            UpdateUiState();
        }
    }

    private async void OnSelectZapretFolderClicked(object sender, RoutedEventArgs e)
    {
        if (_isZapretBusy)
            return;

        var selectedPath = PickFolder("Выберите папку с конфигами Zapret", _zapretService.CurrentDirectory);
        if (string.IsNullOrWhiteSpace(selectedPath))
            return;

        var wasRunning = _zapretService.IsRunning;
        var loadResult = _zapretService.LoadCustomConfigFolder(selectedPath!);
        if (!loadResult.Success)
        {
            AppendZapretLog($"[zapret] Ошибка: {loadResult.Message}\n");
            MessageBox.Show(loadResult.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        LoadZapretStrategies();
        AppendZapretLog($"[zapret] {loadResult.Message.Replace("\n", " ")}\n");

        if (wasRunning && (YouTubeCheckBox.IsChecked == true || DiscordCheckBox.IsChecked == true))
            await RunSafeAsync(StartZapretAsync, "ZapretReloadCustom");

        MessageBox.Show(loadResult.Message, "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void UpdateZapretStatusVisual()
    {
        var mint = (Brush)FindResource("AccentMintBrush");
        var dim = (Brush)FindResource("TextSecondaryBrush");

        var ytActive = _zapretService.IsRunning && YouTubeCheckBox.IsChecked == true;
        var dcActive = _zapretService.IsRunning && DiscordCheckBox.IsChecked == true;

        YouTubeStatusLabel.Text = ytActive ? "Активен" : "Отключён";
        YouTubeStatusLabel.Foreground = ytActive ? mint : dim;

        DiscordStatusLabel.Text = dcActive ? "Активен" : "Отключён";
        DiscordStatusLabel.Foreground = dcActive ? mint : dim;
    }
}
