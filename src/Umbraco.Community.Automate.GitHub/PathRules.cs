using System.Text.RegularExpressions;

namespace Umbraco.Community.Automate.GitHub;

/// <summary>The rules for a repository file path the create-or-update-file action may write (design section 7).</summary>
internal static partial class PathRules
{
    public const int MaxLength = 255;

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex SegmentPattern();

    /// <summary>
    /// Accepts a relative path of plain segments (letters, digits, dot, underscore, hyphen) separated by single slashes.
    /// Rejects an empty path, a leading or trailing slash, <c>.</c> and <c>..</c> segments, any <c>.git</c> segment, and a
    /// first segment of <c>.github</c>: a file there (a workflow, CODEOWNERS) changes what runs with the repository's secrets,
    /// so content from Umbraco must never reach it.
    /// </summary>
    public static bool TryNormalise(string? path, out string normalised)
    {
        normalised = string.Empty;
        if (string.IsNullOrEmpty(path) || path.Length > MaxLength)
        {
            return false;
        }

        var segments = path.Split('/');
        if (segments[0].Equals(".github", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var segment in segments)
        {
            if (!SegmentPattern().IsMatch(segment) || segment is "." or ".." || segment.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        normalised = string.Join('/', segments);
        return true;
    }

    /// <summary>A branch or tag reference: plain characters and slashes, no <c>..</c>, no leading slash.</summary>
    public static bool IsSafeRef(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= 200
        && !value.StartsWith('/')
        && !value.EndsWith('/')
        && !value.Contains("..", StringComparison.Ordinal)
        && !value.Contains("//", StringComparison.Ordinal)
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/');
}
