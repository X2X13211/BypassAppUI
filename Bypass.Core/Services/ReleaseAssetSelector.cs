using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Core.Services;

public static class ReleaseAssetSelector
{
    public static GitHubAsset? SelectForCurrentOs(GitHubRelease release)
    {
        if (release.Assets.Count == 0)
            return null;

        var archAliases = GetArchAliases(PlatformCompat.GetArchitectureToken());

        if (PlatformCompat.IsWindows())
        {
            return release.Assets
                .OrderByDescending(a => ScoreWindowsAsset(a.Name, archAliases))
                .FirstOrDefault(a => ScoreWindowsAsset(a.Name, archAliases) > 0);
        }

        if (PlatformCompat.IsMacOS() || PlatformCompat.IsMacCatalyst())
        {
            return release.Assets
                .OrderByDescending(a => ScoreMacAsset(a.Name, archAliases))
                .FirstOrDefault(a => ScoreMacAsset(a.Name, archAliases) > 0);
        }

        return release.Assets
            .OrderByDescending(a => ScoreLinuxAsset(a.Name, archAliases))
            .FirstOrDefault(a => ScoreLinuxAsset(a.Name, archAliases) > 0);
    }

    public static GitHubAsset? SelectZipAsset(GitHubRelease release) =>
        release.Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    public static string GetCurrentPlatformLabel() =>
        $"{GetOsName()} • {PlatformCompat.GetArchitectureLabel()}";

    internal static string[] GetArchAliases(string arch) => arch.ToLowerInvariant() switch
    {
        "x64" => new[] { "x64", "amd64", "x86_64" },
        "arm64" => new[] { "arm64", "aarch64" },
        "x86" => new[] { "x86", "i386", "32" },
        _ => new[] { arch.ToLowerInvariant() }
    };

    internal static int ScoreWindowsAsset(string fileName, string[] archAliases)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".dmg") || lower.EndsWith(".tar.gz") || lower.Contains("macos") || lower.Contains("darwin") || lower.Contains("linux"))
            return 0;

        var score = 0;
        if (lower.EndsWith(".exe")) score += 100;
        else if (lower.EndsWith(".zip")) score += 40;
        else return 0;

        if (lower.Contains("win") || lower.Contains("windows")) score += 50;
        if (archAliases.Any(lower.Contains)) score += 20;
        return score;
    }

    internal static int ScoreMacAsset(string fileName, string[] archAliases)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".exe") || lower.Contains("win") || lower.Contains("linux"))
            return 0;

        var score = 0;
        if (lower.Contains("mac") || lower.Contains("darwin") || lower.Contains("apple")) score += 80;
        if (lower.EndsWith(".zip") || lower.EndsWith(".tar.gz") || !lower.Contains('.')) score += 40;
        if (lower.EndsWith(".dmg")) score += 30;
        if (archAliases.Any(lower.Contains)) score += 20;
        return score;
    }

    internal static int ScoreLinuxAsset(string fileName, string[] archAliases)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".exe") || lower.EndsWith(".dmg") || lower.Contains("win") || lower.Contains("mac"))
            return 0;

        var score = 0;
        if (lower.Contains("linux")) score += 80;
        if (lower.EndsWith(".tar.gz") || lower.EndsWith(".appimage") || !lower.Contains('.')) score += 40;
        if (archAliases.Any(lower.Contains)) score += 20;
        return score;
    }

    private static string GetOsName()
    {
        if (PlatformCompat.IsWindows()) return "Windows";
        if (PlatformCompat.IsMacOS() || PlatformCompat.IsMacCatalyst()) return "macOS";
        if (PlatformCompat.IsLinux()) return "Linux";
        return "Unknown OS";
    }
}
