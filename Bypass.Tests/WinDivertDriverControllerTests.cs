using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Services;

namespace Bypass.Tests;

public sealed class WinDivertDriverControllerTests
{
    [Fact]
    public void StopZapretAndDrivers_KillsWinwsAndStopsAndDeletesWinDivertServices()
    {
        var runner = new RecordingCommandRunner((_, args) =>
        {
            if (args.StartsWith("query", StringComparison.OrdinalIgnoreCase))
            {
                return args.Contains("WinDivert14")
                    ? new CommandExecutionResult(1060, string.Empty, "not installed")
                    : new CommandExecutionResult(0, "STATE : 1 STOPPED", string.Empty);
            }

            return new CommandExecutionResult(0, string.Empty, string.Empty);
        });
        var killer = new RecordingProcessKiller();
        var controller = new WinDivertDriverController(runner, killer, new NullAppLogger());

        controller.StopZapretAndDrivers(killAllSystemWinws: true, managedRootDir: @"C:\Data\zapret", activeConfigDir: @"C:\Data\zapret\current");

        Assert.Contains("winws2", killer.KilledProcessNames);
        Assert.Contains("winws", killer.KilledProcessNames);
        Assert.Contains(runner.Calls, c => c.FileName == "sc.exe" && c.Arguments == "stop \"zapret\"");
        Assert.Contains(runner.Calls, c => c.FileName == "sc.exe" && c.Arguments == "stop \"WinDivert\"");
        Assert.Contains(runner.Calls, c => c.FileName == "sc.exe" && c.Arguments == "delete \"WinDivert\"");
        Assert.DoesNotContain(runner.Calls, c => c.Arguments == "delete \"WinDivert14\"");
    }

    [Fact]
    public void IsDriverRunning_DetectsRunningAndStoppedStates()
    {
        var stateOutput = "STATE : 4 RUNNING";
        var runner = new RecordingCommandRunner((_, _) => new CommandExecutionResult(0, stateOutput, string.Empty));
        var controller = new WinDivertDriverController(runner, new RecordingProcessKiller(), new NullAppLogger());

        Assert.True(controller.IsDriverRunning("WinDivert"));

        stateOutput = "STATE : 1 STOPPED";
        Assert.False(controller.IsDriverRunning("WinDivert"));
    }
}
