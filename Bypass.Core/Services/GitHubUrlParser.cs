using System.Text.RegularExpressions;

namespace AntigravityBypassUI.Core.Services;

public static class GitHubUrlParser
{
    private static readonly Regex RepoPattern = new(
        @"^https?://(?:www\.)?github\.com/([^/\s]+)/([^/\s?#]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryParseRepo(string? url, out string owner, out string repo)
    {
        owner = string.Empty;
        repo = string.Empty;

        if (string.IsNullOrWhiteSpace(url))
            return false;

        var match = RepoPattern.Match(url!.Trim());
        if (!match.Success)
            return false;

        owner = match.Groups[1].Value;
        repo = match.Groups[2].Value.TrimEnd('/');
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            repo = repo.Substring(0, repo.Length - 4);

        return !string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repo);
    }

    public static string? ExtractTagFromReleaseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        const string marker = "/releases/tag/";
        var idx = url!.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;

        var tagPart = url.Substring(idx + marker.Length)
            .Split(new[] { '?', '#', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();

        return string.IsNullOrWhiteSpace(tagPart) ? null : Uri.UnescapeDataString(tagPart);
    }
}
