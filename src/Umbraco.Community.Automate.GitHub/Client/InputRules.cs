using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Umbraco.Automate.Core.Actions;
using Umbraco.Automate.Core.Actions.BuiltIn;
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

    /// <summary>GitHub's limit on the top-level properties of a repository dispatch client payload.</summary>
    public const int MaxPayloadProperties = 10;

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

        if (document.RootElement.EnumerateObject().Count() > MaxPayloadProperties)
        {
            document.Dispose();
            throw new GitHubException(StepRunErrorCategory.Validation, $"GitHub allows at most {MaxPayloadProperties} top-level client payload properties.");
        }

        return document;
    }

    /// <summary>
    /// Turns the rows of the key/value editor into workflow inputs. Each value is one value however it was bound, so content
    /// can never add or replace an input; a duplicate or badly named key is refused.
    /// </summary>
    public static Dictionary<string, string> InputsFromRows(IEnumerable<HttpRequestKeyValue>? rows)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows ?? [])
        {
            var key = (row.Key ?? string.Empty).Trim();
            Require(InputName().IsMatch(key), "A name may use only letters, digits, underscore and hyphen.");
            Require(seen.Add(key), "Each name may appear only once.");
            result[key] = row.Value ?? string.Empty;
        }

        return result;
    }

    /// <summary>Builds the client payload JSON object from key/value rows. Every value is text.</summary>
    public static string PayloadFromRows(IEnumerable<HttpRequestKeyValue>? rows) => JsonSerializer.Serialize(InputsFromRows(rows));

    /// <summary>Reads a whole number written as text (a bound field can arrive empty), or fails with a fixed message.</summary>
    public static long PositiveNumber(string? text, long max, string what)
    {
        if (!long.TryParse(text?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value) || value < 1 || value > max)
        {
            throw new GitHubException(StepRunErrorCategory.Validation, $"{what} must be a positive whole number.");
        }

        return value;
    }

    private static void Require(bool ok, string message)
    {
        if (!ok)
        {
            throw new GitHubException(StepRunErrorCategory.Validation, message);
        }
    }
}
