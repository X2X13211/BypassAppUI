using System.Text.Json.Serialization;

namespace AntigravityBypassUI.Models;

public sealed class GitHubRelease
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("published_at")]
    public DateTimeOffset PublishedAt { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAsset> Assets { get; set; } = [];
}

public sealed class GitHubAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("content_type")]
    public string ContentType { get; set; } = string.Empty;
}

public sealed class InstalledBinaryInfo
{
    public string TagName { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public DateTimeOffset DownloadedAt { get; set; }
}

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double Percentage => TotalBytes is > 0
        ? Math.Max(0.0, Math.Min(1.0, (double)BytesReceived / TotalBytes.Value))
        : 0.0;
}
