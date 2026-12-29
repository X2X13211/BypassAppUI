using System.IO.Compression;
using System.Net.Http;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Core.Services;

public sealed class GitHubReleaseService : GitHubClientBase
{
    private const string DefaultOwner = "vezlin1";
    private const string DefaultRepo = "antigravity-bypass-russia";

    private readonly string _binDirectory;
    private readonly string _metadataPath;
    private readonly SemaphoreSlim _downloadLock = new(1, 1);

    public GitHubReleaseService(
        string appDataDirectory,
        ISettingsStore settings,
        IAppLogger? logger = null,
        HttpClient? httpClient = null)
        : base(
            DefaultOwner,
            DefaultRepo,
            "AntigravityRepoUrl",
            Path.Combine(appDataDirectory, "bin", "latest-release.json"),
            settings,
            logger ?? new FileAppLogger(),
            httpClient)
    {
        _binDirectory = Path.Combine(appDataDirectory, "bin");
        _metadataPath = Path.Combine(_binDirectory, "installed.json");
        Directory.CreateDirectory(_binDirectory);
    }

    public string CurrentPlatformLabel => ReleaseAssetSelector.GetCurrentPlatformLabel();

    public Task<GitHubRelease?> GetLatestReleaseAsync(CancellationToken ct = default) =>
        base.GetLatestReleaseAsync(includeReleasesListFallback: true, ct);

    public GitHubAsset? SelectAssetForCurrentOs(GitHubRelease release) =>
        ReleaseAssetSelector.SelectForCurrentOs(release);

    public InstalledBinaryInfo? GetInstalledBinary()
    {
        if (!File.Exists(_metadataPath))
            return null;

        try
        {
            var json = File.ReadAllText(_metadataPath);
            var info = JsonCodec.DeserializeInstalledBinary(json);
            if (info is null || string.IsNullOrWhiteSpace(info.ExecutablePath) || !File.Exists(info.ExecutablePath))
                return null;

            return new FileInfo(info.ExecutablePath).Length > 0 ? info : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<InstalledBinaryInfo> DownloadAndPrepareAssetAsync(
        GitHubRelease release,
        GitHubAsset asset,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        await _downloadLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_binDirectory);

            var targetFile = Path.Combine(_binDirectory, Path.GetFileName(asset.Name));
            await DownloadFileAsync(asset.BrowserDownloadUrl, targetFile, asset.Size, progress, ct).ConfigureAwait(false);

            var executablePath = ResolveExecutablePath(targetFile);
            if (!File.Exists(executablePath) || new FileInfo(executablePath).Length == 0)
                throw new InvalidDataException("Скачанный бинарный файл пустой или повреждён.");

            if (!PlatformCompat.IsWindows())
                EnsureUnixExecutable(executablePath);

            var info = new InstalledBinaryInfo
            {
                TagName = release.TagName,
                AssetName = asset.Name,
                ExecutablePath = executablePath,
                DownloadedAt = DateTimeOffset.Now
            };

            await FrameworkExtensions.WriteAllTextAsync(
                _metadataPath,
                JsonCodec.SerializeInstalledBinary(info),
                ct).ConfigureAwait(false);

            return info;
        }
        finally
        {
            _downloadLock.Release();
        }
    }

    private string ResolveExecutablePath(string downloadedFile)
    {
        if (!downloadedFile.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return downloadedFile;

        var extractDir = Path.Combine(_binDirectory, "extracted");
        if (Directory.Exists(extractDir))
            Directory.Delete(extractDir, recursive: true);

        Directory.CreateDirectory(extractDir);
        var fullExtractRoot = Path.GetFullPath(extractDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        using (var archive = ZipFile.OpenRead(downloadedFile))
        {
            foreach (var entry in archive.Entries)
            {
                var destPath = Path.GetFullPath(Path.Combine(extractDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                if (!destPath.StartsWith(fullExtractRoot, StringComparison.OrdinalIgnoreCase))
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

        if (PlatformCompat.IsWindows())
        {
            var exe = Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (exe is not null)
                return exe;
        }

        return Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories).FirstOrDefault() ?? downloadedFile;
    }

    private static void EnsureUnixExecutable(string path)
    {
#if !NET472
        if (PlatformCompat.IsWindows() || !File.Exists(path))
            return;

        try
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute);
        }
        catch
        {
            // Ignore on unsupported filesystems.
        }
#endif
    }

    public override void Dispose()
    {
        _downloadLock.Dispose();
        base.Dispose();
    }
}
