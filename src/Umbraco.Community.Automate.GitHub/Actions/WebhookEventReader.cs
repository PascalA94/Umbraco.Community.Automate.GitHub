using System.Text;
using System.Text.Json;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>
/// Reads the fields <see cref="ReadWebhookEventOutput"/> promises out of a parsed delivery. Every value is untrusted: a
/// field of the wrong shape is treated as missing, text is stripped and bounded, and an identifier, token, URL or login
/// that does not match the shape GitHub really uses is dropped rather than cleaned up.
/// </summary>
internal static class WebhookEventReader
{
    private const int MaxName = 256;
    private const int MaxRef = 255;
    private const int MaxUrl = 512;
    private const int MaxLabelLength = 100;
    private const int MaxLabels = 100;

    // The array is walked no further than this, however long a hostile body makes it.
    private const int MaxLabelsScanned = 1000;

    public static ReadWebhookEventOutput Read(string eventName, JsonElement root)
    {
        var repository = ReadRepository(root);
        var output = new ReadWebhookEventOutput { Parsed = true, Event = eventName, Repository = repository?.ToString() };

        // A ping is only a check that the hook is reachable: nothing in it is worth passing on.
        if (eventName == "ping")
        {
            return output;
        }

        output.Action = Token(root, "action");
        output.Sender = Login(Object(root, "sender"), "login");

        switch (eventName)
        {
            case "release":
                var release = Object(root, "release");
                output.ReleaseTag = Text(release, "tag_name", MaxRef);
                output.ReleaseName = Text(release, "name", MaxName);
                output.ReleaseUrl = Url(release, "html_url", repository);
                output.Prerelease = Bool(release, "prerelease");
                output.Draft = Bool(release, "draft");
                break;

            case "workflow_run":
                var run = Object(root, "workflow_run");
                output.WorkflowName = Text(run, "name", MaxName);
                output.RunId = PositiveLong(run, "id");
                output.RunNumber = PositiveInt(run, "run_number");
                output.Status = Token(run, "status");
                output.Conclusion = Token(run, "conclusion");
                output.RunUrl = Url(run, "html_url", repository);
                output.HeadBranch = Text(run, "head_branch", MaxRef);
                break;

            case "issues":
                var issue = Object(root, "issue");
                output.IssueNumber = PositiveInt(issue, "number");
                output.IssueTitle = Text(issue, "title", MaxName);
                output.IssueUrl = Url(issue, "html_url", repository);
                output.Labels = Labels(issue);
                break;
        }

        return output;
    }

    // The raw string goes to RepositoryRef, never the cleaned one: cleaning would turn "owner/name\n" into a valid name.
    private static RepositoryRef? ReadRepository(JsonElement root) =>
        RepositoryRef.TryParse(Raw(Object(root, "repository"), "full_name"), out var repo) ? repo : null;

    private static string? Labels(JsonElement? issue)
    {
        if (issue is not { } parent || !parent.TryGetProperty("labels", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var labels = new List<string>();
        var scanned = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (++scanned > MaxLabelsScanned || labels.Count >= MaxLabels)
            {
                break;
            }

            // Comma-separated like the Labels field of Create GitHub issue, so a comma inside a name would split it in two.
            if (Text(item, "name", MaxLabelLength, commaToSpace: true) is { } name)
            {
                labels.Add(name);
            }
        }

        return labels.Count == 0 ? null : string.Join(',', labels);
    }

    private static JsonElement? Object(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    private static string? Raw(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? Text(JsonElement? parent, string name, int maxLength, bool commaToSpace = false)
    {
        var raw = Raw(parent, name);
        return raw is null ? null : Clean(commaToSpace ? raw.Replace(',', ' ') : raw, maxLength);
    }

    private static bool? Bool(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static long? PositiveLong(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number > 0
            ? number
            : null;

    private static int? PositiveInt(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0
            ? number
            : null;

    /// <summary>A lower-case word such as <c>published</c> or <c>in_progress</c>; anything else is dropped, not cleaned.</summary>
    private static string? Token(JsonElement? parent, string name) =>
        Raw(parent, name) is { Length: > 0 and <= 40 } word && word.All(c => c is >= 'a' and <= 'z' or '_') ? word : null;

    /// <summary>A GitHub login, optionally a bot (<c>name[bot]</c>). Underscores are allowed for Enterprise Managed User logins.</summary>
    private static string? Login(JsonElement? parent, string name)
    {
        if (Raw(parent, name) is not { Length: > 0 } login)
        {
            return null;
        }

        var core = login.EndsWith("[bot]", StringComparison.Ordinal) ? login[..^5] : login;
        return core.Length is > 0 and <= 39 && IsAsciiLetterOrDigit(core[0]) && core.All(c => IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? login
            : null;
    }

    // Same rule as the client's result URLs: plain https github.com, no user info or port, inside the event's own
    // repository. Without a valid repository there is nothing to hold it to, so it is dropped.
    private static string? Url(JsonElement? parent, string name, RepositoryRef? repository)
    {
        if (repository is not { } repo || Raw(parent, name) is not { Length: > 0 and <= MaxUrl } text)
        {
            return null;
        }

        return text.All(c => c > ' ' && c < 127)
            && Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(uri.UserInfo)
            && uri.IsDefaultPort
            && uri.AbsolutePath.StartsWith($"/{repo}/", StringComparison.OrdinalIgnoreCase)
            ? uri.AbsoluteUri
            : null;
    }

    /// <summary>
    /// Makes third-party text safe to display and bind as data, not safe to run: line breaks and tabs become spaces,
    /// other control characters, the invisible or direction-changing ones (which can make text read differently from
    /// what it says) and the Unicode tag characters (invisible text a model can read as an instruction) are removed,
    /// the result is cut to <paramref name="maxLength"/> without splitting a surrogate pair, and blank text becomes null.
    /// </summary>
    internal static string? Clean(string value, int maxLength)
    {
        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (builder.Length >= maxLength)
            {
                break;
            }

            // The length counts kept characters only, so a run of tag characters cannot use up the room real text needs.
            if (IsTagCharacter(value, i))
            {
                i++;
                continue;
            }

            if (c is '\n' or '\r' or '\t' or '\u2028' or '\u2029')
            {
                builder.Append(' ');
            }
            else if (!char.IsControl(c) && !IsInvisible(c))
            {
                builder.Append(c);
            }
        }

        // A cut can leave half of a pair at the end.
        if (builder.Length > 0 && char.IsHighSurrogate(builder[^1]))
        {
            builder.Length--;
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? null : result;
    }

    // U+E0000 to U+E007F are invisible when rendered but can carry text a language model reads as an instruction.
    // In UTF-16 they are the pair U+DB40 then U+DC00 to U+DC7F.
    private static bool IsTagCharacter(string value, int index) =>
        value[index] == '\udb40'
        && index + 1 < value.Length
        && value[index + 1] is >= '\udc00' and <= '\udc7f';

    private static bool IsInvisible(char c) =>
        c is '\u200b' or '\u200e' or '\u200f' or '\u061c' or '\u2060' or '\ufeff'
            or (>= '\u202a' and <= '\u202e')
            or (>= '\u2066' and <= '\u2069');

    private static bool IsAsciiLetterOrDigit(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
}
