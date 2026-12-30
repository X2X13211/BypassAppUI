using System.IO.Compression;

namespace AntigravityBypassUI.Core.Services;

public static class ZipArchiveExtractor
{
    public static void ExtractSafely(string zipPath, string destinationDir)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        ExtractArchiveEntries(archive, destinationDir);
    }

    public static void ExtractSafely(Stream zipStream, string destinationDir)
    {
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        ExtractArchiveEntries(archive, destinationDir);
    }

    private static void ExtractArchiveEntries(ZipArchive archive, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        var fullDestRoot = Path.GetFullPath(destinationDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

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
}
