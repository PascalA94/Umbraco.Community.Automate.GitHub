using System.ComponentModel;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>
/// What <c>community.github.readWebhookEvent</c> returns. Only these fields, never a dump of the payload. Property names
/// are permanent once released.
/// </summary>
public sealed class ReadWebhookEventOutput
{
    [Description("True when the event was one this action reads and the body was valid JSON. False for a safe empty result: every other field is then empty and Warning says why.")]
    public bool Parsed { get; set; }

    [Description("A fixed sentence saying why nothing was read. Empty when Parsed is true. It never repeats any text from the delivery.")]
    public string? Warning { get; set; }

    [Description("The event type from the X-GitHub-Event header: release, workflow_run, issues or ping. Empty when the event is not one of those.")]
    public string Event { get; set; } = string.Empty;

    [Description("What happened, for example published, completed or opened. Empty for a ping.")]
    public string? Action { get; set; }

    [Description("The repository as owner/name. Empty when the payload has none or it is not a valid owner/name.")]
    public string? Repository { get; set; }

    [Description("The GitHub login of the user who caused the event. Untrusted text: set by whoever triggered the event. Empty for a ping.")]
    public string? Sender { get; set; }

    [Description("release events: the tag, for example v1.2.0. Untrusted text: any user who can publish a release chooses it.")]
    public string? ReleaseTag { get; set; }

    [Description("release events: the release name. Untrusted text: any user who can publish a release chooses it.")]
    public string? ReleaseName { get; set; }

    [Description("release events: the release page on github.com, only when it is a plain https address inside the event's repository.")]
    public string? ReleaseUrl { get; set; }

    [Description("release events: true when the release is marked as a pre-release.")]
    public bool? Prerelease { get; set; }

    [Description("release events: true when the release is a draft.")]
    public bool? Draft { get; set; }

    [Description("workflow_run events: the workflow's name. Untrusted text: set in the workflow file.")]
    public string? WorkflowName { get; set; }

    [Description("workflow_run events: the run id.")]
    public long? RunId { get; set; }

    [Description("workflow_run events: the run number.")]
    public int? RunNumber { get; set; }

    [Description("workflow_run events: the run's status, for example queued, in_progress or completed.")]
    public string? Status { get; set; }

    [Description("workflow_run events: how the run ended, for example success or failure. Empty until the run has completed.")]
    public string? Conclusion { get; set; }

    [Description("workflow_run events: the run's page on github.com, only when it is a plain https address inside the event's repository.")]
    public string? RunUrl { get; set; }

    [Description("workflow_run events: the branch the run was started for. Untrusted text: anyone who can push a branch chooses its name.")]
    public string? HeadBranch { get; set; }

    [Description("issues events: the issue number.")]
    public int? IssueNumber { get; set; }

    [Description("issues events: the issue title. Untrusted text: anyone who can open an issue chooses it. Use plain-text targets or | strip_html.")]
    public string? IssueTitle { get; set; }

    [Description("issues events: the issue's page on github.com, only when it is a plain https address inside the event's repository.")]
    public string? IssueUrl { get; set; }

    [Description("issues events: the issue's labels, comma-separated like the Labels field of Create GitHub issue. Untrusted text: label names are set by repository writers. A comma inside a name becomes a space.")]
    public string? Labels { get; set; }
}
