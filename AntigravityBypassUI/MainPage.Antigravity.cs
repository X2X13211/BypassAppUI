using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;
using AntigravityBypassUI.Services;
#if WINDOWS
using AntigravityBypassUI.Platforms.Windows;
using WinRT.Interop;
#endif

namespace AntigravityBypassUI;

public partial class MainPage
{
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

            AppendLog(_selectedAsset is not null
                ? $"Найден релиз {_latestRelease.TagName}: {_selectedAsset.Name}\n"
                : $"В релизе {_latestRelease.TagName} не найден бинарный файл для текущей ОС.\n");

            var needsDownload = (_installedBinary is null
                || !string.Equals(_installedBinary.TagName, _latestRelease.TagName, StringComparison.OrdinalIgnoreCase))
                && _selectedAsset is not null;

            if (needsDownload)
                await DownloadCurrentAssetAsync();
            else if (_installedBinary is not null)
                AppendLog($"Установлена актуальная версия {_installedBinary.TagName}.\n");
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), "Ошибка проверки релизов Antigravity Bypass", ex);
            _antigravityVersionText = "Ошибка сети";
            UpdateHeaderBranding();
            AppendLog($"[Ошибка] {ErrorFormatter.Format(ex)}\n");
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
                    DownloadProgressLabel.Text = p.TotalBytes is > 0
                        ? $"{p.Percentage * 100:F0}% ({downloadedMb:F1} / {p.TotalBytes.Value / (1024.0 * 1024.0):F1} MB)"
                        : $"{downloadedMb:F1} MB";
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
            _logger.Error(nameof(MainPage), "Ошибка загрузки Antigravity Bypass", ex);
            AppendLog($"[Ошибка загрузки] {ErrorFormatter.Format(ex)}\n");
            return false;
        }
        finally
        {
            DownloadProgressPanel.IsVisible = false;
            SetBusy(false);
            UpdateUiState();
        }
    }

    private async Task StartBinaryAsync()
    {
        if (_installedBinary is null || _processService.IsRunning)
            return;

        try
        {
            _terminalProcessor.Reset();
            await _processService.StartAsync(_installedBinary.ExecutablePath);
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), "Ошибка запуска CLI", ex);
            _terminalProcessor.ErrorLogMode = true;
            AppendLog($"[Ошибка запуска] {ErrorFormatter.Format(ex)}\n");
        }
    }

    private async Task TurnOnAsync()
    {
        SetPowerVisual(true, animate: true);

        if (_latestRelease is null || _selectedAsset is null)
            await CheckLatestReleaseAsync();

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
            _terminalProcessor.ErrorLogMode = true;
            AppendLog("[Предупреждение] Меню программы не появилось вовремя.\n");
        }

        if (!string.IsNullOrWhiteSpace(_pendingPathToSync))
        {
            var pathToSync = _pendingPathToSync;
            _pendingPathToSync = null;
            await SyncPathToCliAsync(pathToSync);
        }

        _terminalProcessor.ErrorLogMode = false;
        AppendLog("Включение обхода...\n");
        await SendCommandAsync("1");
        await WaitForMenuAsync(TimeSpan.FromSeconds(45));
    }

    private async Task TurnOffAsync()
    {
        if (_processService.IsRunning)
        {
            _terminalProcessor.ErrorLogMode = false;
            AppendLog("Отключение обхода...\n");
            await SendCommandAsync("6");
            await WaitForMenuAsync(TimeSpan.FromSeconds(25));
            await _processService.StopAsync();
        }

        ResetCliStatusCard();
        _terminalProcessor.Reset();
        AppendLog("Обход отключён.\n");
    }

    private void PrepareMenuWait() =>
        _menuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    private void PrepareSubMenuWait() =>
        _subMenuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    private void PreparePathInputWait() =>
        _pathInputPromptTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task<bool> WaitForTcsAsync(TaskCompletionSource<bool>? tcs, TimeSpan timeout)
    {
        if (tcs is null)
            return false;

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        return completed == tcs.Task && tcs.Task.Result;
    }

    private async Task<bool> WaitForMenuAsync(TimeSpan timeout)
    {
        var tcs = _menuReadyTcs;
        if (tcs is null)
            return false;

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        if (completed != tcs.Task || !tcs.Task.Result)
            return false;

        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline && (DateTime.UtcNow - _terminalProcessor.LastOutputUtc).TotalMilliseconds < 1200)
        {
            await Task.Delay(150);
        }

        return true;
    }

    private async Task SendCommandAsync(string command, string? echoLabel = null)
    {
        if (!_processService.IsRunning)
            return;

        _terminalProcessor.ErrorLogMode = false;
        _terminalProcessor.ClearRecentKeys();
        PrepareMenuWait();
        if (!string.IsNullOrWhiteSpace(echoLabel))
            AppendLog($"{echoLabel}\n");
        await _processService.SendInputAsync(command);
    }

    private async void OnAntigravityUpdateClicked(object? sender, EventArgs e)
    {
        if (_isBusy || _isTransitioning)
            return;

        await _errorHandler.RunSafeAsync(
            async () =>
            {
                AppendLog("Проверка обновлений Antigravity Bypass...\n");
                await CheckLatestReleaseAsync();
            },
            "AntigravityUpdateClick",
            msg => AppendLog($"[Ошибка] {msg}\n"));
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
                _terminalProcessor.ErrorLogMode = true;
                AppendLog("[Предупреждение] Операция не завершилась вовремя.\n");
            }
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), $"Ошибка выполнения команды CLI {cmd}", ex);
            _terminalProcessor.ErrorLogMode = true;
            AppendLog($"[Ошибка] {ErrorFormatter.Format(ex)}\n");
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

        await _errorHandler.RunSafeAsync(
            SelectFilesFolderCoreAsync,
            "SelectAntigravityFolder",
            msg => AppendLog($"[Ошибка] {msg}\n"));
    }

    private async Task SelectFilesFolderCoreAsync()
    {
        string? selectedPath = null;
#if WINDOWS
        var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        var hwnd = nativeWindow is not null ? WindowNative.GetWindowHandle(nativeWindow) : IntPtr.Zero;
        selectedPath = await FolderPickerHelper.PickFolderAsync(hwnd, "Выберите папку Antigravity", _antigravityFolderPath);
#endif

        if (string.IsNullOrWhiteSpace(selectedPath) || !Directory.Exists(selectedPath))
            return;

        if (!AntigravityLocator.IsValidFolder(selectedPath))
        {
            AppendLog($"[Ошибка] Выбранная папка не похожа на каталог Antigravity: {selectedPath}\n");
            await DisplayAlert(
                "Ошибка",
                "В выбранной папке не найдены файлы Antigravity.\nВыберите папку, в которой установлен Antigravity.",
                "ОК");
            return;
        }

        _antigravityFolderPath = selectedPath;
        AntigravityLocator.SaveFolder(_settings, selectedPath);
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

    private async Task SyncPathToCliAsync(string folderPath)
    {
        _terminalProcessor.ErrorLogMode = false;
        _terminalProcessor.ClearRecentKeys();
        PrepareSubMenuWait();
        await _processService.SendInputAsync("4");

        if (!await WaitForTcsAsync(_subMenuReadyTcs, TimeSpan.FromSeconds(8)))
            return;

        _terminalProcessor.ResetPathSavePrompt();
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
        _terminalProcessor.InPathsSubMenu = true;
        UpdateUiState();

        try
        {
            _terminalProcessor.ClearRecentKeys();
            PrepareSubMenuWait();
            await _processService.SendInputAsync("4");

            if (!await WaitForTcsAsync(_subMenuReadyTcs, TimeSpan.FromSeconds(8)))
            {
                AppendLog("[Предупреждение] Подменю путей не открылось вовремя.\n");
                return;
            }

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
                    _terminalProcessor.ResetPathSavePrompt();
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

            PrepareMenuWait();
            await _processService.SendInputAsync("0");
            await WaitForTcsAsync(_menuReadyTcs, TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(MainPage), "Ошибка управления путями Antigravity", ex);
            AppendLog($"[Ошибка] {ErrorFormatter.Format(ex)}\n");
        }
        finally
        {
            _terminalProcessor.InPathsSubMenu = false;
            _isTransitioning = false;
            UpdateUiState();
        }
    }

    private void OnProcessOutputReceived(string chunk)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                ApplyTerminalResult(_terminalProcessor.ProcessChunk(chunk));
            }
            catch (Exception ex)
            {
                _logger.Warn(nameof(MainPage), $"Ошибка обработки вывода терминала: {ex.Message}");
            }
        });
    }

    private void OnProcessExited(int? exitCode)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                ApplyTerminalResult(_terminalProcessor.FlushRemaining());
                ResetCliStatusCard();
                _menuReadyTcs?.TrySetResult(false);
                _subMenuReadyTcs?.TrySetResult(false);
                _pathInputPromptTcs?.TrySetResult(false);
                _terminalProcessor.Reset();

                if (!_isTransitioning && !_isZapretMode)
                    SetPowerVisual(false, animate: true);

                if (exitCode is not null and not 0)
                {
                    _terminalProcessor.ErrorLogMode = true;
                    AppendLog($"[Ошибка] Процесс завершился с кодом {exitCode}.\n");
                }

                UpdateUiState();
            }
            catch (Exception ex)
            {
                _logger.Warn(nameof(MainPage), $"Ошибка завершения процесса: {ex.Message}");
            }
        });
    }

    private void ApplyTerminalResult(TerminalProcessingResult result)
    {
        foreach (var reply in result.AutoReplies)
        {
            switch (reply)
            {
                case CliAutoReplyKind.CloseAntigravity:
                case CliAutoReplyKind.SavePath:
                    _ = _processService.SendInputAsync("1");
                    break;
                case CliAutoReplyKind.DisableConflictingProxies:
                    AppendLog("[Прокси] Обнаружены мешающие локальные прокси — отключаю автоматически.\n");
                    _ = _processService.SendInputAsync("1");
                    break;
                case CliAutoReplyKind.ApplyDoctorAutofix:
                    AppendLog("[Auto-Doctor] Применяю безопасные автоисправления...\n");
                    _ = _processService.SendInputAsync("1");
                    break;
                case CliAutoReplyKind.PressEnter:
                    _ = _processService.SendInputAsync(string.Empty);
                    break;
            }
        }

        foreach (var status in result.StatusUpdates)
        {
            ApplyCliStatusUpdate(status);
        }

        if (result.LogLines.Count > 0)
        {
            AppendLog(string.Join("\n", result.LogLines) + "\n");
        }

        if (result.SubMenuReady)
            _subMenuReadyTcs?.TrySetResult(true);
        if (result.MainMenuReady)
            _menuReadyTcs?.TrySetResult(true);
        if (result.PathInputPromptReady)
            _pathInputPromptTcs?.TrySetResult(true);
    }

    private void ApplyCliStatusUpdate(CliStatusUpdate update)
    {
        var (label, icon) = update.Field switch
        {
            CliStatusField.Bypass => (CliBypassStatusLabel, CliBypassStatusIcon),
            CliStatusField.BackgroundService => (CliServiceStatusLabel, CliServiceStatusIcon),
            CliStatusField.AntigravityApp => (CliAppStatusLabel, CliAppStatusIcon),
            CliStatusField.AntigravityIde => (CliIdeStatusLabel, CliIdeStatusIcon),
            _ => (CliCliStatusLabel, CliCliStatusIcon)
        };

        label.Text = update.DisplayText;
        switch (update.Tone)
        {
            case CliStatusTone.Positive:
                label.TextColor = ThemeManager.GetResourceColor("AccentMint", Color.FromArgb("#A4E4CE"));
                icon.Source = "icon_check.png";
                break;
            case CliStatusTone.Warning:
                label.TextColor = ThemeManager.GetResourceColor("AccentAmber", Color.FromArgb("#FBBF24"));
                icon.Source = "icon_dash.png";
                break;
            default:
                label.TextColor = ThemeManager.GetResourceColor("TextDim", Color.FromArgb("#A5B3CC"));
                icon.Source = "icon_dash.png";
                break;
        }
    }

    private void ResetCliStatusCard()
    {
        var dim = ThemeManager.GetResourceColor("TextDim", Color.FromArgb("#A5B3CC"));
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
}
