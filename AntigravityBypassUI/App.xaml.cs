using AntigravityBypassUI.Core.Services;

namespace AntigravityBypassUI;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Dark;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new AppShell())
        {
            Title = "Bypass",
            Width = 1140,
            Height = 540,
            MinimumWidth = 940,
            MinimumHeight = 480
        };

        window.Destroying += (_, _) => CleanupServices(dispose: true);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CleanupServices(dispose: false);

        return window;
    }

    private static void CleanupServices(bool dispose)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services is null)
            return;

        try
        {
            var processService = services.GetService<BypassProcessService>();
            processService?.ForceKillAllRelatedProcesses();
            if (dispose)
                processService?.Dispose();
        }
        catch
        {
            // Ignore cleanup errors on exit.
        }

        try
        {
            var zapretService = services.GetService<ZapretService>();
            zapretService?.ForceStop();
            if (dispose)
                zapretService?.Dispose();
        }
        catch
        {
            // Ignore cleanup errors on exit.
        }
    }
}
