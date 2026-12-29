using System.IO.Compression;
using System.Security.Cryptography;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Core.Services;

public sealed class ZapretPackageInstaller
{
    private readonly string _zapretRootDir;
    private readonly string _managedCurrentDir;
    private readonly string _metadataPath;
    private readonly IWinDivertDriverController _driverController;
    private readonly IAppLogger _logger;

    public ZapretPackageInstaller(
        string zapretRootDir,
        string managedCurrentDir,
        string metadataPath,
        IWinDivertDriverController driverController,
        IAppLogger logger)
    {
        _zapretRootDir = zapretRootDir;
        _managedCurrentDir = managedCurrentDir;
        _metadataPath = metadataPath;
        _driverController = driverController;
        _logger = logger;
    }

    public ZapretInstalledInfo? GetValidInstalledInfo()
    {
        if (!File.Exists(_metadataPath))
            return null;

        try
        {
            var json = File.ReadAllText(_metadataPath);
            var info = JsonCodec.DeserializeZapretInstalled(json);
            if (info is null || string.IsNullOrWhiteSpace(info.InstallDirectory))
                return null;

            return IsInstallationComplete(info.InstallDirectory) ? info : null;
        }
        catch (Exception ex)
        {
            _logger.Warn(nameof(ZapretPackageInstaller), $"Не удалось прочитать installed.json: {ex.Message}");
            return null;
        }
    }

    public static bool IsInstallationComplete(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return false;

        var hasStrategies = ZapretStrategyParser.ScanStrategies(directory).Count > 0;
        var hasWinws = ZapretStrategyParser.FindWinwsExecutable(directory) is not null;
        return hasStrategies && hasWinws;
    }

    public async Task<ZapretInstalledInfo> InstallFromZipAsync(
        string zipPath,
        GitHubRelease release,
        GitHubAsset asset,
        CancellationToken ct = default)
    {
        var extractTemp = Path.Combine(_zapretRootDir, "extract_tmp");
        var backupDir = Path.Combine(_zapretRootDir, "backup_tmp");

        try
        {
            SafeDeleteDirectory(extractTemp);
            ExtractZipSafely(zipPath, extractTemp);

            var subDirs = Directory.GetDirectories(extractTemp);
            var topFiles = Directory.GetFiles(extractTemp);
            var sourceDir = (subDirs.Length == 1 && topFiles.Length == 0) ? subDirs[0] : extractTemp;

            if (!IsInstallationComplete(sourceDir))
                throw new InvalidDataException("Архив Zapret повреждён или не содержит стратегий и winws2.exe.");

            // Always stop winws processes AND unload WinDivert kernel driver before touching current\.
            _driverController.StopZapretAndDrivers(
                killAllSystemWinws: true,
                managedRootDir: _zapretRootDir,
                activeConfigDir: _managedCurrentDir);

            InstallStagedDirectory(sourceDir, backupDir);

            var info = new ZapretInstalledInfo
            {
                TagName = release.TagName,
                AssetName = asset.Name,
                InstallDirectory = _managedCurrentDir,
                DownloadedAt = DateTimeOffset.Now
            };

            await FrameworkExtensions.WriteAllTextAsync(
                _metadataPath,
                JsonCodec.SerializeZapretInstalled(info),
                ct).ConfigureAwait(false);

            return info;
        }
        finally
        {
            SafeDeleteDirectory(extractTemp);
            SafeDeleteDirectory(backupDir);
        }
    }

    private void InstallStagedDirectory(string sourceDir, string backupDir)
    {
        if (!Directory.Exists(_managedCurrentDir))
        {
            Directory.Move(sourceDir, _managedCurrentDir);
            return;
        }

        SafeDeleteDirectory(backupDir);

        var movedExistingToBackup = false;
        try
        {
            // Atomic move fails BEFORE deleting any strategies if WinDivert64.sys is locked.
            Directory.Move(_managedCurrentDir, backupDir);
            movedExistingToBackup = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warn(nameof(ZapretPackageInstaller), $"Не удалось переместить current в backup ({ex.Message}), пробую безопасную замену.");
        }

        if (movedExistingToBackup)
        {
            try
            {
                Directory.Move(sourceDir, _managedCurrentDir);
                return;
            }
            catch
            {
                try
                {
                    if (!Directory.Exists(_managedCurrentDir) && Directory.Exists(backupDir))
                        Directory.Move(backupDir, _managedCurrentDir);
                }
                catch { }
                throw;
            }
        }

        // Fallback when WinDivert64.sys (or another driver file) is still held by OS kernel.
        EnsureLockedDriverFilesCompatible(sourceDir, _managedCurrentDir);
        SyncDirectoryInPlace(sourceDir, _managedCurrentDir);
    }

    private void EnsureLockedDriverFilesCompatible(string sourceDir, string targetDir)
    {
        foreach (var existingFile in Directory.GetFiles(targetDir, "*", SearchOption.AllDirectories))
        {
            if (!IsFileLocked(existingFile))
                continue;

            var rel = GetRelativePath(targetDir, existingFile);
            var incomingFile = Path.Combine(sourceDir, rel);
            var isDriver = Path.GetFileName(existingFile).StartsWith("WinDivert", StringComparison.OrdinalIgnoreCase)
                && existingFile.EndsWith(".sys", StringComparison.OrdinalIgnoreCase);

            if (isDriver && File.Exists(incomingFile) && FilesHaveSameSha256(existingFile, incomingFile))
            {
                _logger.Info(nameof(ZapretPackageInstaller), $"Файл {rel} занят ядром, но совпадает по SHA-256 с новой версией — оставляем текущий.");
                continue;
            }

            var driverHint = _driverController.IsDriverRunning()
                ? "Служба драйвера WinDivert всё ещё активна. Остановите сторонний обход/VPN или перезагрузите ПК."
                : "Занятый файл используется другим процессом.";

            throw new IOException($"Не удалось обновить {rel}: файл заблокирован системой. {driverHint}");
        }
    }

    private static void SyncDirectoryInPlace(string sourceDir, string targetDir)
    {
        var expectedRelativeFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sourceFile in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = GetRelativePath(sourceDir, sourceFile);
            expectedRelativeFiles.Add(rel);

            var destFile = Path.Combine(targetDir, rel);
            var destParent = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrWhiteSpace(destParent))
                Directory.CreateDirectory(destParent);

            if (File.Exists(destFile) && IsFileLocked(destFile))
            {
                // Already verified compatible in EnsureLockedDriverFilesCompatible.
                continue;
            }

            File.Copy(sourceFile, destFile, overwrite: true);
        }

        // Remove stale unlocked files that are no longer in the release.
        foreach (var existingFile in Directory.GetFiles(targetDir, "*", SearchOption.AllDirectories))
        {
            var rel = GetRelativePath(targetDir, existingFile);
            if (expectedRelativeFiles.Contains(rel))
                continue;

            try
            {
                File.Delete(existingFile);
            }
            catch
            {
                // Ignore if stale file cannot be deleted.
            }
        }
    }

    private static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        var fullDestRoot = Path.GetFullPath(destinationDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var normalizedName = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            var destPath = Path.GetFullPath(Path.Combine(destinationDir, normalizedName));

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

    private static bool IsFileLocked(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }
        catch
        {
            // Ignore attribute errors; proceed to lock check.
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool FilesHaveSameSha256(string firstPath, string secondPath)
    {
        try
        {
            using var sha = SHA256.Create();
            using var s1 = File.OpenRead(firstPath);
            using var s2 = File.OpenRead(secondPath);
            var h1 = sha.ComputeHash(s1);
            var h2 = sha.ComputeHash(s2);
            return h1.SequenceEqual(h2);
        }
        catch
        {
            return false;
        }
    }

    private static string GetRelativePath(string rootDir, string fullPath)
    {
        var normalizedRoot = Path.GetFullPath(rootDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normalizedFile = Path.GetFullPath(fullPath);

        return normalizedFile.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            ? normalizedFile.Substring(normalizedRoot.Length)
            : Path.GetFileName(fullPath);
    }

    private static void SafeDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        try { Directory.Delete(path, recursive: true); } catch { }
    }
}
