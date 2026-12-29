using AntigravityBypassUI.Services;

namespace AntigravityBypassUI.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
        InitializeComponent();
        UnhandledException += OnWinUiUnhandledException;
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    private void OnWinUiUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            var handler = IPlatformApplication.Current?.Services.GetService<AppErrorHandler>();
            handler?.HandleWinUiException(e.Exception, "WinUI");
            e.Handled = true;
        }
        catch
        {
            // Allow system crash reporting if handler itself is unavailable.
        }
    }
}
