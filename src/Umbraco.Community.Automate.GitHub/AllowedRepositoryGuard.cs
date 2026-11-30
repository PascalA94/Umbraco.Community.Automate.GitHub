using Umbraco.Automate.Core.Actions;

namespace Umbraco.Community.Automate.GitHub;

/// <summary>
/// The per-credential repository allow-list (design C4 and C8). Pure: the client reads the configured text through the
/// credential store and passes it here, so the guard never touches configuration. Matching is exact on owner and name,
/// case-insensitive, and never follows a rename or transfer.
/// </summary>
internal static class AllowedRepositoryGuard
{
    /// <summary>
    /// Parses the comma-separated <c>owner/name</c> list. Blank entries and duplicates are dropped. An invalid entry is a
    /// configuration error whose message never repeats the entry.
    /// </summary>
    public static IReadOnlyList<RepositoryRef> ParseList(string? configured)
    {
        var list = new List<RepositoryRef>();
        foreach (var entry in (configured ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!RepositoryRef.TryParse(entry, out var repo))
            {
                throw new GitHubException(StepRunErrorCategory.ConfigurationError, "The allowed repositories setting has an entry that is not owner/name.");
            }

            if (!list.Any(existing => existing.Matches(repo)))
            {
                list.Add(repo);
            }
        }

        return list;
    }

    /// <summary>Throws a configuration error unless the repository is on the list. An empty list allows nothing.</summary>
    public static void Check(IReadOnlyList<RepositoryRef> allowed, RepositoryRef repo)
    {
        if (!allowed.Any(entry => entry.Matches(repo)))
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, "The repository is not on this credential's allowed repositories list.");
        }
    }
}
