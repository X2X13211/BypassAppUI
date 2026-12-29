using System.Diagnostics;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Compatibility;

namespace AntigravityBypassUI.Core.Services;

public sealed class WindowsCommandRunner : ICommandRunner
{
    public CommandExecutionResult Run(string fileName, string arguments, int timeoutMs = 5000)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (proc is null)
                return new CommandExecutionResult(-1, string.Empty, "Failed to start process.");

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.KillProcessTree(); } catch { }
                return new CommandExecutionResult(-1, string.Empty, "Process timed out.");
            }

            Task.WaitAll(new Task[] { stdoutTask, stderrTask }, millisecondsTimeout: 500);
            var stdout = stdoutTask.IsCompleted ? stdoutTask.Result : string.Empty;
            var stderr = stderrTask.IsCompleted ? stderrTask.Result : string.Empty;
            return new CommandExecutionResult(proc.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, string.Empty, ex.Message);
        }
    }
}

public sealed class WindowsProcessKiller : IProcessKiller
{
    public void KillByName(string processName, Func<string?, bool>? pathFilter = null)
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (pathFilter is not null)
                    {
                        string? mainModulePath = null;
                        try { mainModulePath = proc.MainModule?.FileName; } catch { }
                        if (!pathFilter(mainModulePath))
                            continue;
                    }

                    if (!proc.HasExited)
                    {
                        proc.KillProcessTree();
                        proc.WaitForExit(600);
                    }
                }
                catch
                {
                    // Process may have exited or require higher privileges.
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore enumeration errors.
        }
    }
}
