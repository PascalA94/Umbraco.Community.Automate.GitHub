using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Settings for <c>community.github.createIssue</c>. Property names are permanent once released.</summary>
public sealed class CreateIssueSettings
{
    [Field(Label = "Repository", Description = "The repository as owner/name. It must be on the credential's AllowedRepositories list.", SupportsBindings = true, SortOrder = 1)]
    public string Repository { get; set; } = string.Empty;

    [Field(Label = "Title", Description = "The issue title, up to 256 characters.", SupportsBindings = true, SortOrder = 2)]
    public string Title { get; set; } = string.Empty;

    [Field(Label = "Body", Description = "The issue text, in GitHub Markdown. Up to 65,536 characters.", SupportsBindings = true, SortOrder = 3)]
    public string? Body { get; set; }

    [Field(Label = "Labels", Description = "Comma-separated label names. At most 20.", SupportsBindings = true, SortOrder = 4)]
    public string? Labels { get; set; }

    [Field(Label = "Assignees", Description = "Comma-separated GitHub user names. At most 10.", SupportsBindings = true, SortOrder = 5)]
    public string? Assignees { get; set; }

    [Field(Label = "Dedupe key", Description = "Optional. A repeat of the same key for the same connection and repository within the window returns the existing issue instead of creating another. In memory only: a restart forgets it.", SupportsBindings = true, SortOrder = 6)]
    public string? DedupeKey { get; set; }
}
