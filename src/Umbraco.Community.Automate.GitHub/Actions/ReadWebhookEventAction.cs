using System.Text.Json;
using Umbraco.Automate.Core.Actions;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>
/// Turns a GitHub webhook delivery into typed, bindable fields. Makes no HTTP calls and needs no connection or
/// credential. The delivery has already passed the signature authenticator; this still treats every value as untrusted
/// third-party text.
/// </summary>
/// <remarks>
/// The event type comes only from the <c>X-GitHub-Event</c> header, never from the body. Anything this action cannot read
/// safely returns a successful result with nothing parsed and a fixed warning, so a stray delivery never fails the step
/// and the run record never holds text from the body, the signature or any other header.
/// </remarks>
[Action(
    ActionAlias,
    "Read GitHub webhook event",
    Description = "Reads a GitHub webhook delivery (release, workflow run, issue or ping) into fields such as the repository, sender, tag, run conclusion or issue number.",
    Group = "GitHub",
    Icon = "icon-download-alt")]
public sealed class ReadWebhookEventAction : ActionBase<ReadWebhookEventSettings, ReadWebhookEventOutput>
{
    /// <summary>The action alias. Frozen at first release.</summary>
    public const string ActionAlias = "community.github.readWebhookEvent";

    /// <summary>
    /// The longest body this action will parse, in characters. Real release, run and issue payloads are tens of kilobytes;
    /// the authenticator's cap (GitHub's 25 MB maximum) is far above anything worth building a document tree for here.
    /// </summary>
    internal const int MaxBodyLength = 1_048_576;

    /// <summary>The longest headers text this action will parse. A request's headers are a few kilobytes.</summary>
    internal const int MaxHeadersLength = 65_536;

    private const string EventHeader = "X-GitHub-Event";

    internal const string HeaderUnreadable = "The X-GitHub-Event header could not be read. Start the automation from a Webhook trigger and leave Webhook headers as ${ trigger.headers }.";
    internal const string EventUnsupported = "This action reads release, workflow_run, issues and ping events only, so nothing was read.";
    internal const string BodyEmpty = "The webhook body is empty.";
    internal const string BodyTooLarge = "The webhook body is larger than 1 MB, so it was not read.";
    internal const string BodyInvalid = "The webhook body is not a valid JSON object, repeats a property name or is nested too deeply.";
    internal const string Unexpected = "The webhook could not be read.";

    // Properties, not static fields: JsonDocumentOptions is a mutable struct (pitfall P2, ArchitectureTests).
    // Duplicate names are refused because this reader and the one behind ${ trigger.body.x } could otherwise see different values.
    private static JsonDocumentOptions BodyOptions => new() { MaxDepth = 32, AllowDuplicateProperties = false };

    // A header map is an object of strings or one-item arrays: three levels is already one more than a real one needs.
    private static JsonDocumentOptions HeaderOptions => new() { MaxDepth = 4, AllowDuplicateProperties = false };

    /// <summary>Creates the action. It needs nothing but Automate's infrastructure.</summary>
    public ReadWebhookEventAction(ActionInfrastructure infrastructure)
        : base(infrastructure)
    {
    }

    /// <inheritdoc />
    public override Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        var settings = context.GetSettings<ReadWebhookEventSettings>() ?? new ReadWebhookEventSettings();

        ReadWebhookEventOutput output;
        try
        {
            output = Read(settings.Body, settings.Headers);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Last resort for a shape of input this code did not foresee. The exception text can quote the body or a
            // header, so only a fixed sentence goes out; the tests pin that no input reaches it.
            output = Empty(Unexpected);
        }

        if (output.Warning is { } warning)
        {
            context.LogWarning(warning);
        }

        return Task.FromResult(Success(output));
    }

    private static ReadWebhookEventOutput Read(string? body, string? headers)
    {
        if (!TryReadEventName(headers, out var eventName, out var warning))
        {
            return Empty(warning);
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return Empty(BodyEmpty);
        }

        // Before any parsing, so an oversized body costs one length check.
        if (body.Length > MaxBodyLength)
        {
            return Empty(BodyTooLarge);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, BodyOptions);
        }
        catch (JsonException)
        {
            // The parser's message can quote the body, which is untrusted text, so it is not passed on.
            return Empty(BodyInvalid);
        }

        using (document)
        {
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? WebhookEventReader.Read(eventName, document.RootElement)
                : Empty(BodyInvalid);
        }
    }

    // The only header value this action takes. Header names are case-insensitive and HTTP/2 sends them in lower case, so
    // the lookup ignores case; two entries that differ only in case are ambiguous and refused.
    private static bool TryReadEventName(string? headers, out string eventName, out string warning)
    {
        eventName = string.Empty;
        warning = HeaderUnreadable;
        if (string.IsNullOrWhiteSpace(headers) || headers.Length > MaxHeadersLength)
        {
            return false;
        }

        string? value = null;
        try
        {
            using var document = JsonDocument.Parse(headers, HeaderOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var matches = 0;
            foreach (var header in document.RootElement.EnumerateObject())
            {
                if (!header.Name.Equals(EventHeader, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                matches++;
                value = header.Value.ValueKind switch
                {
                    JsonValueKind.String => header.Value.GetString(),
                    JsonValueKind.Array when header.Value.GetArrayLength() == 1 && header.Value[0].ValueKind == JsonValueKind.String => header.Value[0].GetString(),
                    _ => null,
                };
            }

            if (matches != 1 || value is null)
            {
                return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        // Exact, lower-case names only: GitHub sends these four in lower case and nothing else is read.
        var name = value.Trim();
        if (name is not ("release" or "workflow_run" or "issues" or "ping"))
        {
            warning = EventUnsupported;
            return false;
        }

        eventName = name;
        warning = string.Empty;
        return true;
    }

    private static ReadWebhookEventOutput Empty(string warning) => new() { Parsed = false, Warning = warning };
}
