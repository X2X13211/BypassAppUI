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

        window.Destroying += (_, _) =>
        {
            var svc = IPlatformApplication.Current?.Services.GetService<AntigravityBypassUI.Services.BypassProcessService>();
            svc?.ForceKillAllRelatedProcesses();
            svc?.Dispose();
            var zapret = IPlatformApplication.Current?.Services.GetService<AntigravityBypassUI.Services.ZapretService>();
            zapret?.ForceStop();
            zapret?.Dispose();
        };

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            var svc = IPlatformApplication.Current?.Services.GetService<AntigravityBypassUI.Services.BypassProcessService>();
            svc?.ForceKillAllRelatedProcesses();
            var zapret = IPlatformApplication.Current?.Services.GetService<AntigravityBypassUI.Services.ZapretService>();
            zapret?.ForceStop();
        };

        return window;
    }
}
