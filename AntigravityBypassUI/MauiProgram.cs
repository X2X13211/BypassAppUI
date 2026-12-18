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
    public static event Action<bool>? WindowActiveChanged;
#endif

    public static MauiApp CreateMauiApp()
    {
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
                    windows.OnWindowCreated(window =>
                    {
                        window.ExtendsContentIntoTitleBar = true;

                        var hwnd = WindowNative.GetWindowHandle(window);
                        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
                        var appWindow = AppWindow.GetFromWindowId(windowId);

                        var iconPath = Path.Combine(AppContext.BaseDirectory, "Resources", "AppIcon", "appicon.ico");
                        if (appWindow is not null && File.Exists(iconPath))
                        {
                            appWindow.SetIcon(iconPath);
                        }

                        if (appWindow is not null)
                        {
                            void ShutdownAll()
                            {
                                try { appWindow.Hide(); } catch { }
                                _trayIcon?.Dispose();
                                _trayIcon = null;

                                var processService = IPlatformApplication.Current?.Services.GetService<BypassProcessService>();
                                var zapretService = IPlatformApplication.Current?.Services.GetService<ZapretService>();

                                _ = Task.Run(() =>
                                {
                                    try { processService?.ForceKillAllRelatedProcesses(); } catch { }
                                    try { zapretService?.ForceStop(); } catch { }
                                    Environment.Exit(0);
                                });
                            }

                            _trayIcon?.Dispose();
                            _trayIcon = new TrayIconService(hwnd, iconPath, "Bypass", ShutdownAll);

                            appWindow.Closing += (_, args) =>
                            {
                                args.Cancel = true;
                                ShutdownAll();
                            };

                            appWindow.Changed += (_, args) =>
                            {
                                if (args.DidPresenterChange && appWindow.Presenter is OverlappedPresenter p)
                                {
                                    var isMinimized = p.State == OverlappedPresenterState.Minimized;
                                    WindowActiveChanged?.Invoke(!isMinimized && appWindow.IsVisible);
                                    if (isMinimized)
                                    {
                                        TrimWorkingSet();
                                    }
                                }
                                else if (args.DidVisibilityChange)
                                {
                                    var isMinimized = appWindow.Presenter is OverlappedPresenter p2 && p2.State == OverlappedPresenterState.Minimized;
                                    WindowActiveChanged?.Invoke(appWindow.IsVisible && !isMinimized);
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
                    });
                });
#endif
            });

        builder.Services.AddSingleton<GitHubReleaseService>();
        builder.Services.AddSingleton<BypassProcessService>();
        builder.Services.AddSingleton<ZapretService>();
        builder.Services.AddSingleton<MainPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

#if WINDOWS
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
            // Ignore
        }
    }
#endif
}
