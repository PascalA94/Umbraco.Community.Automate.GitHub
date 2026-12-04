using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Settings for <c>community.github.readWebhookEvent</c>. Property names are permanent once released.</summary>
public sealed class ReadWebhookEventSettings
{
    [Field(
        Label = "Webhook body",
        Description = "The GitHub webhook JSON. Leave as ${ trigger.body } when the automation starts from a Webhook trigger.",
        SupportsBindings = true,
        SortOrder = 1)]
    public string Body { get; set; } = "${ trigger.body }";

    [Field(
        Label = "Webhook headers",
        Description = "The request headers as JSON. Leave as ${ trigger.headers } when the automation starts from a Webhook trigger. Only the X-GitHub-Event header is read: the event type is never taken from the body.",
        SupportsBindings = true,
        SortOrder = 2)]
    public string Headers { get; set; } = "${ trigger.headers }";
}
