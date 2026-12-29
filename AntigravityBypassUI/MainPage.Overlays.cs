using AntigravityBypassUI.Services;

namespace AntigravityBypassUI;

public partial class MainPage
{
    private async void OnPixelSplashCompleted(object? sender, EventArgs e)
    {
        await _errorHandler.RunSafeAsync(
            async () =>
            {
                PixelSplashOverlay.InputTransparent = true;
                await PixelSplashOverlay.FadeTo(0, 480, Easing.CubicOut);
                PixelSplash.Stop();
                PixelSplashOverlay.IsVisible = false;
                RootGrid.Children.Remove(PixelSplashOverlay);
#if WINDOWS
                MauiProgram.TrimWorkingSet();
#endif
            },
            "PixelSplashCompleted");
    }

    private async void OnThemeSwitcherTapped(object? sender, TappedEventArgs e)
    {
        await _errorHandler.RunSafeAsync(
            async () =>
            {
                await ThemeToggleTrack.ScaleTo(0.95, 65, Easing.CubicOut);
                await ThemeToggleTrack.ScaleTo(1.0, 95, Easing.CubicIn);
                _themeIndex = (_themeIndex + 1) % ThemeManager.PaletteCount;
                _settings.SetInt("AppThemePalette", _themeIndex);
                ApplyTheme(_themeIndex, animate: true);
            },
            "ThemeSwitch");
    }

    private void ApplyTheme(int index, bool animate) =>
        ThemeManager.ApplyTheme(
            index,
            animate,
            ThemeToggleThumbContainer,
            ThemeActiveGlow,
            ThemeToggleThumb,
            ThemeToggleTrack,
            CanvasBackgroundBox,
            OrbTopRight,
            OrbLeftMid,
            OrbBottomRight,
            StrategyDropdownCard,
            FaqCard,
            SettingsCard,
            DonateCard);

    private void OnThemeTogglePointerEntered(object? sender, PointerEventArgs e)
    {
        ThemeManager.UpdateHoverBrushCenter(ThemeToggleTrack, ThemeHoverGlowBrush, e);
        _ = ThemeHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnThemeTogglePointerMoved(object? sender, PointerEventArgs e) =>
        ThemeManager.UpdateHoverBrushCenter(ThemeToggleTrack, ThemeHoverGlowBrush, e);

    private void OnThemeTogglePointerExited(object? sender, PointerEventArgs e) =>
        _ = ThemeHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);

    private void OnYouTubeTogglePointerEntered(object? sender, PointerEventArgs e)
    {
        ThemeManager.UpdateHoverBrushCenter(YouTubeToggleTrack, YouTubeHoverGlowBrush, e);
        _ = YouTubeHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnYouTubeTogglePointerMoved(object? sender, PointerEventArgs e) =>
        ThemeManager.UpdateHoverBrushCenter(YouTubeToggleTrack, YouTubeHoverGlowBrush, e);

    private void OnYouTubeTogglePointerExited(object? sender, PointerEventArgs e) =>
        _ = YouTubeHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);

    private void OnDiscordTogglePointerEntered(object? sender, PointerEventArgs e)
    {
        ThemeManager.UpdateHoverBrushCenter(DiscordToggleTrack, DiscordHoverGlowBrush, e);
        _ = DiscordHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnDiscordTogglePointerMoved(object? sender, PointerEventArgs e) =>
        ThemeManager.UpdateHoverBrushCenter(DiscordToggleTrack, DiscordHoverGlowBrush, e);

    private void OnDiscordTogglePointerExited(object? sender, PointerEventArgs e) =>
        _ = DiscordHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);

    private void OnStrategyClosePointerEntered(object? sender, PointerEventArgs e)
    {
        ThemeManager.UpdateHoverBrushCenter(StrategyCloseButton, StrategyCloseHoverGlowBrush, e);
        _ = StrategyCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnStrategyClosePointerMoved(object? sender, PointerEventArgs e) =>
        ThemeManager.UpdateHoverBrushCenter(StrategyCloseButton, StrategyCloseHoverGlowBrush, e);

    private void OnStrategyClosePointerExited(object? sender, PointerEventArgs e) =>
        _ = StrategyCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);

    private void OnSettingsClosePointerEntered(object? sender, PointerEventArgs e)
    {
        ThemeManager.UpdateHoverBrushCenter(SettingsCloseButton, SettingsCloseHoverGlowBrush, e);
        _ = SettingsCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnSettingsClosePointerMoved(object? sender, PointerEventArgs e) =>
        ThemeManager.UpdateHoverBrushCenter(SettingsCloseButton, SettingsCloseHoverGlowBrush, e);

    private void OnSettingsClosePointerExited(object? sender, PointerEventArgs e) =>
        _ = SettingsCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);

    private void OnDonateClosePointerEntered(object? sender, PointerEventArgs e)
    {
        ThemeManager.UpdateHoverBrushCenter(DonateCloseButton, DonateCloseHoverGlowBrush, e);
        _ = DonateCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnDonateClosePointerMoved(object? sender, PointerEventArgs e) =>
        ThemeManager.UpdateHoverBrushCenter(DonateCloseButton, DonateCloseHoverGlowBrush, e);

    private void OnDonateClosePointerExited(object? sender, PointerEventArgs e) =>
        _ = DonateCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);

    private void OnFaqClosePointerEntered(object? sender, PointerEventArgs e)
    {
        ThemeManager.UpdateHoverBrushCenter(FaqCloseButton, FaqCloseHoverGlowBrush, e);
        _ = FaqCloseHoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnFaqClosePointerMoved(object? sender, PointerEventArgs e) =>
        ThemeManager.UpdateHoverBrushCenter(FaqCloseButton, FaqCloseHoverGlowBrush, e);

    private void OnFaqClosePointerExited(object? sender, PointerEventArgs e) =>
        _ = FaqCloseHoverGlow.FadeTo(0.0, 180, Easing.CubicIn);

    private async void OnSupportClicked(object? sender, EventArgs e)
    {
        await _errorHandler.RunSafeAsync(
            () => Launcher.Default.OpenAsync(new Uri("https://t.me/Xapt28X")),
            "SupportLink",
            msg =>
            {
                _terminalProcessor.ErrorLogMode = true;
                AppendLog($"[Ошибка] Не удалось открыть ссылку поддержки: {msg}\n");
            });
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

    private void OnFaqBackdropTapped(object? sender, TappedEventArgs e) => FaqOverlay.IsVisible = false;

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

    private void OnSettingsBackdropTapped(object? sender, TappedEventArgs e) => SettingsOverlay.IsVisible = false;

    private async void OnSettingsSaveClicked(object? sender, EventArgs e)
    {
        await _errorHandler.RunSafeAsync(
            SaveSettingsCoreAsync,
            "SettingsSave",
            msg => AppendActiveLog($"[Ошибка настроек] {msg}\n"));
    }

    private async Task SaveSettingsCoreAsync()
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

    private void OnDonateClicked(object? sender, EventArgs e) => DonateOverlay.IsVisible = true;

    private void OnDonateBackdropTapped(object? sender, TappedEventArgs e) => DonateOverlay.IsVisible = false;

    private async void OnCopyWalletClicked(object? sender, EventArgs e)
    {
        if (sender is not Controls.LiquidGlassButton btn)
            return;

        var address = btn.CommandParameter?.ToString();
        if (string.IsNullOrWhiteSpace(address))
            return;

        await _errorHandler.RunSafeAsync(
            async () =>
            {
                await Clipboard.Default.SetTextAsync(address);
                btn.IconSource = "icon_check.png";
                await Task.Delay(1400);
                btn.IconSource = "icon_copy.png";
            },
            "CopyWallet");
    }
}
