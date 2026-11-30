using System.Text.RegularExpressions;

namespace Umbraco.Community.Automate.GitHub;

/// <summary>A GitHub repository as <c>owner/name</c>, validated so it can only ever form a safe URL path.</summary>
internal readonly partial record struct RepositoryRef(string Owner, string Name)
{
    // \z, not $: in .NET $ also matches before a trailing newline.
    // Owner: GitHub login rules (1 to 39 characters, letters, digits and inner hyphens).
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex OwnerPattern();

    // Name: letters, digits, dot, underscore and hyphen, 1 to 100 characters, never "." or "..".
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex NamePattern();

    /// <summary>True for a plain GitHub login (also used to check issue assignees).</summary>
    public static bool IsValidOwner(string? value) => value is not null && OwnerPattern().IsMatch(value);

    public static bool TryParse(string? value, out RepositoryRef repo)
    {
        repo = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split('/');
        if (parts.Length != 2 || !OwnerPattern().IsMatch(parts[0]) || !NamePattern().IsMatch(parts[1]) || parts[1] is "." or "..")
        {
            return false;
        }

        repo = new RepositoryRef(parts[0], parts[1]);
        return true;
    }

    public bool Matches(RepositoryRef other) =>
        string.Equals(Owner, other.Owner, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Owner}/{Name}";
}
