using System.Text.RegularExpressions;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Core.Models;

namespace AntigravityBypassUI.Core.Services;

public static class ZapretStrategyParser
{
    private static readonly string[] RequiredUserLists =
    [
        "list-general-user.txt",
        "list-exclude-user.txt",
        "ipset-exclude-user.txt"
    ];

    private static readonly Regex MultiSpaceRegex = new(@"\s{2,}", RegexOptions.Compiled);

    public static IReadOnlyList<ZapretStrategy> ScanStrategies(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return Array.Empty<ZapretStrategy>();

        return Directory.GetFiles(directory, "general*.bat", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f.Length)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(file => new ZapretStrategy(Path.GetFileNameWithoutExtension(file), file))
            .ToArray();
    }

    public static string? FindWinwsExecutable(string rootDir)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            return null;

        var binDir = Path.Combine(rootDir, "bin");
        var winws2 = Path.Combine(binDir, "winws2.exe");
        if (File.Exists(winws2))
            return winws2;

        var winws1 = Path.Combine(binDir, "winws.exe");
        if (File.Exists(winws1))
            return winws1;

        return Directory.GetFiles(rootDir, "winws*.exe", SearchOption.AllDirectories)
            .OrderByDescending(f => f.EndsWith("winws2.exe", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
    }

    public static void EnsureUserListFilesExist(string rootDir)
    {
        var listsDir = Path.Combine(rootDir, "lists");
        if (!Directory.Exists(listsDir))
            return;

        foreach (var fileName in RequiredUserLists)
        {
            var fullPath = Path.Combine(listsDir, fileName);
            if (!File.Exists(fullPath))
            {
                try { File.WriteAllText(fullPath, string.Empty); } catch { }
            }
        }
    }

    public static string ExtractWinwsArguments(string batPath, string rootDir)
    {
        var rawLines = File.ReadAllLines(batPath);
        var joinedLines = new List<string>();
        var current = string.Empty;
        var continuing = false;

        foreach (var raw in rawLines)
        {
            var trimmed = raw.Trim();
            if (continuing && string.IsNullOrEmpty(trimmed))
                continue;

            if (trimmed.EndsWith("^", StringComparison.Ordinal))
            {
                current += trimmed.Substring(0, trimmed.Length - 1).Trim() + " ";
                continuing = true;
            }
            else
            {
                current += trimmed;
                if (!string.IsNullOrWhiteSpace(current))
                    joinedLines.Add(current);
                current = string.Empty;
                continuing = false;
            }
        }

        if (!string.IsNullOrWhiteSpace(current))
            joinedLines.Add(current);

        var winwsLine = joinedLines.FirstOrDefault(l =>
            (l.Contains("winws2.exe", StringComparison.OrdinalIgnoreCase)
             || l.Contains("winws.exe", StringComparison.OrdinalIgnoreCase))
            && !l.TrimStart().StartsWith("rem ", StringComparison.OrdinalIgnoreCase)
            && !l.TrimStart().StartsWith("::", StringComparison.Ordinal));

        if (string.IsNullOrWhiteSpace(winwsLine))
            return string.Empty;

        var exeToken = winwsLine!.Contains("winws2.exe", StringComparison.OrdinalIgnoreCase)
            ? "winws2.exe"
            : "winws.exe";

        var idx = winwsLine.IndexOf(exeToken, StringComparison.OrdinalIgnoreCase);
        var args = winwsLine.Substring(idx + exeToken.Length).Trim();
        if (args.StartsWith("\"", StringComparison.Ordinal))
            args = args.Substring(1).TrimStart();

        var binDir = Path.Combine(rootDir, "bin") + Path.DirectorySeparatorChar;
        var listsDir = Path.Combine(rootDir, "lists") + Path.DirectorySeparatorChar;
        var luaDir = Path.Combine(rootDir, "lua") + Path.DirectorySeparatorChar;
        var rootPrefix = rootDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        args = args
            .Replace("%BIN%", binDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%LISTS%", listsDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%LUA%", luaDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilter%", "12", StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilterTCP%", "12", StringComparison.OrdinalIgnoreCase)
            .Replace("%GameFilterUDP%", "12", StringComparison.OrdinalIgnoreCase)
            .Replace("%YoutubeWSOptions%", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("%YoutubeWSProfile%", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("%~dp0", rootPrefix, StringComparison.OrdinalIgnoreCase);

        return MultiSpaceRegex.Replace(args, " ").Trim();
    }
}
