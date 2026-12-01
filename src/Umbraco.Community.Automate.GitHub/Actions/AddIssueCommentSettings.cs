using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Settings for <c>community.github.addIssueComment</c>. Property names are permanent once released.</summary>
public sealed class AddIssueCommentSettings
{
    [Field(Label = "Repository", Description = "The repository as owner/name. It must be on the credential's AllowedRepositories list.", SupportsBindings = true, SortOrder = 1)]
    public string Repository { get; set; } = string.Empty;

    [Field(Label = "Issue number", Description = "The number of the issue or pull request to comment on, for example the Number output of a Create GitHub issue step.", SupportsBindings = true, SortOrder = 2)]
    public string IssueNumber { get; set; } = string.Empty;

    [Field(Label = "Comment", Description = "The comment text, in GitHub Markdown. Up to 65,536 characters.", SupportsBindings = true, SortOrder = 3)]
    public string Body { get; set; } = string.Empty;

    [Field(Label = "Dedupe key", Description = "Optional. A repeat of the same key for the same connection, repository and issue within the window returns the existing comment instead of posting another. In memory only: a restart forgets it.", SupportsBindings = true, SortOrder = 4)]
    public string? DedupeKey { get; set; }
}
