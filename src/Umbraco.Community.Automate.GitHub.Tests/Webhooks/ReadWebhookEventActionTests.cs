using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using NSubstitute;
using Umbraco.Automate.Core.Actions;
using Umbraco.Automate.Core.Settings;
using Umbraco.Community.Automate.GitHub.Actions;

namespace Umbraco.Community.Automate.GitHub.Tests.Webhooks;

/// <summary>
/// Plan Task 17 step 1: the Read GitHub webhook event action. Every delivery here is already authenticated by the
/// signature authenticator, but the content is still third-party text, so each test treats it as hostile.
/// </summary>
public class ReadWebhookEventActionTests
{
    // Sentinels that must never reach an output, a warning or a step log.
    private const string SignatureSentinel = "sha256=00000000000000000000000000000000000000000000000000000000deadbeef"; // gitleaks:allow
    private const string AuthorizationSentinel = "Bearer SENTINEL-TOKEN-0001"; // gitleaks:allow
    private const string DeliverySentinel = "72d3162e-cc78-11e3-81ab-4c9367dc0958";

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "webhooks", name));

    private static string HeadersFor(string? eventName, params (string Name, string Value)[] extra)
    {
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json",
            ["X-Hub-Signature-256"] = SignatureSentinel,
            ["X-GitHub-Delivery"] = DeliverySentinel,
            ["Authorization"] = AuthorizationSentinel,
        };
        if (eventName is not null)
        {
            headers["X-GitHub-Event"] = eventName;
        }

        foreach (var (name, value) in extra)
        {
            headers[name] = value;
        }

        return JsonSerializer.Serialize(headers);
    }

    private static async Task<(ActionResult Result, ActionContext Context)> RunRawAsync(string? body, string? headers)
    {
        // No client, scope factory or connection anywhere: the action must not need them.
        var action = new ReadWebhookEventAction(new ActionInfrastructure(Substitute.For<IEditableModelResolver>()));
        var context = new ActionContext
        {
            AutomationId = Guid.NewGuid(),
            RunId = Guid.NewGuid(),
            StepId = Guid.NewGuid(),
            ActionAlias = action.Alias,
            Settings = new ReadWebhookEventSettings { Body = body!, Headers = headers! },
            Action = action,
            BindingData = new Dictionary<string, object?>(),
        };
        return (await action.ExecuteAsync(context, CancellationToken.None), context);
    }

    private static async Task<ReadWebhookEventOutput> ReadAsync(string body, string? eventName)
    {
        var (result, _) = await RunRawAsync(body, HeadersFor(eventName));
        Assert.Equal(ActionResultStatus.Success, result.Status);
        return Assert.IsType<ReadWebhookEventOutput>(result.OutputData);
    }

    private static async Task<(ReadWebhookEventOutput Output, ActionContext Context)> ReadEmptyAsync(string? body, string? headers)
    {
        var (result, context) = await RunRawAsync(body, headers);

        // A safe empty result is a success with nothing parsed, never a failed step and never an exception.
        Assert.Equal(ActionResultStatus.Success, result.Status);
        Assert.Null(result.Exception);
        var output = Assert.IsType<ReadWebhookEventOutput>(result.OutputData);
        AssertEmpty(output);
        Assert.False(string.IsNullOrWhiteSpace(output.Warning));
        Assert.Contains(context.LogEntries, e => e.Message == output.Warning);
        return (output, context);
    }

    private static void AssertEmpty(ReadWebhookEventOutput output)
    {
        Assert.False(output.Parsed);
        Assert.Equal(string.Empty, output.Event);
        foreach (var property in typeof(ReadWebhookEventOutput).GetProperties().Where(p => p.Name is not (nameof(ReadWebhookEventOutput.Parsed) or nameof(ReadWebhookEventOutput.Warning) or nameof(ReadWebhookEventOutput.Event))))
        {
            Assert.Null(property.GetValue(output));
        }
    }

    private static string AllText(ReadWebhookEventOutput output, ActionContext context) =>
        JsonSerializer.Serialize(output) + "\n" + string.Join('\n', context.LogEntries.Select(e => e.Message));

    // ---- Shape -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Alias_NameAndNoConnection()
    {
        var attribute = typeof(ReadWebhookEventAction).GetCustomAttribute<ActionAttribute>()!;

        Assert.Equal("community.github.readWebhookEvent", attribute.Alias);
        Assert.Equal("Read GitHub webhook event", attribute.Name);
        Assert.Equal("GitHub", attribute.Group);

        // A parser makes no call, so it needs no connection and no credential.
        Assert.Null(attribute.ConnectionTypeAlias);
        Assert.Single(typeof(ReadWebhookEventAction).GetConstructors());
        Assert.All(typeof(ReadWebhookEventAction).GetConstructors()[0].GetParameters(), p => Assert.Equal(typeof(ActionInfrastructure), p.ParameterType));
    }

    [Fact]
    public void Settings_BodyAndHeadersDefaultToTheTriggerAndAcceptBindings()
    {
        var settings = new ReadWebhookEventSettings();
        Assert.Equal("${ trigger.body }", settings.Body);
        Assert.Equal("${ trigger.headers }", settings.Headers);

        foreach (var name in new[] { nameof(ReadWebhookEventSettings.Body), nameof(ReadWebhookEventSettings.Headers) })
        {
            Assert.True(typeof(ReadWebhookEventSettings).GetProperty(name)!.GetCustomAttribute<FieldAttribute>()!.SupportsBindings);
        }
    }

    [Fact]
    public void Output_HasExactlyTheDocumentedFields()
    {
        string[] expected =
        [
            "Parsed", "Warning", "Event", "Action", "Repository", "Sender",
            "ReleaseTag", "ReleaseName", "ReleaseUrl", "Prerelease", "Draft",
            "WorkflowName", "RunId", "RunNumber", "Status", "Conclusion", "RunUrl", "HeadBranch",
            "IssueNumber", "IssueTitle", "IssueUrl", "Labels",
        ];

        Assert.Equal(expected, typeof(ReadWebhookEventOutput).GetProperties().OrderBy(p => p.MetadataToken).Select(p => p.Name));
    }

    // Anyone who can open an issue or name a release controls these, so editors are told where they bind them.
    [Theory]
    [InlineData(nameof(ReadWebhookEventOutput.Sender))]
    [InlineData(nameof(ReadWebhookEventOutput.ReleaseTag))]
    [InlineData(nameof(ReadWebhookEventOutput.ReleaseName))]
    [InlineData(nameof(ReadWebhookEventOutput.WorkflowName))]
    [InlineData(nameof(ReadWebhookEventOutput.HeadBranch))]
    [InlineData(nameof(ReadWebhookEventOutput.IssueTitle))]
    [InlineData(nameof(ReadWebhookEventOutput.Labels))]
    public void UntrustedFields_DescriptionsSayUntrusted(string property)
    {
        var description = typeof(ReadWebhookEventOutput).GetProperty(property)!.GetCustomAttribute<DescriptionAttribute>();

        Assert.NotNull(description);
        Assert.Contains("untrusted", description!.Description, StringComparison.OrdinalIgnoreCase);
    }

    // ---- The four events -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Release_Published_ReadsTypedOutputs()
    {
        var output = await ReadAsync(Fixture("release_published.json"), "release");

        Assert.True(output.Parsed);
        Assert.Null(output.Warning);
        Assert.Equal("release", output.Event);
        Assert.Equal("published", output.Action);
        Assert.Equal("fixture-owner/fixture-repo", output.Repository);
        Assert.Equal("fixture-user", output.Sender);
        Assert.Equal("v1.2.0", output.ReleaseTag);
        Assert.Equal("Spring release", output.ReleaseName);
        Assert.Equal("https://github.com/fixture-owner/fixture-repo/releases/tag/v1.2.0", output.ReleaseUrl);
        Assert.False(output.Prerelease);
        Assert.False(output.Draft);

        // Fields of the other events stay unset.
        Assert.Null(output.WorkflowName);
        Assert.Null(output.RunId);
        Assert.Null(output.IssueNumber);
        Assert.Null(output.Labels);
    }

    [Fact]
    public async Task Release_PrereleaseAndDraft_AreReadAsBooleans()
    {
        var body = Fixture("release_published.json").Replace("\"draft\": false", "\"draft\": true").Replace("\"prerelease\": false", "\"prerelease\": true");

        var output = await ReadAsync(body, "release");

        Assert.True(output.Prerelease);
        Assert.True(output.Draft);
    }

    [Fact]
    public async Task WorkflowRun_Completed_ReadsTypedOutputs()
    {
        var output = await ReadAsync(Fixture("workflow_run_completed.json"), "workflow_run");

        Assert.True(output.Parsed);
        Assert.Equal("workflow_run", output.Event);
        Assert.Equal("completed", output.Action);
        Assert.Equal("fixture-owner/fixture-repo", output.Repository);
        Assert.Equal("fixture-user", output.Sender);
        Assert.Equal("Build and test", output.WorkflowName);
        Assert.Equal(7700112233, output.RunId);
        Assert.Equal(42, output.RunNumber);
        Assert.Equal("completed", output.Status);
        Assert.Equal("failure", output.Conclusion);
        Assert.Equal("https://github.com/fixture-owner/fixture-repo/actions/runs/7700112233", output.RunUrl);
        Assert.Equal("main", output.HeadBranch);

        Assert.Null(output.ReleaseTag);
        Assert.Null(output.IssueNumber);
    }

    [Fact]
    public async Task WorkflowRun_NotYetConcluded_LeavesConclusionNull()
    {
        var body = Fixture("workflow_run_completed.json").Replace("\"conclusion\": \"failure\"", "\"conclusion\": null").Replace("\"status\": \"completed\"", "\"status\": \"in_progress\"");

        var output = await ReadAsync(body, "workflow_run");

        Assert.Equal("in_progress", output.Status);
        Assert.Null(output.Conclusion);
    }

    [Fact]
    public async Task Issues_Opened_ReadsTypedOutputs()
    {
        var output = await ReadAsync(Fixture("issues_opened.json"), "issues");

        Assert.True(output.Parsed);
        Assert.Equal("issues", output.Event);
        Assert.Equal("opened", output.Action);
        Assert.Equal("fixture-owner/fixture-repo", output.Repository);
        Assert.Equal("fixture-user", output.Sender);
        Assert.Equal(17, output.IssueNumber);
        Assert.Equal("Hero image is missing on the spring page", output.IssueTitle);
        Assert.Equal("https://github.com/fixture-owner/fixture-repo/issues/17", output.IssueUrl);

        // Comma-separated, like the Labels field of Create GitHub issue.
        Assert.Equal("bug,content", output.Labels);

        Assert.Null(output.ReleaseTag);
        Assert.Null(output.RunId);
    }

    [Fact]
    public async Task Ping_ReadsOnlyTheEventAndRepository()
    {
        var output = await ReadAsync(Fixture("ping.json"), "ping");

        Assert.True(output.Parsed);
        Assert.Equal("ping", output.Event);
        Assert.Equal("fixture-owner/fixture-repo", output.Repository);

        // Nothing else: the ping carries a zen line and the hook's configuration, none of which is output.
        Assert.Equal(["Event", "Parsed", "Repository"], NonNullProperties(output));
    }

    [Fact]
    public async Task Ping_WithoutRepository_StillParses()
    {
        var output = await ReadAsync("""{"zen":"Keep it logically awesome.","hook_id":1}""", "ping");

        Assert.True(output.Parsed);
        Assert.Equal("ping", output.Event);
        Assert.Null(output.Repository);
    }

    private static string[] NonNullProperties(ReadWebhookEventOutput output) =>
        typeof(ReadWebhookEventOutput).GetProperties().Where(p => p.GetValue(output) is not null).Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

    // ---- The event type comes from the header only -----------------------------------------------------------------

    [Fact]
    public async Task EventType_IsTakenFromTheHeader_NotTheBody()
    {
        // A release payload that also claims to be another event in its own text.
        var body = Fixture("release_published.json").Replace("\"action\": \"published\",", "\"action\": \"published\", \"event\": \"issues\", \"x_github_event\": \"issues\",");

        var asPing = await ReadAsync(body, "ping");
        Assert.Equal("ping", asPing.Event);
        Assert.Null(asPing.ReleaseTag);
        Assert.Null(asPing.Action);

        // The same body read as the other types finds nothing of theirs, because the fields are not there.
        var asIssues = await ReadAsync(body, "issues");
        Assert.Equal("issues", asIssues.Event);
        Assert.Null(asIssues.IssueNumber);
        Assert.Null(asIssues.ReleaseTag);
    }

    [Fact]
    public async Task EventHeader_NameIsCaseInsensitive_AndAHttp2LowerCaseNameWorks()
    {
        var headers = JsonSerializer.Serialize(new Dictionary<string, string> { ["x-github-event"] = "ping" });

        var (result, _) = await RunRawAsync("""{"zen":"z"}""", headers);

        Assert.Equal("ping", Assert.IsType<ReadWebhookEventOutput>(result.OutputData).Event);
    }

    [Fact]
    public async Task EventHeader_AsAnArrayOfOneValue_IsAccepted()
    {
        var (result, _) = await RunRawAsync("""{"zen":"z"}""", """{"X-GitHub-Event":["ping"]}""");

        Assert.Equal("ping", Assert.IsType<ReadWebhookEventOutput>(result.OutputData).Event);
    }

    [Fact]
    public async Task EventHeader_SurroundingWhitespace_IsTrimmed()
    {
        var output = await ReadAsync("""{"zen":"z"}""", "  ping ");

        Assert.Equal("ping", output.Event);
    }

    [Theory]
    [InlineData("""{"X-GitHub-Event":["ping","issues"]}""")]
    [InlineData("""{"X-GitHub-Event":"ping","x-github-event":"issues"}""")]
    [InlineData("""{"X-GitHub-Event":5}""")]
    [InlineData("""{"X-GitHub-Event":null}""")]
    [InlineData("""{"X-GitHub-Event":[]}""")]
    [InlineData("""{"X-GitHub-Event":[["ping"]]}""")]
    public async Task EventHeader_RepeatedOrWrongShaped_IsSafeEmpty(string headers)
    {
        await ReadEmptyAsync("""{"zen":"z"}""", headers);
    }

    // ---- Safe empty results ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("push")]
    [InlineData("pull_request")]
    [InlineData("RELEASE")]
    [InlineData("release ; drop")]
    [InlineData("")]
    [InlineData("SENTINEL-EVENT-NAME")]
    public async Task UnknownEvent_IsSafeEmpty_AndTheNameIsNotEchoed(string eventName)
    {
        var (output, context) = await ReadEmptyAsync(Fixture("release_published.json"), HeadersFor(eventName));

        Assert.DoesNotContain("SENTINEL-EVENT-NAME", AllText(output, context), StringComparison.Ordinal);
        Assert.DoesNotContain("drop", AllText(output, context), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingEventHeader_IsSafeEmpty_AndTheWarningSaysHowToFixIt()
    {
        var (output, context) = await ReadEmptyAsync(Fixture("release_published.json"), HeadersFor(null));

        Assert.Contains("X-GitHub-Event", output.Warning);
        Assert.DoesNotContain(SignatureSentinel, AllText(output, context), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("\"X-GitHub-Event: release\"")]
    [InlineData("{")]
    public async Task UnreadableHeaders_AreSafeEmpty(string? headers)
    {
        await ReadEmptyAsync(Fixture("release_published.json"), headers);
    }

    [Fact]
    public async Task OversizedHeaders_AreSafeEmpty()
    {
        var headers = JsonSerializer.Serialize(new Dictionary<string, string> { ["X-GitHub-Event"] = "ping", ["X-Padding"] = new string('a', 200_000) });

        await ReadEmptyAsync("""{"zen":"z"}""", headers);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{")]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task MalformedBody_IsSafeEmpty(string? body)
    {
        await ReadEmptyAsync(body, HeadersFor("release"));
    }

    [Fact]
    public async Task DeeplyNestedBody_IsSafeEmpty()
    {
        await ReadEmptyAsync($$"""{"action":"published","deep":{{new string('[', 40)}}{{new string(']', 40)}}}""", HeadersFor("release"));
    }

    // A repeated name could make this reader and the one behind ${ trigger.body.x } see different values.
    [Theory]
    [InlineData("""{"action":"published","action":"deleted"}""")]
    [InlineData("""{"action":"published","release":{"tag_name":"v1","tag_name":"v2"}}""")]
    public async Task DuplicatePropertyNames_AreSafeEmpty(string body)
    {
        await ReadEmptyAsync(body, HeadersFor("release"));
    }

    [Fact]
    public async Task MalformedBody_WarningDoesNotEchoTheBody()
    {
        const string body = """{"action":"published","SENTINEL-PROPERTY":"SENTINEL-VALUE","SENTINEL-PROPERTY":"two"}""";

        var (output, context) = await ReadEmptyAsync(body, HeadersFor("release"));

        var text = AllText(output, context);
        Assert.DoesNotContain("SENTINEL-PROPERTY", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL-VALUE", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OversizedBody_IsSafeEmpty_AndTheBodyIsNotEchoed()
    {
        var body = """{"action":"published","release":{"tag_name":"v1","body":"SENTINEL-BODY""" + new string('x', ReadWebhookEventAction.MaxBodyLength) + "\"}}";

        var (output, context) = await ReadEmptyAsync(body, HeadersFor("release"));

        Assert.Contains("larger than", output.Warning);
        Assert.DoesNotContain("SENTINEL-BODY", AllText(output, context), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BodyAtTheCap_IsStillRead()
    {
        // A valid object padded with whitespace to exactly the cap.
        var core = """{"zen":"z"}""";
        var body = core + new string(' ', ReadWebhookEventAction.MaxBodyLength - core.Length);
        Assert.Equal(ReadWebhookEventAction.MaxBodyLength, body.Length);

        var output = await ReadAsync(body, "ping");

        Assert.True(output.Parsed);
    }

    // ---- Untrusted text --------------------------------------------------------------------------------------------

    [Fact]
    public async Task Strings_AreStrippedOfControlCharacters_AndLineBreaksBecomeSpaces()
    {
        var body = Fixture("issues_opened.json").Replace(
            "Hero image is missing on the spring page",
            "Line one\\nLine\\ttwo\\u0000\\u0007\\u001b[31m red \\u202e evil\\u2066 \\u200f end");

        var output = await ReadAsync(body, "issues");

        // LF and TAB become spaces; NUL, BEL, ESC and the bidi controls (right-to-left override, isolates, marks) are dropped.
        Assert.Equal("Line one Line two[31m red  evil  end", output.IssueTitle);
        Assert.DoesNotContain(output.IssueTitle!, c => char.IsControl(c) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069' or '\u200e' or '\u200f');
    }

    // Unicode tag characters (U+E0000 to U+E007F) render as nothing but some models read them as hidden instructions.
    // In UTF-16 each is a surrogate pair, so the escaped JSON below carries pairs, as GitHub would.
    [Fact]
    public async Task Strings_AreStrippedOfUnicodeTagCharacters_AndTextAroundThemIsKept()
    {
        var body = Fixture("issues_opened.json").Replace(
            "Hero image is missing on the spring page",
            "before\\udb40\\udc00\\udb40\\udc01\\udb40\\udc41\\udb40\\udc7fafter");

        var output = await ReadAsync(body, "issues");

        Assert.Equal("beforeafter", output.IssueTitle);
    }

    [Theory]
    [InlineData("\U000E0000", true)]
    [InlineData("\U000E0041", true)]
    [InlineData("\U000E007F", true)]
    [InlineData("\U000E0080", false)]
    [InlineData("\U0001F600", false)]
    public void Clean_UnicodeTagRange_StrippedOnlyInsideTheRange(string character, bool stripped)
    {
        var cleaned = WebhookEventReader.Clean("a" + character + "b", 256);

        Assert.Equal(stripped ? "ab" : "a" + character + "b", cleaned);
    }

    // The cap counts what is kept, so a run of tag characters cannot use up the length that real text needs.
    [Fact]
    public void Clean_TagCharactersDoNotCountTowardsTheLength()
    {
        var cleaned = WebhookEventReader.Clean(string.Concat(Enumerable.Repeat("\U000E0041", 50)) + "abc", 3);

        Assert.Equal("abc", cleaned);
    }

    [Fact]
    public async Task Strings_AreBounded()
    {
        var long300 = new string('a', 300);
        var body = Fixture("issues_opened.json").Replace("Hero image is missing on the spring page", long300);

        var output = await ReadAsync(body, "issues");

        Assert.Equal(256, output.IssueTitle!.Length);
    }

    [Fact]
    public async Task Truncation_NeverSplitsASurrogatePair()
    {
        // 255 letters then a 2-code-unit emoji: a cut at 256 would leave half a pair.
        var title = new string('a', 255) + "\\ud83d\\ude00";
        var body = Fixture("issues_opened.json").Replace("Hero image is missing on the spring page", title);

        var output = await ReadAsync(body, "issues");

        Assert.Equal(255, output.IssueTitle!.Length);
        Assert.All(output.IssueTitle, c => Assert.False(char.IsSurrogate(c)));
    }

    [Fact]
    public async Task Strings_WithOnlyControlCharacters_BecomeNull()
    {
        var body = Fixture("issues_opened.json").Replace("Hero image is missing on the spring page", "\\u0000\\n  \\t");

        var output = await ReadAsync(body, "issues");

        Assert.Null(output.IssueTitle);
    }

    [Theory]
    [InlineData("fixture-owner/fixture-repo", "fixture-owner/fixture-repo")]
    [InlineData("fixture-owner/fixture-repo\\n", null)]
    [InlineData("../fixture-repo", null)]
    [InlineData("fixture-owner/..", null)]
    [InlineData("a/b/c", null)]
    [InlineData("no-slash", null)]
    [InlineData("-bad/fixture-repo", null)]
    [InlineData("fixture owner/fixture-repo", null)]
    [InlineData("fixture-owner/fixture repo", null)]
    [InlineData("", null)]
    public async Task Repository_IsValidatedAsOwnerSlashName(string fullName, string? expected)
    {
        var body = Fixture("release_published.json").Replace("\"full_name\": \"fixture-owner/fixture-repo\"", $"\"full_name\": \"{fullName}\"");

        var output = await ReadAsync(body, "release");

        Assert.Equal(expected, output.Repository);
    }

    [Theory]
    [InlineData("fixture-user", "fixture-user")]
    [InlineData("github-actions[bot]", "github-actions[bot]")]
    [InlineData("fixture_user", "fixture_user")]
    [InlineData("<script>alert(1)</script>", null)]
    [InlineData("a b", null)]
    [InlineData("name\\n", null)]
    [InlineData("-leading", null)]
    [InlineData("[bot]", null)]
    public async Task Sender_IsAcceptedOnlyAsALogin(string login, string? expected)
    {
        var body = Fixture("release_published.json").Replace("\"sender\": { \"login\": \"fixture-user\"", $"\"sender\": {{ \"login\": \"{login}\"");

        var output = await ReadAsync(body, "release");

        Assert.Equal(expected, output.Sender);
    }

    [Theory]
    [InlineData("completed", "completed")]
    [InlineData("in_progress", "in_progress")]
    [InlineData("<b>x</b>", null)]
    [InlineData("has space", null)]
    [InlineData("UPPER", null)]
    public async Task ActionStatusAndConclusion_AreSingleWordTokens(string word, string? expected)
    {
        var body = Fixture("workflow_run_completed.json")
            .Replace("\"action\": \"completed\"", $"\"action\": \"{word}\"")
            .Replace("\"status\": \"completed\"", $"\"status\": \"{word}\"")
            .Replace("\"conclusion\": \"failure\"", $"\"conclusion\": \"{word}\"");

        var output = await ReadAsync(body, "workflow_run");

        Assert.Equal(expected, output.Action);
        Assert.Equal(expected, output.Status);
        Assert.Equal(expected, output.Conclusion);
    }

    // Outputs are bound into later steps, which may call something with them: only plain github.com addresses inside the
    // event's own repository get through.
    [Theory]
    [InlineData("https://github.com/fixture-owner/fixture-repo/releases/tag/v1.2.0", true)]
    [InlineData("https://GitHub.com/Fixture-Owner/Fixture-Repo/releases/tag/v1.2.0", true)]
    [InlineData("http://github.com/fixture-owner/fixture-repo/releases/tag/v1.2.0", false)]
    [InlineData("https://evil.example/fixture-owner/fixture-repo/releases/tag/v1.2.0", false)]
    [InlineData("https://github.com.evil.example/fixture-owner/fixture-repo/x", false)]
    [InlineData("https://user:pw@github.com/fixture-owner/fixture-repo/x", false)]
    [InlineData("https://github.com:8443/fixture-owner/fixture-repo/x", false)]
    [InlineData("https://github.com/other-owner/other-repo/releases/tag/v1", false)]
    [InlineData("https://github.com/fixture-owner/fixture-repository/x", false)]
    [InlineData("https://github.com/fixture-owner/fixture-repo/x y", false)]
    [InlineData("https://github.com/fixture-owner/fixture-repo/../../other-owner/other-repo/x", false)]
    [InlineData("https://github.com/fixture-owner/fixture-repo/%2e%2e/%2e%2e/other-owner/other-repo/x", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("//github.com/fixture-owner/fixture-repo/x", false)]
    [InlineData("/fixture-owner/fixture-repo/x", false)]
    public async Task Urls_AreAcceptedOnlyWhenPlainGitHubAddressesInsideTheRepository(string url, bool accepted)
    {
        var body = Fixture("release_published.json").Replace("https://github.com/fixture-owner/fixture-repo/releases/tag/v1.2.0", url);

        var output = await ReadAsync(body, "release");

        Assert.Equal(accepted, output.ReleaseUrl is not null);
        if (accepted)
        {
            Assert.StartsWith("https://github.com/", output.ReleaseUrl, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Urls_WithoutAValidRepository_AreDropped()
    {
        var body = Fixture("release_published.json").Replace("\"full_name\": \"fixture-owner/fixture-repo\"", "\"full_name\": \"bad\"");

        var output = await ReadAsync(body, "release");

        Assert.Null(output.Repository);
        Assert.Null(output.ReleaseUrl);
    }

    [Fact]
    public async Task Urls_OverTheLengthCap_AreDropped()
    {
        var url = "https://github.com/fixture-owner/fixture-repo/releases/tag/" + new string('a', 600);
        var body = Fixture("release_published.json").Replace("https://github.com/fixture-owner/fixture-repo/releases/tag/v1.2.0", url);

        var output = await ReadAsync(body, "release");

        Assert.Null(output.ReleaseUrl);
    }

    [Fact]
    public async Task Labels_AreCommaSeparated_CommasInsideANameBecomeSpaces_AndTheListIsBounded()
    {
        var labels = string.Join(',', Enumerable.Range(0, 120).Select(i => $"{{\"name\":\"l{i}\"}}"));
        var body = Fixture("issues_opened.json").Replace(
            "\"labels\": [",
            $"\"labels\": [ {{\"name\":\"a,b\"}}, {{\"name\":42}}, \"text\", {{\"name\":\"\"}}, {labels}, ");

        // The fixture's own two labels now trail the injected ones; the injected list alone is over the cap.
        var output = await ReadAsync(body, "issues");

        var parts = output.Labels!.Split(',');
        Assert.Equal("a b", parts[0]);
        Assert.Equal(100, parts.Length);
        Assert.DoesNotContain(parts, p => p.Length == 0);
    }

    [Fact]
    public async Task Labels_Empty_IsNull()
    {
        var body = System.Text.RegularExpressions.Regex.Replace(Fixture("issues_opened.json"), "\"labels\": \\[.*?\\],", "\"labels\": [],", System.Text.RegularExpressions.RegexOptions.Singleline);

        var output = await ReadAsync(body, "issues");

        Assert.Null(output.Labels);
    }

    // ---- Wrong-shaped fields ---------------------------------------------------------------------------------------

    [Fact]
    public async Task WrongShapedFields_AreNullNotACrash()
    {
        const string body = """
            {"action":5,"release":"x","repository":[1],"sender":"y"}
            """;

        var output = await ReadAsync(body, "release");

        Assert.True(output.Parsed);
        Assert.Equal("release", output.Event);
        Assert.Null(output.Action);
        Assert.Null(output.ReleaseTag);
        Assert.Null(output.Repository);
        Assert.Null(output.Sender);
        Assert.Null(output.Prerelease);
    }

    [Fact]
    public async Task WrongTypedScalars_AreNull()
    {
        const string body = """
            {"action":"published","release":{"tag_name":7,"name":["a"],"draft":"true","prerelease":1,"html_url":{}}}
            """;

        var output = await ReadAsync(body, "release");

        Assert.Null(output.ReleaseTag);
        Assert.Null(output.ReleaseName);
        Assert.Null(output.Draft);
        Assert.Null(output.Prerelease);
        Assert.Null(output.ReleaseUrl);
    }

    [Theory]
    [InlineData("\"id\": 7700112233", "\"id\": \"7700112233\"")]
    [InlineData("\"id\": 7700112233", "\"id\": -5")]
    [InlineData("\"id\": 7700112233", "\"id\": 0")]
    [InlineData("\"id\": 7700112233", "\"id\": 1.5")]
    [InlineData("\"id\": 7700112233", "\"id\": 99999999999999999999")]
    public async Task RunId_MustBeAPositiveWholeNumber(string original, string replacement)
    {
        var output = await ReadAsync(Fixture("workflow_run_completed.json").Replace(original, replacement), "workflow_run");

        Assert.Null(output.RunId);
    }

    [Theory]
    [InlineData("\"number\": 17", "\"number\": \"17\"")]
    [InlineData("\"number\": 17", "\"number\": 0")]
    [InlineData("\"number\": 17", "\"number\": -1")]
    [InlineData("\"number\": 17", "\"number\": 3000000000")]
    public async Task IssueNumber_MustBeAPositiveInt(string original, string replacement)
    {
        var output = await ReadAsync(Fixture("issues_opened.json").Replace(original, replacement), "issues");

        Assert.Null(output.IssueNumber);
    }

    [Fact]
    public async Task MissingParts_AreNull()
    {
        var output = await ReadAsync("""{"action":"opened"}""", "issues");

        Assert.True(output.Parsed);
        Assert.Equal("opened", output.Action);
        Assert.Null(output.Repository);
        Assert.Null(output.Sender);
        Assert.Null(output.IssueNumber);
        Assert.Null(output.IssueTitle);
        Assert.Null(output.Labels);
    }

    // ---- Nothing secret appears ------------------------------------------------------------------------------------

    [Theory]
    [InlineData("release_published.json", "release")]
    [InlineData("workflow_run_completed.json", "workflow_run")]
    [InlineData("issues_opened.json", "issues")]
    [InlineData("ping.json", "ping")]
    public async Task Outputs_NeverHoldTheBodyTheSignatureTheDeliveryIdOrOtherHeaders(string fixture, string eventName)
    {
        var (result, context) = await RunRawAsync(Fixture(fixture), HeadersFor(eventName));
        var output = Assert.IsType<ReadWebhookEventOutput>(result.OutputData);

        var text = AllText(output, context);
        Assert.DoesNotContain(SignatureSentinel, text, StringComparison.Ordinal);
        Assert.DoesNotContain("deadbeef", text, StringComparison.Ordinal);
        Assert.DoesNotContain(DeliverySentinel, text, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL-TOKEN", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer", text, StringComparison.Ordinal);

        // Free text from the body that is not an output field must not leak in either.
        Assert.DoesNotContain("Fixture release notes.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Fixture issue text.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Fixture commit message", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Keep it logically awesome.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("example.invalid", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulRead_LogsNothing()
    {
        var (_, context) = await RunRawAsync(Fixture("release_published.json"), HeadersFor("release"));

        Assert.Empty(context.LogEntries);
    }

    [Fact]
    public async Task EveryFailurePath_ReturnsAFixedWarning_ThatCarriesNoInput()
    {
        var cases = new (string? Body, string? Headers)[]
        {
            (null, HeadersFor("release")),
            ("not json", HeadersFor("release")),
            (Fixture("release_published.json"), HeadersFor(null)),
            (Fixture("release_published.json"), HeadersFor("push")),
            (Fixture("release_published.json"), "SENTINEL-HEADERS-TEXT"),
            ("""{"SENTINEL-NAME":1,"SENTINEL-NAME":2}""", HeadersFor("release")),
        };

        foreach (var (body, headers) in cases)
        {
            var (output, context) = await ReadEmptyAsync(body, headers);
            var text = AllText(output, context);
            Assert.DoesNotContain("SENTINEL", text, StringComparison.Ordinal);
            Assert.DoesNotContain(SignatureSentinel, text, StringComparison.Ordinal);
            Assert.DoesNotContain(DeliverySentinel, text, StringComparison.Ordinal);
            Assert.DoesNotContain("push", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Cancellation_IsNotSwallowedIntoAnEmptyResult()
    {
        // The action does no I/O, so a cancelled token is simply ignored; this pins that it neither throws nor fakes a result.
        var action = new ReadWebhookEventAction(new ActionInfrastructure(Substitute.For<IEditableModelResolver>()));
        var context = new ActionContext
        {
            AutomationId = Guid.NewGuid(),
            RunId = Guid.NewGuid(),
            StepId = Guid.NewGuid(),
            ActionAlias = action.Alias,
            Settings = new ReadWebhookEventSettings { Body = """{"zen":"z"}""", Headers = HeadersFor("ping") },
            Action = action,
            BindingData = new Dictionary<string, object?>(),
        };
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var result = await action.ExecuteAsync(context, cts.Token);

        Assert.Equal("ping", Assert.IsType<ReadWebhookEventOutput>(result.OutputData).Event);
    }
}
