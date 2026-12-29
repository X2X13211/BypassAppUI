namespace AntigravityBypassUI.Core.Models;

public sealed record ZapretStrategy(string DisplayName, string FilePath);

public sealed class ZapretInstalledInfo
{
    public string TagName { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public string InstallDirectory { get; set; } = string.Empty;
    public DateTimeOffset DownloadedAt { get; set; }
}

public sealed record ZapretFolderLoadResult(bool Success, string Message);

public sealed record ZapretConnectivityResult(bool YouTubeOk, bool DiscordOk);

public sealed record ZapretAutoSelectionResult(ZapretStrategy? BestStrategy, long BestMs);
