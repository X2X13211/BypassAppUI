using System.Text.Json;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Models;

namespace AntigravityBypassUI.Core.Compatibility;

public static class JsonCodec
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static GitHubRelease? DeserializeGitHubRelease(string json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<GitHubRelease>(json, Options);

    public static List<GitHubRelease>? DeserializeGitHubReleases(string json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<List<GitHubRelease>>(json, Options);

    public static string SerializeGitHubRelease(GitHubRelease release) =>
        JsonSerializer.Serialize(release, Options);

    public static InstalledBinaryInfo? DeserializeInstalledBinary(string json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<InstalledBinaryInfo>(json, Options);

    public static string SerializeInstalledBinary(InstalledBinaryInfo info) =>
        JsonSerializer.Serialize(info, Options);

    public static ZapretInstalledInfo? DeserializeZapretInstalled(string json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ZapretInstalledInfo>(json, Options);

    public static string SerializeZapretInstalled(ZapretInstalledInfo info) =>
        JsonSerializer.Serialize(info, Options);

    public static Dictionary<string, string> DeserializeStringMap(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, Options);
        return parsed is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
    }

    public static string SerializeStringMap(IDictionary<string, string> map) =>
        JsonSerializer.Serialize(map, Options);
}
