using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Settings for <c>community.github.getWorkflowRun</c>. Property names are permanent once released.</summary>
public sealed class GetWorkflowRunSettings
{
    [Field(Label = "Repository", Description = "The repository as owner/name. It must be on the credential's AllowedRepositories list.", SupportsBindings = true, SortOrder = 1)]
    public string Repository { get; set; } = string.Empty;

    [Field(Label = "Run id", Description = "The workflow run id, for example the Run id output of a Dispatch GitHub workflow step. That output is only set when the connection's Coalesce seconds is 0.", SupportsBindings = true, SortOrder = 2)]
    public string RunId { get; set; } = string.Empty;
}
