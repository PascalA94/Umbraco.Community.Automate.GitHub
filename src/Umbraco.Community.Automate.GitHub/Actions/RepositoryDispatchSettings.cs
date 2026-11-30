using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Settings for <c>community.github.repositoryDispatch</c>. Property names are permanent once released.</summary>
public sealed class RepositoryDispatchSettings
{
    [Field(Label = "Repository", Description = "The repository as owner/name. It must be on the credential's AllowedRepositories list.", SupportsBindings = true, SortOrder = 1)]
    public string Repository { get; set; } = string.Empty;

    [Field(Label = "Event type", Description = "The event_type your workflow listens for in on: repository_dispatch: types. Letters, digits, dot, underscore, colon and hyphen.", SupportsBindings = true, SortOrder = 2)]
    public string EventType { get; set; } = string.Empty;

    [Field(Label = "Client payload (JSON object)", Description = "Optional data for the workflow, as a JSON object. Up to 64 KB.", SupportsBindings = true, SortOrder = 3)]
    public string? ClientPayload { get; set; } = "{}";
}
