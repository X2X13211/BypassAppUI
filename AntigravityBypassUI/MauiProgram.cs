using AntigravityBypassUI.Core;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Services;
using AntigravityBypassUI.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;

#if WINDOWS
using System.Runtime.InteropServices;
using AntigravityBypassUI.Platforms.Windows;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using WinRT.Interop;
#endif

namespace AntigravityBypassUI;

public static class MauiProgram
{
#if WINDOWS
    private static TrayIconService? _trayIcon;
    private static int _shuttingDown;
    public static event Action<bool>? WindowActiveChanged;
#endif

    public static MauiApp CreateMauiApp()
    {
        var logger = new FileAppLogger(Path.Combine(FileSystem.AppDataDirectory, "logs"));
        var errorHandler = new AppErrorHandler(logger);
        errorHandler.RegisterGlobalHandlers();

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("SF-Pro-Text-Regular.otf", "SFPro");
                fonts.AddFont("SF-Pro-Text-Semibold.otf", "SFProSemibold");
                fonts.AddFont("SF-Pro-Display-Bold.otf", "SFProBold");
            })
            .ConfigureLifecycleEvents(events =>
            {
#if WINDOWS
                events.AddWindows(windows =>
                {
                    windows.OnWindowCreated(window => ConfigureWindowsMainWindow(window, logger));
                });
#endif
            });

        builder.Services.AddSingleton<IAppLogger>(logger);
        builder.Services.AddSingleton(errorHandler);
        builder.Services.AddSingleton<ISettingsStore, MauiSettingsStore>();
        builder.Services.AddSingleton<IWinDivertDriverController>(sp =>
            new WinDivertDriverController(logger: sp.GetRequiredService<IAppLogger>()));
        builder.Services.AddSingleton(sp =>
            new GitHubReleaseService(
                FileSystem.AppDataDirectory,
                sp.GetRequiredService<ISettingsStore>(),
                sp.GetRequiredService<IAppLogger>()));
        builder.Services.AddSingleton(sp =>
            new AppSelfUpdateService(
                FileSystem.AppDataDirectory,
                sp.GetRequiredService<ISettingsStore>(),
                currentVersion: AppMetadata.CurrentVersion,
                logger: sp.GetRequiredService<IAppLogger>()));
        builder.Services.AddSingleton(sp =>
            new BypassProcessService(sp.GetRequiredService<IAppLogger>()));
        builder.Services.AddSingleton(sp =>
            new ZapretService(
                FileSystem.AppDataDirectory,
                sp.GetRequiredService<ISettingsStore>(),
                sp.GetRequiredService<IWinDivertDriverController>(),
                sp.GetRequiredService<IAppLogger>()));
        builder.Services.AddSingleton<MainPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

#if WINDOWS
    private static void ConfigureWindowsMainWindow(Microsoft.UI.Xaml.Window window, IAppLogger logger)
    {
        try
        {
            window.ExtendsContentIntoTitleBar = true;

            var hwnd = WindowNative.GetWindowHandle(window);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Resources", "AppIcon", "appicon.ico");
            if (appWindow is not null && File.Exists(iconPath))
            {
                try { appWindow.SetIcon(iconPath); } catch { }
            }

            if (appWindow is not null)
            {
                appWindow.Title = AppMetadata.WindowTitle;

                if (appWindow.Presenter is OverlappedPresenter initialPresenter)
                {
                    initialPresenter.IsMaximizable = false;
                    initialPresenter.IsResizable = false;
                }
                void ShutdownAll()
                {
                    if (Interlocked.Exchange(ref _shuttingDown, 1) != 0)
                        return;

                    try { appWindow.Hide(); } catch { }
                    try { _trayIcon?.Dispose(); } catch { }
                    _trayIcon = null;

                    var services = IPlatformApplication.Current?.Services;
                    var processService = services?.GetService<BypassProcessService>();
                    var zapretService = services?.GetService<ZapretService>();

                    _ = Task.Run(() =>
                    {
                        try { processService?.ForceKillAllRelatedProcesses(); } catch { }
                        try { zapretService?.ForceStop(); } catch { }
                        Environment.Exit(0);
                    });
                }

                try
                {
                    _trayIcon?.Dispose();
                    _trayIcon = new TrayIconService(hwnd, iconPath, AppMetadata.WindowTitle, ShutdownAll);
                }
                catch (Exception ex)
                {
                    logger.Warn(nameof(MauiProgram), $"Не удалось создать иконку в трее: {ex.Message}");
                }

                appWindow.Closing += (_, args) =>
                {
                    args.Cancel = true;
                    ShutdownAll();
                };

                appWindow.Changed += (_, args) =>
                {
                    try
                    {
                        if (args.DidPresenterChange && appWindow.Presenter is OverlappedPresenter p)
                        {
                            p.IsMaximizable = false;
                            p.IsResizable = false;
                            if (p.State == OverlappedPresenterState.Maximized)
                                p.Restore();

                            var isMinimized = p.State == OverlappedPresenterState.Minimized;
                            WindowActiveChanged?.Invoke(!isMinimized && appWindow.IsVisible);
                            if (isMinimized)
                                TrimWorkingSet();
                        }
                        else if (args.DidVisibilityChange)
                        {
                            var isMinimized = appWindow.Presenter is OverlappedPresenter p2 && p2.State == OverlappedPresenterState.Minimized;
                            WindowActiveChanged?.Invoke(appWindow.IsVisible && !isMinimized);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(nameof(MauiProgram), $"Ошибка обработки изменения состояния окна: {ex.Message}");
                    }
                };
            }

            if (appWindow?.TitleBar is { } titleBar)
            {
                titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
                titleBar.ButtonForegroundColor = Microsoft.UI.ColorHelper.FromArgb(255, 226, 232, 240);
                titleBar.ButtonHoverBackgroundColor = Microsoft.UI.ColorHelper.FromArgb(40, 255, 255, 255);
                titleBar.ButtonHoverForegroundColor = Microsoft.UI.Colors.White;
            }
        }
        catch (Exception ex)
        {
            logger.Error(nameof(MauiProgram), "Ошибка настройки главного окна Windows", ex);
        }
    }

    public static void PrepareExitForSelfUpdate()
    {
        if (Interlocked.Exchange(ref _shuttingDown, 1) != 0)
            return;

        try { _trayIcon?.Dispose(); } catch { }
        _trayIcon = null;
    }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public static void TrimWorkingSet()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
        }
        catch
        {
            // Ignore memory trimming errors.
        }
    }
#endif
}
