using System.IO;
using System.Windows;
using System.Windows.Media;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Models;

namespace BypassAppUI.Win7;

public partial class MainWindow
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

            if (_selectedAsset is not null)
                AppendLog($"Найден релиз {_latestRelease.TagName}: {_selectedAsset.Name}\n");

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

        DownloadProgressPanel.Visibility = Visibility.Visible;
        DownloadProgressBar.Value = 0;
        DownloadProgressLabel.Text = "Подключение...";
        SetBusy(true);

        try
        {
            AppendLog($"[Загрузка] Скачивание {_selectedAsset.Name}...\n");
            var progress = new Progress<DownloadProgress>(p =>
            {
                Dispatcher.Invoke(() =>
                {
                    DownloadProgressBar.Value = p.Percentage;
                    var mb = p.BytesReceived / (1024.0 * 1024.0);
                    DownloadProgressLabel.Text = p.TotalBytes is > 0
                        ? $"{p.Percentage * 100:F0}% ({mb:F1} MB)"
                        : $"{mb:F1} MB";
                });
            });

            _installedBinary = await _releaseService.DownloadAndPrepareAssetAsync(_latestRelease, _selectedAsset, progress);
            AppendLog($"[Готово] Сохранено в: {_installedBinary.ExecutablePath}\n");
            return true;
        }
        catch (Exception ex)
        {
            AppendLog($"[Ошибка загрузки] {ErrorFormatter.Format(ex)}\n");
            return false;
        }
        finally
        {
            DownloadProgressPanel.Visibility = Visibility.Collapsed;
            SetBusy(false);
            UpdateUiState();
        }
    }

    private async Task TurnOnAsync()
    {
        if (_latestRelease is null || _selectedAsset is null)
            await CheckLatestReleaseAsync();

        if (_installedBinary is null && _selectedAsset is not null)
            await DownloadCurrentAssetAsync();

        if (_installedBinary is null)
        {
            AppendLog("[Ошибка] Программа не загружена.\n");
            return;
        }

        _menuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _terminalProcessor.Reset();
        await _processService.StartAsync(_installedBinary.ExecutablePath);
        if (!_processService.IsRunning)
            return;

        UpdatePowerVisual();
        UpdateUiState();

        await WaitForMenuAsync(TimeSpan.FromSeconds(20));

        if (!string.IsNullOrWhiteSpace(_pendingPathToSync))
        {
            var path = _pendingPathToSync!;
            _pendingPathToSync = null;
            await SyncPathToCliAsync(path);
        }

        AppendLog("Включение обхода...\n");
        _terminalProcessor.ErrorLogMode = false;
        _terminalProcessor.ClearRecentKeys();
        _menuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _processService.SendInputAsync("1");
        await WaitForMenuAsync(TimeSpan.FromSeconds(45));
    }

    private async Task TurnOffAsync()
    {
        if (_processService.IsRunning)
        {
            _menuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _processService.SendInputAsync("6");
            await WaitForMenuAsync(TimeSpan.FromSeconds(20));
            await _processService.StopAsync();
        }

        ResetCliStatusCard();
        _terminalProcessor.Reset();
        AppendLog("Обход отключён.\n");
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
            await Task.Delay(150);

        return true;
    }

    private async Task SyncPathToCliAsync(string folderPath)
    {
        _subMenuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _processService.SendInputAsync("4");
        if (await Task.WhenAny(_subMenuReadyTcs.Task, Task.Delay(TimeSpan.FromSeconds(8))) != _subMenuReadyTcs.Task)
            return;

        _terminalProcessor.ResetPathSavePrompt();
        _pathInputPromptTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _subMenuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _processService.SendInputAsync("1");
        await Task.WhenAny(_pathInputPromptTcs.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        await _processService.SendInputAsync(folderPath);
        await Task.WhenAny(_subMenuReadyTcs.Task, Task.Delay(TimeSpan.FromSeconds(15)));

        _menuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _processService.SendInputAsync("0");
        await Task.WhenAny(_menuReadyTcs.Task, Task.Delay(TimeSpan.FromSeconds(8)));
    }

    private async void OnAntigravityUpdateClicked(object sender, RoutedEventArgs e) =>
        await RunSafeAsync(CheckLatestReleaseAsync, "AgUpdate");

    private async void OnQuickCommandClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || !_processService.IsRunning || _isTransitioning)
            return;

        var cmd = btn.Tag?.ToString() ?? string.Empty;
        _isTransitioning = true;
        UpdateUiState();
        try
        {
            _terminalProcessor.ErrorLogMode = false;
            _terminalProcessor.ClearRecentKeys();
            _menuReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _processService.SendInputAsync(cmd);
            await WaitForMenuAsync(TimeSpan.FromSeconds(45));
        }
        finally
        {
            _isTransitioning = false;
            UpdateUiState();
        }
    }

    private async void OnSelectFilesFolderClicked(object sender, RoutedEventArgs e)
    {
        var selectedPath = PickFolder("Выберите папку Antigravity", _antigravityFolderPath);
        if (string.IsNullOrWhiteSpace(selectedPath) || !Directory.Exists(selectedPath))
            return;

        if (!AntigravityLocator.IsValidFolder(selectedPath!))
        {
            MessageBox.Show("В выбранной папке не найдены файлы Antigravity.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _antigravityFolderPath = selectedPath;
        AntigravityLocator.SaveFolder(_settings, selectedPath!);
        AppendLog($"Выбрана папка Antigravity: {selectedPath}\n");

        if (_processService.IsRunning)
            await RunSafeAsync(() => SyncPathToCliAsync(selectedPath!), "SyncPath");
        else
            _pendingPathToSync = selectedPath;
    }

    private async void OnPathsClicked(object sender, RoutedEventArgs e)
    {
        if (!_processService.IsRunning || _isTransitioning)
            return;

        var path = PromptText("Добавить путь к Antigravity", "Укажите путь к папке или файлу Antigravity:");
        if (string.IsNullOrWhiteSpace(path))
            return;

        _isTransitioning = true;
        UpdateUiState();
        try
        {
            await SyncPathToCliAsync(path!.Trim());
        }
        finally
        {
            _isTransitioning = false;
            UpdateUiState();
        }
    }

    private void OnProcessOutputReceived(string chunk)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var result = _terminalProcessor.ProcessChunk(chunk);
            foreach (var reply in result.AutoReplies)
            {
                var input = reply == CliAutoReplyKind.PressEnter ? string.Empty : "1";
                _ = _processService.SendInputAsync(input);
            }

            foreach (var status in result.StatusUpdates)
            {
                var label = status.Field switch
                {
                    CliStatusField.Bypass => CliBypassStatusLabel,
                    CliStatusField.BackgroundService => CliServiceStatusLabel,
                    CliStatusField.AntigravityApp => CliAppStatusLabel,
                    CliStatusField.AntigravityIde => CliIdeStatusLabel,
                    _ => CliCliStatusLabel
                };
                label.Text = status.DisplayText;
                label.Foreground = status.Tone switch
                {
                    CliStatusTone.Positive => (Brush)FindResource("AccentMintBrush"),
                    CliStatusTone.Warning => (Brush)FindResource("AccentAmberBrush"),
                    _ => (Brush)FindResource("TextSecondaryBrush")
                };
            }

            if (result.LogLines.Count > 0)
                AppendLog(string.Join("\n", result.LogLines) + "\n");

            if (result.SubMenuReady) _subMenuReadyTcs?.TrySetResult(true);
            if (result.MainMenuReady) _menuReadyTcs?.TrySetResult(true);
            if (result.PathInputPromptReady) _pathInputPromptTcs?.TrySetResult(true);
        });
    }

    private void OnProcessExited(int? exitCode)
    {
        Dispatcher.BeginInvoke(() =>
        {
            ResetCliStatusCard();
            _menuReadyTcs?.TrySetResult(false);
            _subMenuReadyTcs?.TrySetResult(false);
            _pathInputPromptTcs?.TrySetResult(false);
            _terminalProcessor.Reset();

            if (exitCode is not null and not 0)
                AppendLog($"[Ошибка] Процесс завершился с кодом {exitCode}.\n");

            UpdatePowerVisual();
            UpdateUiState();
        });
    }

    private void ResetCliStatusCard()
    {
        var dim = (Brush)FindResource("TextSecondaryBrush");
        foreach (var label in new[] { CliBypassStatusLabel, CliServiceStatusLabel, CliAppStatusLabel, CliIdeStatusLabel, CliCliStatusLabel })
        {
            label.Text = "Нет данных";
            label.Foreground = dim;
        }
    }
}
