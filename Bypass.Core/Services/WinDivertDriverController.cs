using AntigravityBypassUI.Core.Abstractions;

namespace AntigravityBypassUI.Core.Services;

public sealed class WinDivertDriverController : IWinDivertDriverController
{
    private static readonly string[] DriverServiceNames = ["WinDivert", "WinDivert14"];
    private static readonly string[] WinwsProcessNames = ["winws2", "winws"];

    private readonly ICommandRunner _commandRunner;
    private readonly IProcessKiller _processKiller;
    private readonly IAppLogger _logger;

    public WinDivertDriverController(
        ICommandRunner? commandRunner = null,
        IProcessKiller? processKiller = null,
        IAppLogger? logger = null)
    {
        _commandRunner = commandRunner ?? new WindowsCommandRunner();
        _processKiller = processKiller ?? new WindowsProcessKiller();
        _logger = logger ?? new Diagnostics.FileAppLogger();
    }

    public void StopZapretAndDrivers(bool killAllSystemWinws, string? managedRootDir, string? activeConfigDir)
    {
        if (killAllSystemWinws)
        {
            TryStopService("zapret");
        }

        foreach (var procName in WinwsProcessNames)
        {
            _processKiller.KillByName(procName, path =>
            {
                if (killAllSystemWinws)
                    return true;

                if (string.IsNullOrWhiteSpace(path))
                    return false;

                var matchesRoot = !string.IsNullOrWhiteSpace(managedRootDir)
                    && path!.StartsWith(managedRootDir!, StringComparison.OrdinalIgnoreCase);
                var matchesActive = !string.IsNullOrWhiteSpace(activeConfigDir)
                    && path!.StartsWith(activeConfigDir!, StringComparison.OrdinalIgnoreCase);
                return matchesRoot || matchesActive;
            });
        }

        if (!PlatformCompat.IsWindows() || !killAllSystemWinws)
            return;

        // Unload WinDivert kernel services when stopping zapret system-wide (e.g., update, start, or app exit).
        foreach (var serviceName in DriverServiceNames)
        {
            TryStopAndDeleteKernelDriver(serviceName);
        }
    }

    public bool IsDriverRunning(string serviceName = "WinDivert")
    {
        if (!PlatformCompat.IsWindows())
            return false;

        var query = _commandRunner.Run("sc.exe", $"query \"{serviceName}\"", 2500);
        if (query.ExitCode != 0)
            return false;

        return query.StdOut.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0
            || query.StdOut.IndexOf("STOP_PENDING", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void TryStopService(string serviceName)
    {
        try
        {
            _commandRunner.Run("sc.exe", $"stop \"{serviceName}\"", 2500);
        }
        catch (Exception ex)
        {
            _logger.Warn(nameof(WinDivertDriverController), $"Не удалось остановить службу {serviceName}: {ex.Message}");
        }
    }

    private void TryStopAndDeleteKernelDriver(string serviceName)
    {
        try
        {
            var query = _commandRunner.Run("sc.exe", $"query \"{serviceName}\"", 2000);
            if (query.ExitCode != 0)
                return;

            _commandRunner.Run("sc.exe", $"stop \"{serviceName}\"", 3000);

            // Wait briefly for kernel driver transition from STOP_PENDING to STOPPED so .sys file lock releases.
            for (var attempt = 0; attempt < 10; attempt++)
            {
                var status = _commandRunner.Run("sc.exe", $"query \"{serviceName}\"", 1500);
                if (status.ExitCode != 0 || status.StdOut.IndexOf("STOPPED", StringComparison.OrdinalIgnoreCase) >= 0)
                    break;

                Thread.Sleep(150);
            }

            _commandRunner.Run("sc.exe", $"delete \"{serviceName}\"", 2000);
        }
        catch (Exception ex)
        {
            _logger.Warn(nameof(WinDivertDriverController), $"Ошибка выгрузки драйвера {serviceName}: {ex.Message}");
        }
    }
}
