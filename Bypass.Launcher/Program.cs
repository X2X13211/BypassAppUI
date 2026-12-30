using System.Diagnostics;
using System.Reflection;
using AntigravityBypassUI.Core;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Services;

namespace AntigravityBypassUI.Launcher;

internal static class Program
{
    private const string PayloadResourceName = "Bypass.Payload.zip";

    [STAThread]
    private static int Main(string[] args)
    {
        var logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Bypass",
            "Bypass",
            "Data",
            "logs");
        var logger = new FileAppLogger(logDir);

        try
        {
            if (args.Length > 0 && args[0].Equals("--verify-bundle", StringComparison.OrdinalIgnoreCase))
                return VerifyEmbeddedBundle(args.Length > 1 ? args[1] : null, logger);

            var runtimeRoot = ResolveWritableRuntimeRoot();
            var extractor = new PayloadRuntimeExtractor(runtimeRoot, logger);
            var runtimeDir = extractor.PrepareRuntimeDirectory(AppMetadata.CurrentVersion, OpenPayloadStream);

            var innerExePath = Path.Combine(runtimeDir, "Bypass.exe");
            var startInfo = new ProcessStartInfo
            {
                FileName = innerExePath,
                WorkingDirectory = runtimeDir,
                UseShellExecute = false
            };

            foreach (var arg in args)
                startInfo.ArgumentList.Add(arg);

            var launcherExePath = GetCurrentLauncherExecutablePath();
            if (!string.IsNullOrWhiteSpace(launcherExePath))
                startInfo.Environment[AppSelfUpdateService.LauncherExecutableEnvVar] = launcherExePath;

            var child = Process.Start(startInfo);
            if (child is null)
                throw new InvalidOperationException("Не удалось запустить основной процесс приложения Bypass.");

            return 0;
        }
        catch (Exception ex)
        {
            logger.Error(nameof(Program), "Ошибка запуска однофайлового пакета Bypass", ex);
            Win32MessageBox.ShowError(
                $"Не удалось запустить {AppMetadata.WindowTitle}.\n\n{ErrorFormatter.Format(ex)}\n\nЛог сохранён в: {logger.LogFilePath}");
            return 1;
        }
    }

    private static int VerifyEmbeddedBundle(string? testExtractRoot, FileAppLogger logger)
    {
        using var stream = OpenPayloadStream();
        if (string.IsNullOrWhiteSpace(testExtractRoot))
        {
            using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
            var names = archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var required in PayloadRuntimeExtractor.DefaultRequiredFiles)
            {
                if (!names.Contains(required))
                    throw new InvalidDataException($"Missing required runtime entry in bundle: {required}");
            }

            return 0;
        }

        var extractor = new PayloadRuntimeExtractor(testExtractRoot, logger);
        var runtimeDir = extractor.PrepareRuntimeDirectory(AppMetadata.CurrentVersion, OpenPayloadStream);
        return extractor.IsRuntimeReady(runtimeDir) ? 0 : 2;
    }

    private static Stream OpenPayloadStream() =>
        typeof(Program).Assembly.GetManifestResourceStream(PayloadResourceName)
        ?? throw new InvalidOperationException(
            $"Встроенный пакет '{PayloadResourceName}' не найден. Пересоберите или скачайте полный выпуск Bypass.");

    private static string ResolveWritableRuntimeRoot()
    {
        var localAppDataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Bypass",
            "runtime");

        if (TryEnsureWritableDirectory(localAppDataRoot))
            return localAppDataRoot;

        var tempRoot = Path.Combine(Path.GetTempPath(), "Bypass", "runtime");
        Directory.CreateDirectory(tempRoot);
        return tempRoot;
    }

    private static bool TryEnsureWritableDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetCurrentLauncherExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
            return Environment.ProcessPath;

        try
        {
            return Process.GetCurrentProcess().MainModule?.FileName;
        }
        catch
        {
            return Assembly.GetExecutingAssembly().Location;
        }
    }
}
