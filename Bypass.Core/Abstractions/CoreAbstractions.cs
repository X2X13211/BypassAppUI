namespace AntigravityBypassUI.Core.Abstractions;

public sealed record CommandExecutionResult(int ExitCode, string StdOut, string StdErr);

public interface ICommandRunner
{
    CommandExecutionResult Run(string fileName, string arguments, int timeoutMs = 5000);
}

public interface IProcessKiller
{
    void KillByName(string processName, Func<string?, bool>? pathFilter = null);
}

public interface IWinDivertDriverController
{
    void StopZapretAndDrivers(bool killAllSystemWinws, string? managedRootDir, string? activeConfigDir);
    bool IsDriverRunning(string serviceName = "WinDivert");
}

public interface ISettingsStore
{
    string Get(string key, string defaultValue);
    int GetInt(string key, int defaultValue);
    void Set(string key, string value);
    void SetInt(string key, int value);
    void Remove(string key);
}

public interface IAppLogger
{
    void Info(string source, string message);
    void Warn(string source, string message);
    void Error(string source, string message, Exception? exception = null);
}
