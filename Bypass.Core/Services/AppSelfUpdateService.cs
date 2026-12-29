using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Core.Services;

public enum SelfUpdatePackageKind
{
    SingleFileExe,
    FolderArchiveZip
}

public sealed record StagedSelfUpdate(
    string VersionTag,
    SelfUpdatePackageKind PackageKind,
    string StagedPath,
    string TargetExePath,
    string TargetDirectory);

public sealed record SelfUpdateCheckResult(
    bool UpdateAvailable,
    GitHubRelease? Release,
    GitHubAsset? Asset,
    SelfUpdatePackageKind PackageKind);

public sealed class AppSelfUpdateService : GitHubClientBase
{
    private readonly string _updatesDir;
    private readonly IAppLogger _logger;
    private readonly bool _isWin7Edition;
    private readonly SemaphoreSlim _updateLock = new(1, 1);

    public string CurrentVersion { get; }

    public AppSelfUpdateService(
        string appDataDirectory,
        ISettingsStore settings,
        bool isWin7Edition,
        string? currentVersion = null,
        IAppLogger? logger = null,
        HttpClient? httpClient = null)
        : base(
            AppMetadata.RepoOwner,
            AppMetadata.RepoName,
            "BypassSelfRepoUrl",
            Path.Combine(appDataDirectory, "self-update", "latest-release.json"),
            settings,
            logger ?? new FileAppLogger(),
            httpClient)
    {
        _isWin7Edition = isWin7Edition;
        CurrentVersion = string.IsNullOrWhiteSpace(currentVersion) ? AppMetadata.CurrentVersion : currentVersion!;
        _logger = logger ?? new FileAppLogger();
        _updatesDir = Path.Combine(appDataDirectory, "self-update");
        Directory.CreateDirectory(_updatesDir);
    }

    public static bool IsFolderInstall(string? executablePath, bool isWin7Edition)
    {
        if (isWin7Edition || string.IsNullOrWhiteSpace(executablePath))
            return false;

        var dir = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrWhiteSpace(dir))
            return false;

        // In MAUI folder publish, Bypass.dll always resides alongside Bypass.exe.
        // In single-file publish, Bypass.dll is bundled inside the executable.
        return File.Exists(Path.Combine(dir, "Bypass.dll"));
    }

    public static string? GetCurrentExecutablePath()
    {
#if !NET472
        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
            return Environment.ProcessPath;
#endif
        try
        {
            return Process.GetCurrentProcess().MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    public (GitHubAsset? Asset, SelfUpdatePackageKind Kind) SelectSelfUpdateAsset(GitHubRelease release, bool isFolderInstall)
    {
        if (release.Assets.Count == 0)
            return (null, SelfUpdatePackageKind.SingleFileExe);

        if (_isWin7Edition)
        {
            var win7 = release.Assets.FirstOrDefault(a =>
                           a.Name.Equals("Bypass-Win7.exe", StringComparison.OrdinalIgnoreCase))
                       ?? release.Assets.FirstOrDefault(a =>
                           a.Name.IndexOf("win7", StringComparison.OrdinalIgnoreCase) >= 0
                           && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            return (win7, SelfUpdatePackageKind.SingleFileExe);
        }

        if (isFolderInstall)
        {
            var zip = release.Assets.FirstOrDefault(a =>
                          a.Name.Equals("Bypass-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                      ?? release.Assets.FirstOrDefault(a =>
                          a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                          && a.Name.IndexOf("win", StringComparison.OrdinalIgnoreCase) >= 0);

            if (zip is not null)
                return (zip, SelfUpdatePackageKind.FolderArchiveZip);
        }

        var singleExe = release.Assets.FirstOrDefault(a =>
                            a.Name.Equals("Bypass.exe", StringComparison.OrdinalIgnoreCase))
                        ?? release.Assets.FirstOrDefault(a =>
                            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            && a.Name.IndexOf("win7", StringComparison.OrdinalIgnoreCase) < 0);

        return (singleExe, SelfUpdatePackageKind.SingleFileExe);
    }

    public async Task<SelfUpdateCheckResult> CheckForUpdateAsync(string? currentExePath = null, CancellationToken ct = default)
    {
        var release = await GetLatestReleaseAsync(includeReleasesListFallback: false, ct, allowCacheFallback: false).ConfigureAwait(false);
        if (release is null || !AppVersionComparer.IsNewerVersion(CurrentVersion, release.TagName))
            return new SelfUpdateCheckResult(false, release, null, SelfUpdatePackageKind.SingleFileExe);

        var exePath = currentExePath ?? GetCurrentExecutablePath();
        var isFolder = IsFolderInstall(exePath, _isWin7Edition);
        var (asset, kind) = SelectSelfUpdateAsset(release, isFolder);

        return new SelfUpdateCheckResult(asset is not null, release, asset, kind);
    }

    public async Task<StagedSelfUpdate> DownloadAndStageUpdateAsync(
        GitHubRelease release,
        GitHubAsset asset,
        SelfUpdatePackageKind kind,
        string targetExePath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(targetExePath))
            throw new InvalidOperationException("Не удалось определить путь к текущему исполняемому файлу.");

        await _updateLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_updatesDir);
            var downloadedPath = Path.Combine(_updatesDir, Path.GetFileName(asset.Name));
            await DownloadFileAsync(asset.BrowserDownloadUrl, downloadedPath, asset.Size, progress, ct).ConfigureAwait(false);

            var targetDir = Path.GetDirectoryName(targetExePath)
                ?? throw new InvalidOperationException("Некорректный каталог приложения.");

            if (kind == SelfUpdatePackageKind.SingleFileExe)
            {
                ValidatePeExecutable(downloadedPath);
                return new StagedSelfUpdate(release.TagName, kind, downloadedPath, targetExePath, targetDir);
            }

            var extractDir = Path.Combine(_updatesDir, "extracted");
            SafeDeleteDirectory(extractDir);
            ExtractZipSafely(downloadedPath, extractDir);

            var subDirs = Directory.GetDirectories(extractDir);
            var topFiles = Directory.GetFiles(extractDir);
            var sourceDir = (subDirs.Length == 1 && topFiles.Length == 0) ? subDirs[0] : extractDir;

            var extractedExe = Path.Combine(sourceDir, Path.GetFileName(targetExePath));
            if (!File.Exists(extractedExe))
                extractedExe = Path.Combine(sourceDir, "Bypass.exe");

            if (!File.Exists(extractedExe))
                throw new InvalidDataException("В архиве обновления не найден исполняемый файл Bypass.exe.");

            ValidatePeExecutable(extractedExe);
            return new StagedSelfUpdate(release.TagName, kind, sourceDir, targetExePath, targetDir);
        }
        finally
        {
            _updateLock.Release();
        }
    }

    public void CleanupStaleArtifacts()
    {
        if (!Directory.Exists(_updatesDir))
            return;

        try
        {
            foreach (var file in Directory.GetFiles(_updatesDir))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("latest-release.json", StringComparison.OrdinalIgnoreCase))
                    continue;

                try { File.Delete(file); } catch { }
            }

            var extracted = Path.Combine(_updatesDir, "extracted");
            SafeDeleteDirectory(extracted);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public string PrepareAndLaunchUpdater(StagedSelfUpdate staged, int currentProcessId, bool launch = true)
    {
        var scriptPath = Path.Combine(_updatesDir, $"apply-update-{Guid.NewGuid():N}.cmd");
        var script = BuildUpdaterBatchScript(staged, currentProcessId, scriptPath);
        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        if (launch)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{scriptPath}\"\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }

        return scriptPath;
    }

    public static string BuildUpdaterBatchScript(StagedSelfUpdate staged, int currentProcessId, string scriptSelfPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine("set \"PID_WAIT=" + currentProcessId + "\"");
        sb.AppendLine("set /a TRIES=0");
        sb.AppendLine(":waitloop");
        sb.AppendLine("tasklist /FI \"PID eq %PID_WAIT%\" 2>nul | find \"%PID_WAIT%\" >nul");
        sb.AppendLine("if errorlevel 1 goto apply");
        sb.AppendLine("set /a TRIES+=1");
        sb.AppendLine("if %TRIES% GEQ 40 goto apply");
        sb.AppendLine("ping -n 2 127.0.0.1 >nul");
        sb.AppendLine("goto waitloop");
        sb.AppendLine(":apply");
        sb.AppendLine("ping -n 2 127.0.0.1 >nul");

        if (staged.PackageKind == SelfUpdatePackageKind.SingleFileExe)
        {
            sb.AppendLine("set /a COPY_TRIES=0");
            sb.AppendLine(":copyloop");
            sb.AppendLine($"copy /Y \"{staged.StagedPath}\" \"{staged.TargetExePath}\" >nul 2>&1");
            sb.AppendLine("if not errorlevel 1 goto launch");
            sb.AppendLine("set /a COPY_TRIES+=1");
            sb.AppendLine("if %COPY_TRIES% GEQ 10 goto cleanup");
            sb.AppendLine("ping -n 2 127.0.0.1 >nul");
            sb.AppendLine("goto copyloop");
        }
        else
        {
            sb.AppendLine($"robocopy \"{staged.StagedPath}\" \"{staged.TargetDirectory}\" /E /IS /IT /R:5 /W:1 >nul 2>&1");
            sb.AppendLine("if %ERRORLEVEL% GEQ 8 goto cleanup");
        }

        sb.AppendLine(":launch");
        sb.AppendLine($"start \"\" \"{staged.TargetExePath}\"");
        sb.AppendLine(":cleanup");
        if (staged.PackageKind == SelfUpdatePackageKind.SingleFileExe)
            sb.AppendLine($"del /F /Q \"{staged.StagedPath}\" >nul 2>&1");
        else
            sb.AppendLine($"rmdir /S /Q \"{staged.StagedPath}\" >nul 2>&1");

        sb.AppendLine($"del /F /Q \"{scriptSelfPath}\" >nul 2>&1");
        return sb.ToString();
    }

    internal static void ValidatePeExecutable(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Файл обновления не найден.", filePath);

        var info = new FileInfo(filePath);
        if (info.Length < 1024)
            throw new InvalidDataException("Файл обновления повреждён или слишком мал.");

        using var stream = File.OpenRead(filePath);
        var header = new byte[2];
        if (stream.Read(header, 0, 2) != 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
            throw new InvalidDataException("Скачанный файл не является корректным исполняемым файлом Windows.");
    }

    private static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        var fullDestRoot = Path.GetFullPath(destinationDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var destPath = Path.GetFullPath(Path.Combine(destinationDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!destPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Небезопасный путь в архиве: {entry.FullName}");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destPath);
                continue;
            }

            var parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);

            entry.ExtractToFile(destPath, overwrite: true);
        }
    }

    private static void SafeDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        try { Directory.Delete(path, recursive: true); } catch { }
    }

    public override void Dispose()
    {
        _updateLock.Dispose();
        base.Dispose();
    }
}
