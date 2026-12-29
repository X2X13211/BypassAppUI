using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using AntigravityBypassUI.Core.Abstractions;

namespace Bypass.Tests;

internal sealed class TempDirectoryScope : IDisposable
{
    public string Path { get; }

    public TempDirectoryScope(string? prefix = null)
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            (prefix ?? "BypassTests_") + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string SubPath(params string[] parts) =>
        parts.Aggregate(Path, System.IO.Path.Combine);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}

internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

    public List<Uri?> RequestedUris { get; } = [];

    public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        _responder = responder;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequestedUris.Add(request.RequestUri);
        var response = _responder(request);
        response.RequestMessage ??= request;
        return Task.FromResult(response);
    }

    public static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Html(HttpStatusCode code, string html) =>
        new(code) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    public static HttpResponseMessage Bytes(HttpStatusCode code, byte[] data) =>
        new(code) { Content = new ByteArrayContent(data) };
}

internal sealed class RecordingCommandRunner : ICommandRunner
{
    private readonly Func<string, string, CommandExecutionResult> _handler;

    public List<(string FileName, string Arguments)> Calls { get; } = [];

    public RecordingCommandRunner(Func<string, string, CommandExecutionResult> handler)
    {
        _handler = handler;
    }

    public CommandExecutionResult Run(string fileName, string arguments, int timeoutMs = 5000)
    {
        Calls.Add((fileName, arguments));
        return _handler(fileName, arguments);
    }
}

internal sealed class RecordingProcessKiller : IProcessKiller
{
    public List<string> KilledProcessNames { get; } = [];

    public void KillByName(string processName, Func<string?, bool>? pathFilter = null)
    {
        KilledProcessNames.Add(processName);
    }
}

internal sealed class FakeWinDivertDriverController : IWinDivertDriverController
{
    public int StopCalls { get; private set; }
    public bool LastKillAllFlag { get; private set; }
    public bool DriverRunning { get; set; }
    public Action? OnStop { get; set; }

    public void StopZapretAndDrivers(bool killAllSystemWinws, string? managedRootDir, string? activeConfigDir)
    {
        StopCalls++;
        LastKillAllFlag = killAllSystemWinws;
        OnStop?.Invoke();
    }

    public bool IsDriverRunning(string serviceName = "WinDivert") => DriverRunning;
}

internal sealed class InMemorySettingsStore : ISettingsStore
{
    private readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);

    public string Get(string key, string defaultValue) =>
        _map.TryGetValue(key, out var val) ? val : defaultValue;

    public int GetInt(string key, int defaultValue) =>
        _map.TryGetValue(key, out var val) && int.TryParse(val, out var i) ? i : defaultValue;

    public void Set(string key, string value) => _map[key] = value;

    public void SetInt(string key, int value) => _map[key] = value.ToString();

    public void Remove(string key) => _map.Remove(key);
}

internal sealed class NullAppLogger : IAppLogger
{
    public void Info(string source, string message) { }
    public void Warn(string source, string message) { }
    public void Error(string source, string message, Exception? exception = null) { }
}

internal static class ZapretArchiveBuilder
{
    public static byte[] BuildZapretArchiveBytes(
        string topFolderName,
        byte[]? winDivertSysBytes = null,
        string? extraStrategyContent = null,
        bool includeMaliciousZipSlipEntry = false)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var prefix = string.IsNullOrEmpty(topFolderName) ? string.Empty : topFolderName + "/";

            AddTextEntry(archive, $"{prefix}general.bat", extraStrategyContent ?? "@echo off\nstart \"zapret\" /min \"%BIN%winws2.exe\" --wf-tcp-out=443 ^\n--lua-init=@\"%LUA%blobs.lua\"");
            AddTextEntry(archive, $"{prefix}general (ALT).bat", "@echo off\n\"%BIN%winws2.exe\" --wf-tcp-out=80,443 --hostlist=\"%LISTS%list-general.txt\"");
            AddBytesEntry(archive, $"{prefix}bin/winws2.exe", Encoding.ASCII.GetBytes("MZ_FAKE_WINWS2"));
            AddBytesEntry(archive, $"{prefix}bin/WinDivert64.sys", winDivertSysBytes ?? Encoding.ASCII.GetBytes("WINDIVERT_DRIVER_V2"));
            AddTextEntry(archive, $"{prefix}lists/list-general.txt", "youtube.com\ndiscord.com\n");
            AddTextEntry(archive, $"{prefix}lua/blobs.lua", "-- lua");

            if (includeMaliciousZipSlipEntry)
                AddTextEntry(archive, "../../evil.txt", "pwned");
        }

        return ms.ToArray();
    }

    private static void AddTextEntry(ZipArchive archive, string entryPath, string text) =>
        AddBytesEntry(archive, entryPath, Encoding.UTF8.GetBytes(text));

    private static void AddBytesEntry(ZipArchive archive, string entryPath, byte[] bytes)
    {
        var entry = archive.CreateEntry(entryPath);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }
}
