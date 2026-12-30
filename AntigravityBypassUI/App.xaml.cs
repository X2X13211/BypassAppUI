using AntigravityBypassUI.Core;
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
            Title = AppMetadata.WindowTitle,
            Width = 1072,
            Height = 826,
            MinimumWidth = 1072,
            MinimumHeight = 826,
            MaximumWidth = 1072,
            MaximumHeight = 826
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
