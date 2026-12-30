using System.IO.Compression;
using System.Text;
using AntigravityBypassUI.Core.Services;

namespace Bypass.Tests;

public sealed class PayloadRuntimeExtractorTests
{
    [Fact]
    public void PrepareRuntimeDirectory_ExtractsOnceReusesReadyCacheAndCleansOldVersions()
    {
        using var temp = new TempDirectoryScope();
        var runtimeRoot = temp.SubPath("runtime");
        var staleDir = Path.Combine(runtimeRoot, "2.0.0-oldhash");
        Directory.CreateDirectory(staleDir);
        File.WriteAllText(Path.Combine(staleDir, "stale.txt"), "old");

        var payloadBytes = BuildPayloadZip(
            ("Bypass.exe", "MZ-exe"),
            ("Bypass.dll", "managed"),
            ("Microsoft.ui.xaml.dll", "winui"),
            ("resources.pri", "pri"),
            ("sub/extra.txt", "content"));

        var openCount = 0;
        var extractor = new PayloadRuntimeExtractor(runtimeRoot, new NullAppLogger());

        var firstDir = extractor.PrepareRuntimeDirectory("2.0.2", () =>
        {
            openCount++;
            return new MemoryStream(payloadBytes, writable: false);
        });

        Assert.Equal(1, openCount);
        Assert.True(extractor.IsRuntimeReady(firstDir));
        Assert.True(File.Exists(Path.Combine(firstDir, "Microsoft.ui.xaml.dll")));
        Assert.True(File.Exists(Path.Combine(firstDir, "sub", "extra.txt")));
        Assert.False(Directory.Exists(staleDir));

        // Second launch with same payload hits ready cache without corrupting or re-staging.
        var markerPath = Path.Combine(firstDir, PayloadRuntimeExtractor.ReadyMarkerFileName);
        var sentinelPath = Path.Combine(firstDir, "Bypass.exe");
        File.WriteAllText(sentinelPath, "cached-exe");

        var secondDir = extractor.PrepareRuntimeDirectory("2.0.2", () => new MemoryStream(payloadBytes, writable: false));
        Assert.Equal(firstDir, secondDir);
        Assert.True(File.Exists(markerPath));
        Assert.Equal("cached-exe", File.ReadAllText(sentinelPath));
    }

    [Fact]
    public void PrepareRuntimeDirectory_WhenRequiredFilesMissing_ThrowsAndLeavesNoReadyDir()
    {
        using var temp = new TempDirectoryScope();
        var runtimeRoot = temp.SubPath("runtime");
        var payloadBytes = BuildPayloadZip(("Bypass.exe", "MZ-exe"));

        var extractor = new PayloadRuntimeExtractor(runtimeRoot, new NullAppLogger());
        Assert.Throws<InvalidDataException>(() =>
            extractor.PrepareRuntimeDirectory("2.0.2", () => new MemoryStream(payloadBytes, writable: false)));

        Assert.Empty(Directory.GetDirectories(runtimeRoot));
    }

    [Fact]
    public void ZipArchiveExtractor_RejectsPathTraversalEntries()
    {
        using var temp = new TempDirectoryScope();
        var unsafeZip = BuildPayloadZip(("../../evil.dll", "bad"));
        using var ms = new MemoryStream(unsafeZip, writable: false);

        Assert.Throws<InvalidDataException>(() => ZipArchiveExtractor.ExtractSafely(ms, temp.SubPath("out")));
    }

    private static byte[] BuildPayloadZip(params (string EntryPath, string Content)[] files)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entryPath, content) in files)
            {
                var entry = archive.CreateEntry(entryPath);
                using var s = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                s.Write(bytes, 0, bytes.Length);
            }
        }

        return ms.ToArray();
    }
}
