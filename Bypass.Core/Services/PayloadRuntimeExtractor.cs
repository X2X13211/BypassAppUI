using System.Security.Cryptography;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Diagnostics;

namespace AntigravityBypassUI.Core.Services;

public sealed class PayloadRuntimeExtractor
{
    public const string ReadyMarkerFileName = ".ready";

    public static readonly IReadOnlyList<string> DefaultRequiredFiles =
    [
        "Bypass.exe",
        "Bypass.dll",
        "Microsoft.ui.xaml.dll",
        "resources.pri"
    ];

    private readonly string _runtimeRootDir;
    private readonly IAppLogger _logger;
    private readonly IReadOnlyCollection<string> _requiredFiles;

    public PayloadRuntimeExtractor(
        string runtimeRootDir,
        IAppLogger? logger = null,
        IReadOnlyCollection<string>? requiredFiles = null)
    {
        if (string.IsNullOrWhiteSpace(runtimeRootDir))
            throw new ArgumentException("Runtime root directory cannot be empty.", nameof(runtimeRootDir));

        _runtimeRootDir = Path.GetFullPath(runtimeRootDir);
        _logger = logger ?? new FileAppLogger();
        _requiredFiles = requiredFiles ?? DefaultRequiredFiles;
    }

    public string PrepareRuntimeDirectory(string version, Func<Stream> openPayloadStream)
    {
        if (string.IsNullOrWhiteSpace(version))
            throw new ArgumentException("Version cannot be empty.", nameof(version));

        ArgumentNullException.ThrowIfNull(openPayloadStream);

        Directory.CreateDirectory(_runtimeRootDir);

        using var payloadStream = openPayloadStream()
            ?? throw new InvalidDataException("Встроенный архив приложения отсутствует или повреждён.");

        var hashPrefix = ComputeShortSha256(payloadStream);
        var sanitizedVersion = SanitizeToken(version);
        var folderName = $"{sanitizedVersion}-{hashPrefix}";
        var targetDir = Path.Combine(_runtimeRootDir, folderName);

        if (IsRuntimeReady(targetDir))
        {
            CleanupOldRuntimes(folderName);
            return targetDir;
        }

        using var mutex = AcquireExtractionMutex(folderName);
        if (IsRuntimeReady(targetDir))
        {
            CleanupOldRuntimes(folderName);
            return targetDir;
        }

        var stagingDir = Path.Combine(_runtimeRootDir, $".staging-{Guid.NewGuid():N}");
        try
        {
            if (payloadStream.CanSeek)
            {
                payloadStream.Position = 0;
                ZipArchiveExtractor.ExtractSafely(payloadStream, stagingDir);
            }
            else
            {
                using var reopened = openPayloadStream()
                    ?? throw new InvalidDataException("Не удалось повторно открыть встроенный архив приложения.");
                ZipArchiveExtractor.ExtractSafely(reopened, stagingDir);
            }

            if (!HasRequiredFiles(stagingDir))
                throw new InvalidDataException("Распакованный пакет приложения неполон или повреждён.");

            File.WriteAllText(Path.Combine(stagingDir, ReadyMarkerFileName), version);

            SafeDeleteDirectory(targetDir);
            Directory.Move(stagingDir, targetDir);

            _logger.Info(nameof(PayloadRuntimeExtractor), $"Среда выполнения распакована в {targetDir}");
            CleanupOldRuntimes(folderName);
            return targetDir;
        }
        finally
        {
            SafeDeleteDirectory(stagingDir);
            TryReleaseMutex(mutex);
        }
    }

    public bool IsRuntimeReady(string directory)
    {
        if (!Directory.Exists(directory))
            return false;

        if (!File.Exists(Path.Combine(directory, ReadyMarkerFileName)))
            return false;

        return HasRequiredFiles(directory);
    }

    private bool HasRequiredFiles(string directory)
    {
        foreach (var relativePath in _requiredFiles)
        {
            var fullPath = Path.Combine(directory, relativePath);
            if (!File.Exists(fullPath))
                return false;
        }

        return true;
    }

    private void CleanupOldRuntimes(string activeFolderName)
    {
        try
        {
            if (!Directory.Exists(_runtimeRootDir))
                return;

            foreach (var dir in Directory.GetDirectories(_runtimeRootDir))
            {
                var name = Path.GetFileName(dir);
                if (name.Equals(activeFolderName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (name.StartsWith(".staging-", StringComparison.OrdinalIgnoreCase))
                    continue;

                SafeDeleteDirectory(dir);
            }
        }
        catch
        {
            // Cleanup is best-effort; active processes may still lock older runtime files.
        }
    }

    private static Mutex? AcquireExtractionMutex(string folderName)
    {
        try
        {
            var mutex = new Mutex(false, $@"Local\BypassRuntimeExtract_{SanitizeToken(folderName)}");
            try
            {
                mutex.WaitOne(TimeSpan.FromSeconds(60));
            }
            catch (AbandonedMutexException)
            {
                // Proceed if a previous launcher crashed mid-extraction.
            }

            return mutex;
        }
        catch
        {
            return null;
        }
    }

    private static void TryReleaseMutex(Mutex? mutex)
    {
        if (mutex is null)
            return;

        try { mutex.ReleaseMutex(); } catch { }
        try { mutex.Dispose(); } catch { }
    }

    private static string ComputeShortSha256(Stream stream)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(stream);
        return Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }

    private static string SanitizeToken(string value)
    {
        var chars = value.Trim()
            .Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_')
            .ToArray();
        return new string(chars);
    }

    private static void SafeDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        try { Directory.Delete(path, recursive: true); } catch { }
    }
}
