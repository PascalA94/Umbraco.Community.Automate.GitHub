using Umbraco.Automate.Core.Actions.BuiltIn;
using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Settings for <c>community.github.dispatchWorkflow</c>. Property names are permanent once released.</summary>
public sealed class DispatchWorkflowSettings
{
    [Field(Label = "Repository", Description = "The repository as owner/name. It must be on the credential's AllowedRepositories list.", SupportsBindings = true, SortOrder = 1)]
    public string Repository { get; set; } = string.Empty;

    [Field(Label = "Workflow", Description = "The workflow file name, for example build.yml, or its numeric id. The workflow must have a workflow_dispatch trigger.", SupportsBindings = true, SortOrder = 2)]
    public string Workflow { get; set; } = string.Empty;

    [Field(Label = "Ref", Description = "The branch or tag to run the workflow on.", SupportsBindings = true, SortOrder = 3)]
    public string Ref { get; set; } = "main";

    [Field(Label = "Inputs", Description = "Optional workflow inputs, one row per input: the name the workflow declares and its value. Values are sent as text and may use bindings. At most 25 inputs.", SupportsBindings = true, SortOrder = 4, EditorUiAlias = "UmbracoAutomate.PropertyEditorUi.KeyValueEditor")]
    public List<HttpRequestKeyValue> Inputs { get; set; } = [];
}
