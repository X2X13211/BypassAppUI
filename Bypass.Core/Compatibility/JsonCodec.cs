using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Models;

#if NET472
using System.Collections;
using System.Globalization;
using System.Web.Script.Serialization;
#else
using System.Text.Json;
#endif

namespace AntigravityBypassUI.Core.Compatibility;

public static class JsonCodec
{
#if NET472
    private static JavaScriptSerializer CreateSerializer() => new() { MaxJsonLength = int.MaxValue };

    public static GitHubRelease? DeserializeGitHubRelease(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        var obj = CreateSerializer().DeserializeObject(json) as Dictionary<string, object>;
        return obj is null ? null : MapRelease(obj);
    }

    public static List<GitHubRelease>? DeserializeGitHubReleases(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        var raw = CreateSerializer().DeserializeObject(json);
        if (raw is not IEnumerable list || raw is string)
            return null;

        var result = new List<GitHubRelease>();
        foreach (var item in list)
        {
            if (item is Dictionary<string, object> dict)
                result.Add(MapRelease(dict));
        }

        return result;
    }

    public static string SerializeGitHubRelease(GitHubRelease release)
    {
        var dict = new Dictionary<string, object>
        {
            ["tag_name"] = release.TagName,
            ["name"] = release.Name,
            ["body"] = release.Body,
            ["published_at"] = release.PublishedAt.ToString("o", CultureInfo.InvariantCulture),
            ["prerelease"] = release.Prerelease,
            ["assets"] = release.Assets.Select(a => new Dictionary<string, object>
            {
                ["name"] = a.Name,
                ["size"] = a.Size,
                ["browser_download_url"] = a.BrowserDownloadUrl,
                ["content_type"] = a.ContentType
            }).ToArray()
        };

        return CreateSerializer().Serialize(dict);
    }

    public static InstalledBinaryInfo? DeserializeInstalledBinary(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        var dict = CreateSerializer().DeserializeObject(json) as Dictionary<string, object>;
        if (dict is null)
            return null;

        return new InstalledBinaryInfo
        {
            TagName = GetString(dict, "TagName"),
            AssetName = GetString(dict, "AssetName"),
            ExecutablePath = GetString(dict, "ExecutablePath"),
            DownloadedAt = GetDateTimeOffset(dict, "DownloadedAt")
        };
    }

    public static string SerializeInstalledBinary(InstalledBinaryInfo info) =>
        CreateSerializer().Serialize(new Dictionary<string, object>
        {
            ["TagName"] = info.TagName,
            ["AssetName"] = info.AssetName,
            ["ExecutablePath"] = info.ExecutablePath,
            ["DownloadedAt"] = info.DownloadedAt.ToString("o", CultureInfo.InvariantCulture)
        });

    public static ZapretInstalledInfo? DeserializeZapretInstalled(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        var dict = CreateSerializer().DeserializeObject(json) as Dictionary<string, object>;
        if (dict is null)
            return null;

        return new ZapretInstalledInfo
        {
            TagName = GetString(dict, "TagName"),
            AssetName = GetString(dict, "AssetName"),
            InstallDirectory = GetString(dict, "InstallDirectory"),
            DownloadedAt = GetDateTimeOffset(dict, "DownloadedAt")
        };
    }

    public static string SerializeZapretInstalled(ZapretInstalledInfo info) =>
        CreateSerializer().Serialize(new Dictionary<string, object>
        {
            ["TagName"] = info.TagName,
            ["AssetName"] = info.AssetName,
            ["InstallDirectory"] = info.InstallDirectory,
            ["DownloadedAt"] = info.DownloadedAt.ToString("o", CultureInfo.InvariantCulture)
        });

    public static Dictionary<string, string> DeserializeStringMap(string json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
            return result;

        if (CreateSerializer().DeserializeObject(json) is not Dictionary<string, object> dict)
            return result;

        foreach (var kv in dict)
        {
            if (kv.Value is not null)
                result[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        return result;
    }

    public static string SerializeStringMap(IDictionary<string, string> map) =>
        CreateSerializer().Serialize(map);

    private static GitHubRelease MapRelease(Dictionary<string, object> dict)
    {
        var release = new GitHubRelease
        {
            TagName = GetString(dict, "tag_name"),
            Name = GetString(dict, "name"),
            Body = GetString(dict, "body"),
            PublishedAt = GetDateTimeOffset(dict, "published_at"),
            Prerelease = GetBool(dict, "prerelease"),
            Assets = []
        };

        if (TryGetValueIgnoreCase(dict, "assets", out var rawAssets) && rawAssets is IEnumerable assetsEnum && rawAssets is not string)
        {
            foreach (var item in assetsEnum)
            {
                if (item is Dictionary<string, object> a)
                {
                    release.Assets.Add(new GitHubAsset
                    {
                        Name = GetString(a, "name"),
                        Size = GetInt64(a, "size"),
                        BrowserDownloadUrl = GetString(a, "browser_download_url"),
                        ContentType = GetString(a, "content_type")
                    });
                }
            }
        }

        return release;
    }

    private static bool TryGetValueIgnoreCase(Dictionary<string, object> dict, string key, out object? value)
    {
        if (dict.TryGetValue(key, out value))
            return true;

        foreach (var kv in dict)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static string GetString(Dictionary<string, object> dict, string key) =>
        TryGetValueIgnoreCase(dict, key, out var value) && value is not null
            ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            : string.Empty;

    private static long GetInt64(Dictionary<string, object> dict, string key)
    {
        if (!TryGetValueIgnoreCase(dict, key, out var value) || value is null)
            return 0;

        try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); }
        catch { return 0; }
    }

    private static bool GetBool(Dictionary<string, object> dict, string key)
    {
        if (!TryGetValueIgnoreCase(dict, key, out var value) || value is null)
            return false;

        try { return Convert.ToBoolean(value, CultureInfo.InvariantCulture); }
        catch { return false; }
    }

    private static DateTimeOffset GetDateTimeOffset(Dictionary<string, object> dict, string key)
    {
        var raw = GetString(dict, key);
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            return dto;

        return default;
    }
#else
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
#endif
}
