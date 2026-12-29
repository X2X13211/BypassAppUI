#if !NET472
using System.Text.Json.Serialization;
#endif

namespace AntigravityBypassUI.Models;

public sealed class GitHubRelease
{
#if !NET472
    [JsonPropertyName("tag_name")]
#endif
    public string TagName { get; set; } = string.Empty;

#if !NET472
    [JsonPropertyName("name")]
#endif
    public string Name { get; set; } = string.Empty;

#if !NET472
    [JsonPropertyName("body")]
#endif
    public string Body { get; set; } = string.Empty;

#if !NET472
    [JsonPropertyName("published_at")]
#endif
    public DateTimeOffset PublishedAt { get; set; }

#if !NET472
    [JsonPropertyName("prerelease")]
#endif
    public bool Prerelease { get; set; }

#if !NET472
    [JsonPropertyName("assets")]
#endif
    public List<GitHubAsset> Assets { get; set; } = [];
}

public sealed class GitHubAsset
{
#if !NET472
    [JsonPropertyName("name")]
#endif
    public string Name { get; set; } = string.Empty;

#if !NET472
    [JsonPropertyName("size")]
#endif
    public long Size { get; set; }

#if !NET472
    [JsonPropertyName("browser_download_url")]
#endif
    public string BrowserDownloadUrl { get; set; } = string.Empty;

#if !NET472
    [JsonPropertyName("content_type")]
#endif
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
