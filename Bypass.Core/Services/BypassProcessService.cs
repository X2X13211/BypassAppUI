using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Core.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace AntigravityBypassUI.Core.Services;

public sealed partial class BypassProcessService : IDisposable
{
    private readonly IAppLogger _logger;
    private Process? _process;
    private CancellationTokenSource? _readCts;
    private Task? _pumpTask;
    private int _finalizeStarted;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private IntPtr _pseudoConsoleHandle = IntPtr.Zero;
    private SafeFileHandle? _ptyInputWriteHandle;
    private SafeFileHandle? _ptyOutputReadHandle;
    private FileStream? _ptyInputStream;
    private FileStream? _ptyOutputStream;

    public bool IsRunning => _process is { HasExited: false };

    public event Action<string>? OutputReceived;
    public event Action<int?>? ProcessExited;

    private static readonly Regex CursorMovePattern = new(@"\x1B\[\d+;\d+[Hf]", RegexOptions.Compiled);
    private static readonly Regex AnsiEscapePattern = new(
        @"\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B\[[0-?]*[ -/]*[@-~]|\x1B[()][A-Za-z0-9]|\x1B[@-Z\\-_]",
        RegexOptions.Compiled);

    public BypassProcessService(IAppLogger? logger = null)
    {
        _logger = logger ?? new FileAppLogger();
    }

    public static bool IsRunningAsAdministrator()
    {
        if (!PlatformCompat.IsWindows())
            return false;

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool RestartCurrentAppAsAdministrator()
    {
        var exePath = Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrWhiteSpace(exePath))
            return false;

        Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = true,
            Verb = "runas"
        });
        return true;
    }

    public Task StartAsync(string executablePath, string? arguments = null) =>
        StartAsync(executablePath, arguments, forceStandardPipes: false);

    public async Task StartAsync(string executablePath, string? arguments, bool forceStandardPipes)
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsRunning)
                return;

            if (!File.Exists(executablePath))
                throw new FileNotFoundException("Исполняемый файл не найден.", executablePath);

            Interlocked.Exchange(ref _finalizeStarted, 0);

            if (!forceStandardPipes && PlatformCompat.IsWindows() && !PlatformCompat.IsWindows7OrOlder())
            {
                try
                {
                    StartWithConPtyWindows(executablePath, arguments);
                    return;
                }
                catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or Win32Exception)
                {
                    _logger.Warn(nameof(BypassProcessService), $"ConPTY недоступен ({ex.Message}), переключаюсь на стандартные каналы.");
                    CleanupProcess();
                }
            }

            StartStandardProcess(executablePath, arguments);
        }
        catch (Win32Exception ex)
        {
            _logger.Error(nameof(BypassProcessService), "Ошибка запуска процесса CLI", ex);
            if (PlatformCompat.IsWindows7OrOlder() && ex.NativeErrorCode is 127 or 193 or -2147467259)
            {
                throw new InvalidOperationException(
                    "Этот выпуск antigravity-bypass-windows.exe требует Windows 8/10/11 и не поддерживается в Windows 7. Режим Zapret в Windows 7 работает.",
                    ex);
            }
            throw new InvalidOperationException(ErrorFormatter.Format(ex, "Ошибка запуска CLI"), ex);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private void StartStandardProcess(string executablePath, string? arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            Arguments = arguments ?? string.Empty,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        _process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        _process.Exited += OnProcessExited;

        if (!_process.Start())
            throw new InvalidOperationException("Не удалось запустить процесс.");

        _readCts = new CancellationTokenSource();
        var t1 = PumpStreamAsync(_process.StandardOutput, _readCts.Token);
        var t2 = PumpStreamAsync(_process.StandardError, _readCts.Token);
        _pumpTask = Task.WhenAll(t1, t2);
    }

    private void StartWithConPtyWindows(string executablePath, string? arguments)
    {
        var sa = new SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
            bInheritHandle = false,
            lpSecurityDescriptor = IntPtr.Zero
        };

        if (!CreatePipe(out var inRead, out var inWrite, ref sa, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось создать канал ввода ConPTY.");

        if (!CreatePipe(out var outRead, out var outWrite, ref sa, 0))
        {
            inRead.Dispose();
            inWrite.Dispose();
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось создать канал вывода ConPTY.");
        }

        var hPC = IntPtr.Zero;
        var attrList = IntPtr.Zero;

        try
        {
            var size = new COORD { X = 120, Y = 40 };
            var hr = CreatePseudoConsole(size, inRead, outWrite, 0, out hPC);
            if (hr != 0)
                throw new Win32Exception(hr, "Не удалось создать Windows Pseudo Console (ConPTY).");

            inRead.Dispose();
            outWrite.Dispose();

            var attrSize = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
            attrList = Marshal.AllocHGlobal(attrSize);

            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось инициализировать список атрибутов процесса.");

            if (!UpdateProcThreadAttribute(
                    attrList,
                    0,
                    (IntPtr)PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
                    hPC,
                    (IntPtr)IntPtr.Size,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось привязать ConPTY к процессу.");
            }

            var startupInfoEx = new STARTUPINFOEX
            {
                StartupInfo = new STARTUPINFO
                {
                    cb = Marshal.SizeOf<STARTUPINFOEX>(),
                    dwFlags = STARTF_USESHOWWINDOW | STARTF_USESTDHANDLES,
                    wShowWindow = 0
                },
                lpAttributeList = attrList
            };

            var commandLine = string.IsNullOrWhiteSpace(arguments)
                ? $"\"{executablePath}\""
                : $"\"{executablePath}\" {arguments}";
            var workingDir = Path.GetDirectoryName(executablePath) ?? Environment.CurrentDirectory;

            if (!CreateProcessW(
                    null,
                    commandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT,
                    IntPtr.Zero,
                    workingDir,
                    ref startupInfoEx,
                    out var processInfo))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось запустить процесс в ConPTY.");
            }

            _pseudoConsoleHandle = hPC;
            hPC = IntPtr.Zero;

            _ptyInputWriteHandle = inWrite;
            _ptyOutputReadHandle = outRead;
            _ptyInputStream = new FileStream(_ptyInputWriteHandle, FileAccess.Write, 4096, isAsync: false);
            _ptyOutputStream = new FileStream(_ptyOutputReadHandle, FileAccess.Read, 4096, isAsync: false);

            _readCts = new CancellationTokenSource();
            _pumpTask = Task.Run(() => PumpPtyStreamAsync(_ptyOutputStream, _readCts.Token));

            try
            {
                _process = Process.GetProcessById(processInfo.dwProcessId);
                _process.EnableRaisingEvents = true;
                _process.Exited += OnProcessExited;

                if (_process.HasExited)
                    OnProcessExited(_process, EventArgs.Empty);
            }
            catch (ArgumentException)
            {
                // Process exited immediately before GetProcessById attached: drain remaining ConPTY output cleanly.
                int? fastExitCode = GetExitCodeProcess(processInfo.hProcess, out var code) ? (int)code : null;
                _ = Task.Run(() => FinalizeExitedProcessAsync(fastExitCode));
            }
            finally
            {
                CloseHandle(processInfo.hThread);
                CloseHandle(processInfo.hProcess);
            }
        }
        catch
        {
            if (hPC != IntPtr.Zero)
                ClosePseudoConsole(hPC);
            inRead.Dispose();
            inWrite.Dispose();
            outRead.Dispose();
            outWrite.Dispose();
            CleanupConPty();
            throw;
        }
        finally
        {
            if (attrList != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attrList);
                Marshal.FreeHGlobal(attrList);
            }
        }
    }

    public async Task SendInputAsync(string input)
    {
        if (_process is not { HasExited: false })
            return;

        try
        {
            if (_ptyInputStream is not null)
            {
                var bytes = Encoding.UTF8.GetBytes((input ?? string.Empty) + "\r");
                await _ptyInputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                await _ptyInputStream.FlushAsync().ConfigureAwait(false);
                return;
            }

            await _process.StandardInput.WriteLineAsync(input).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _logger.Warn(nameof(BypassProcessService), $"Не удалось отправить ввод в процесс: {ex.Message}");
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            _readCts?.Cancel();

            if (_process is { HasExited: false })
            {
                try
                {
                    _process.Exited -= OnProcessExited;
                    _process.KillProcessTree();
                    _process.WaitForExit(1500);
                }
                catch
                {
                    // Process may have already exited.
                }
            }

            CleanupProcess();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task PumpPtyStreamAsync(FileStream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var charBuffer = new char[4096];
        var decoder = Encoding.UTF8.GetDecoder();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                if (read <= 0)
                    break;

                var charCount = decoder.GetChars(buffer, 0, read, charBuffer, 0, flush: false);
                if (charCount <= 0)
                    continue;

                var cleaned = CleanTerminalOutput(new string(charBuffer, 0, charCount));
                if (!string.IsNullOrEmpty(cleaned))
                    OutputReceived?.Invoke(cleaned);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Expected on shutdown.
        }
        catch (Exception ex)
        {
            OutputReceived?.Invoke($"\n[Ошибка чтения потока]: {ex.Message}\n");
        }
    }

    private async Task PumpStreamAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[1024];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (read <= 0)
                    break;

                var cleaned = CleanTerminalOutput(new string(buffer, 0, read));
                if (!string.IsNullOrEmpty(cleaned))
                    OutputReceived?.Invoke(cleaned);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Expected on shutdown.
        }
        catch (Exception ex)
        {
            OutputReceived?.Invoke($"\n[Ошибка чтения потока]: {ex.Message}\n");
        }
    }

    public static string CleanTerminalOutput(string raw)
    {
        var withBreaks = CursorMovePattern.Replace(raw, "\n");
        var stripped = AnsiEscapePattern.Replace(withBreaks, string.Empty);
        return stripped.Replace("\r\n", "\n").Replace("\r", "\n");
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        int? exitCode = null;
        try { exitCode = _process?.ExitCode; } catch { }

        _ = Task.Run(() => FinalizeExitedProcessAsync(exitCode));
    }

    private async Task FinalizeExitedProcessAsync(int? exitCode)
    {
        if (Interlocked.Exchange(ref _finalizeStarted, 1) != 0)
            return;

        // Give ConPTY a brief moment to flush remaining VT output before closing the pseudo-console.
        var hPc = Interlocked.Exchange(ref _pseudoConsoleHandle, IntPtr.Zero);
        if (hPc != IntPtr.Zero)
        {
            await Task.Delay(150).ConfigureAwait(false);
            try { ClosePseudoConsole(hPc); } catch { }
        }

        if (_pumpTask is not null)
        {
            await Task.WhenAny(_pumpTask, Task.Delay(500)).ConfigureAwait(false);
        }

        _readCts?.Cancel();
        CleanupProcess();
        ProcessExited?.Invoke(exitCode);
    }

    private void CleanupProcess()
    {
        if (_process is not null)
        {
            _process.Exited -= OnProcessExited;
            _process.Dispose();
            _process = null;
        }

        CleanupConPty();

        _readCts?.Dispose();
        _readCts = null;
    }

    private void CleanupConPty()
    {
        if (_pseudoConsoleHandle != IntPtr.Zero)
        {
            try { ClosePseudoConsole(_pseudoConsoleHandle); } catch { }
            _pseudoConsoleHandle = IntPtr.Zero;
        }

        _ptyInputStream?.Dispose();
        _ptyInputStream = null;
        _ptyOutputStream?.Dispose();
        _ptyOutputStream = null;

        _ptyInputWriteHandle?.Dispose();
        _ptyInputWriteHandle = null;
        _ptyOutputReadHandle?.Dispose();
        _ptyOutputReadHandle = null;
    }

    public void ForceKillAllRelatedProcesses()
    {
        StopOwnProcess();
        new WindowsProcessKiller().KillByName("antigravity-bypass-windows");
    }

    public void StopOwnProcess()
    {
        _readCts?.Cancel();

        try
        {
            if (_process is { HasExited: false })
            {
                _process.Exited -= OnProcessExited;
                _process.KillProcessTree();
            }
        }
        catch
        {
            // Ignore if already exited.
        }

        CleanupProcess();
    }

    public void Dispose()
    {
        StopOwnProcess();
        _lifecycleLock.Dispose();
    }

    #region Windows ConPTY P/Invoke

    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const int STARTF_USESHOWWINDOW = 0x00000001;
    private const int STARTF_USESTDHANDLES = 0x00000100;
    private const int PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = 0x00020016;

    [StructLayout(LayoutKind.Sequential)]
    private struct COORD { public short X; public short Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int CreatePseudoConsole(COORD size, SafeFileHandle hInput, SafeFileHandle hOutput, uint dwFlags, out IntPtr phPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void ClosePseudoConsole(IntPtr hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreatePipe(out SafeFileHandle hReadPipe, out SafeFileHandle hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, int nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string? lpApplicationName, string lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string? lpCurrentDirectory, ref STARTUPINFOEX lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    #endregion
}
