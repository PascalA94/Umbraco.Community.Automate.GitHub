using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Configuration;

namespace Umbraco.Community.Automate.GitHub.Client;

/// <summary>
/// The input rules for the two dispatch calls, shared by the client (which enforces them before any request) and by the
/// actions (which check them up front, so a coalesced dispatch fails in the step instead of minutes later in a log).
/// Every failure is a <see cref="GitHubException"/> whose message never repeats the input.
/// </summary>
internal static partial class InputRules
{
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex WorkflowName();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,100}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex InputName();

    [GeneratedRegex(@"^[A-Za-z0-9._:-]{1,100}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex EventType();

    public static void WorkflowDispatch(string? workflow, string? gitRef, IReadOnlyDictionary<string, string> inputs, GitHubOptions options)
    {
        Require(workflow is not null && WorkflowName().IsMatch(workflow) && workflow is not ".." and not ".", "The workflow must be a file name such as build.yml, or its numeric id.");
        Require(PathRules.IsSafeRef(gitRef), "The ref must be a branch or tag name.");
        Require(inputs.Count <= options.MaxDispatchInputs, $"A dispatch can carry at most {options.MaxDispatchInputs} inputs.");
        Require(inputs.Keys.All(k => InputName().IsMatch(k)), "A workflow input name may use only letters, digits, underscore and hyphen.");
        Require(Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(inputs)) <= options.MaxPayloadBytes, "The workflow inputs are too large.");
    }

    /// <summary>Checks the event type and that the payload is a JSON object within the size limit. Returns the parsed payload; the caller disposes it.</summary>
    public static JsonDocument RepositoryDispatch(string? eventType, string? clientPayloadJson, GitHubOptions options)
    {
        Require(eventType is not null && EventType().IsMatch(eventType), "The event type may use only letters, digits, dot, underscore, colon and hyphen.");
        Require(Encoding.UTF8.GetByteCount(clientPayloadJson ?? string.Empty) <= options.MaxPayloadBytes, "The client payload is too large.");
        JsonDocument? document = null;
        try
        {
            document = JsonDocument.Parse(clientPayloadJson ?? string.Empty);
        }
        catch (JsonException)
        {
        }

        if (document is null || document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document?.Dispose();
            throw new GitHubException(StepRunErrorCategory.Validation, "The client payload must be a JSON object.");
        }

        return document;
    }

    /// <summary>
    /// Reads the "Inputs" field of the dispatch action: a JSON object whose values are strings, numbers, booleans or null
    /// (sent as text). Nested objects and arrays are refused.
    /// </summary>
    public static Dictionary<string, string> ParseInputs(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            Require(document.RootElement.ValueKind == JsonValueKind.Object, "The inputs must be a JSON object such as {\"note\":\"text\"}.");
            foreach (var property in document.RootElement.EnumerateObject())
            {
                result[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.GetRawText(),
                    JsonValueKind.Null => string.Empty,
                    _ => throw new GitHubException(StepRunErrorCategory.Validation, "Each input must be text, a number or true or false. Nested objects and lists are not allowed."),
                };
            }
        }
        catch (JsonException)
        {
            throw new GitHubException(StepRunErrorCategory.Validation, "The inputs are not valid JSON.");
        }

        return result;
    }

    private static void Require(bool ok, string message)
    {
        if (!ok)
        {
            throw new GitHubException(StepRunErrorCategory.Validation, message);
        }
    }
}
