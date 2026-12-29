using System.IO;
using System.Net;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using AntigravityBypassUI.Core;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Services;

namespace BypassAppUI.Win7;

public partial class App : Application
{
    private IAppLogger? _logger;
    private ZapretService? _zapretService;
    private BypassProcessService? _processService;

    static App()
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;
    }

    private static Assembly? ResolveEmbeddedAssembly(object? sender, ResolveEventArgs args)
    {
        var name = new AssemblyName(args.Name).Name;
        if (!string.Equals(name, "Bypass.Core", StringComparison.OrdinalIgnoreCase))
            return null;

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Bypass.Core.dll");
        if (stream is null)
            return null;

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Assembly.Load(ms.ToArray());
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        EnsureTls12();

        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AntigravityBypassUI",
            "AntigravityBypassUI",
            "Data");

        Directory.CreateDirectory(appDataDir);
        _logger = new FileAppLogger(Path.Combine(appDataDir, "logs"));

        RegisterExceptionHandlers();

        var settings = new FileSettingsStore(Path.Combine(appDataDir, "win7-settings.json"));
        var driverController = new WinDivertDriverController(logger: _logger);
        var releaseService = new GitHubReleaseService(appDataDir, settings, _logger);
        var selfUpdateService = new AppSelfUpdateService(appDataDir, settings, isWin7Edition: true, AppMetadata.CurrentVersion, _logger);
        _processService = new BypassProcessService(_logger);
        _zapretService = new ZapretService(appDataDir, settings, driverController, _logger);

        var mainWindow = new MainWindow(releaseService, _processService, _zapretService, selfUpdateService, settings, _logger);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupServices();
        base.OnExit(e);
    }

    private void RegisterExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            _logger?.Error("AppDomain", "Неперехваченное исключение", args.ExceptionObject as Exception);
            CleanupServices();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger?.Error("TaskScheduler", "Ошибка фоновой задачи", args.Exception);
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.Error("Dispatcher", "Ошибка UI-потока", e.Exception);
        e.Handled = true;
        MessageBox.Show(
            ErrorFormatter.Format(e.Exception, "Произошла ошибка"),
            "Bypass (Windows 7)",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void CleanupServices()
    {
        try { _processService?.ForceKillAllRelatedProcesses(); } catch { }
        try { _processService?.Dispose(); } catch { }
        try { _zapretService?.ForceStop(); } catch { }
        try { _zapretService?.Dispose(); } catch { }
    }

    private static void EnsureTls12()
    {
        try
        {
            ServicePointManager.SecurityProtocol |=
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
        }
        catch
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }
    }
}
