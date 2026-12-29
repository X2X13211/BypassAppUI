using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Diagnostics;

namespace AntigravityBypassUI.Services;

public sealed class AppErrorHandler
{
    private readonly IAppLogger _logger;
    private int _registered;

    public event Action<string>? UiErrorOccurred;

    public AppErrorHandler(IAppLogger logger)
    {
        _logger = logger;
    }

    public void RegisterGlobalHandlers()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
            return;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            _logger.Error("AppDomain", "Неперехваченное исключение процесса", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger.Error("TaskScheduler", "Необработанное исключение фоновой задачи", args.Exception);
            args.SetObserved();
        };
    }

    public void HandleWinUiException(Exception exception, string source)
    {
        _logger.Error(source, "Ошибка UI-потока", exception);
        UiErrorOccurred?.Invoke(ErrorFormatter.Format(exception, "Внутренняя ошибка интерфейса"));
    }

    public async Task RunSafeAsync(Func<Task> action, string context, Action<string>? reportToUi = null)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            _logger.Info(context, "Операция отменена.");
        }
        catch (Exception ex)
        {
            _logger.Error(context, $"Ошибка в {context}", ex);
            var message = ErrorFormatter.Format(ex);
            reportToUi?.Invoke(message);
        }
    }

    public void RunSafe(Action action, string context, Action<string>? reportToUi = null)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _logger.Error(context, $"Ошибка в {context}", ex);
            reportToUi?.Invoke(ErrorFormatter.Format(ex));
        }
    }
}
