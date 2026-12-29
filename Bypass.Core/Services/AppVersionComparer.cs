namespace AntigravityBypassUI.Core.Services;

public static class AppVersionComparer
{
    public static bool IsNewerVersion(string? currentVersion, string? remoteTag)
    {
        if (!TryParseSemVer(currentVersion, out var currentParts, out var currentIsPrerelease))
            return false;

        if (!TryParseSemVer(remoteTag, out var remoteParts, out var remoteIsPrerelease))
            return false;

        var cmp = currentParts.CompareTo(remoteParts);
        if (cmp != 0)
            return remoteParts > currentParts;

        // Stable release (e.g. 2.0.0) is newer than pre-release (e.g. 2.0.0-rc1).
        return currentIsPrerelease && !remoteIsPrerelease;
    }

    public static string NormalizeDisplayVersion(string? versionOrTag)
    {
        if (string.IsNullOrWhiteSpace(versionOrTag))
            return "—";

        var trimmed = versionOrTag!.Trim();
        return trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? trimmed : $"v{trimmed}";
    }

    internal static bool TryParseSemVer(string? raw, out Version version, out bool isPrerelease)
    {
        version = new Version(0, 0, 0, 0);
        isPrerelease = false;

        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var text = raw!.Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            text = text.Substring(1);

        var plusIdx = text.IndexOf('+');
        if (plusIdx >= 0)
            text = text.Substring(0, plusIdx);

        var dashIdx = text.IndexOf('-');
        if (dashIdx >= 0)
        {
            isPrerelease = dashIdx < text.Length - 1;
            text = text.Substring(0, dashIdx);
        }

        var parts = text.Split('.');
        if (parts.Length < 1 || parts.Length > 4)
            return false;

        var nums = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out var n) || n < 0)
                return false;
            nums[i] = n;
        }

        version = new Version(nums[0], nums[1], nums[2], nums[3]);
        return true;
    }
}
