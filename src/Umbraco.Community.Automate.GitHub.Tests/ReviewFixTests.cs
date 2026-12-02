using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Umbraco.Automate.Core.Actions;
using Umbraco.Automate.Core.Actions.BuiltIn;
using Umbraco.Automate.Core.Connections;
using Umbraco.Automate.Core.Notifications;
using Umbraco.Automate.Core.Settings;
using Umbraco.Cms.Core.Events;
using Umbraco.Community.Automate.GitHub.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Coalescing;
using Umbraco.Community.Automate.GitHub.Configuration;
using Umbraco.Community.Automate.GitHub.Connection;
using Umbraco.Community.Automate.GitHub.Credentials;
using Umbraco.Community.Automate.GitHub.Dedupe;

namespace Umbraco.Community.Automate.GitHub.Tests;

/// <summary>Tests for the two whole-branch reviews of the first build: one test per finding that was fixed.</summary>
public class ReviewFixTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    private static ActionRig RigWithDedupe(RecordingHandler handler, DedupeCache? cache = null)
    {
        var rig = new ActionRig(handler);
        UseDedupe(rig, rig.Client.Client(), cache ?? new DedupeCache(rig.Client.Time, Microsoft.Extensions.Options.Options.Create(rig.Client.Options)));
        return rig;
    }

    private static void UseDedupe(ActionRig rig, IGitHubClient client, DedupeCache cache)
    {
        var services = new ServiceCollection();
        services.AddSingleton(client);
        services.AddSingleton(cache);
        rig.UseServices(services);
    }

    private static string Pad(int chars) => new('x', chars);

    // ---- Large answers (QA 1 and 2, security S6) --------------------------------------------------------------

    [Fact]
    public async Task CreateIssue_AnswerOverSixtyFourKilobytes_StillSucceeds()
    {
        var json = $$"""{"number":9,"html_url":"https://github.com/PascalA94/sandbox/issues/9","body":"{{Pad(62_000)}}","meta":"{{Pad(4_500)}}"}""";
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, json))));

        var result = await rig.RunAsync(new CreateIssueAction(rig.Infrastructure, rig.Scopes), new CreateIssueSettings { Repository = "PascalA94/sandbox", Title = "t", Body = Pad(60_000) });

        Assert.Equal(ActionResultStatus.Success, result.Status);
        Assert.Equal(9, Assert.IsType<IssueOutput>(result.OutputData).Number);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task AddComment_AnswerOverSixtyFourKilobytes_StillSucceeds()
    {
        var json = $$"""{"id":5,"html_url":"https://github.com/PascalA94/sandbox/issues/1#issuecomment-5","body":"{{Pad(70_000)}}"}""";
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, json))));

        var result = await rig.RunAsync(new AddIssueCommentAction(rig.Infrastructure, rig.Scopes), new AddIssueCommentSettings { Repository = "PascalA94/sandbox", IssueNumber = "1", Body = "c" });

        Assert.Equal(ActionResultStatus.Success, result.Status);
        Assert.Equal(5, Assert.IsType<CommentOutput>(result.OutputData).CommentId);
    }

    [Fact]
    public async Task GetRun_AnswerOverSixtyFourKilobytes_StillSucceeds()
    {
        var json = $$"""{"status":"completed","conclusion":"success","html_url":"https://github.com/PascalA94/sandbox/actions/runs/7","padding":"{{Pad(70_000)}}"}""";
        var rig = new ClientRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, json))));

        var run = await rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default);

        Assert.Equal("completed", run.Status);
    }

    [Fact]
    public async Task PutFile_Overwrite_ExistingFileOf200Kilobytes_SendsTheSha()
    {
        var existing = $$"""{"sha":"{{Sha}}","content":"{{Pad(200_000)}}","encoding":"base64"}""";
        var rig = new ClientRig(new RecordingHandler((request, _) => Task.FromResult(request.Method == HttpMethod.Get
            ? RecordingHandler.Json(HttpStatusCode.OK, existing)
            : RecordingHandler.Json(HttpStatusCode.OK, """{"commit":{"sha":"89abcdef0123456789abcdef0123456789abcdef"}}"""))));

        await rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "content/home.json", "main", "x", "msg", overwrite: true, default);

        using var put = JsonDocument.Parse(rig.Handler.Requests.Last().Body!);
        Assert.Equal(Sha, put.RootElement.GetProperty("sha").GetString());
    }

    [Fact]
    public async Task PutFile_Overwrite_ExistingEntryWithNoSha_FailsWithoutSendingThePut()
    {
        var rig = new ClientRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, "[]"))));

        var ex = await Assert.ThrowsAsync<GitHubException>(() =>
            rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "content", "main", "x", "msg", overwrite: true, default));

        Assert.Equal(StepRunErrorCategory.InvalidResponse, ex.Category);
        Assert.Single(rig.Handler.Requests);
    }

    // ---- Dedupe (QA 3, security S4) ---------------------------------------------------------------------------

    [Fact]
    public async Task CreateIssue_ConcurrentRunsWithOneKey_PostOnce()
    {
        var rig = RigWithDedupe(new RecordingHandler(async (_, _) =>
        {
            await Task.Delay(100);
            return RecordingHandler.Json(HttpStatusCode.Created, """{"number":3,"html_url":"https://github.com/PascalA94/sandbox/issues/3"}""");
        }));
        var settings = new CreateIssueSettings { Repository = "PascalA94/sandbox", Title = "Build failed", DedupeKey = "site-build-failed" };

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => rig.RunAsync(new CreateIssueAction(rig.Infrastructure, rig.Scopes), settings))));

        Assert.All(results, r => Assert.Equal(ActionResultStatus.Success, r.Status));
        Assert.Single(rig.Handler.Requests);
        Assert.Equal(19, results.Count(r => ((IssueOutput)r.OutputData!).Duplicate));
    }

    [Fact]
    public async Task CreateIssue_FirstCallFails_NextCallWithTheSameKeyPostsAgain()
    {
        var calls = 0;
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(++calls == 1
            ? RecordingHandler.Json(HttpStatusCode.InternalServerError, "{}")
            : RecordingHandler.Json(HttpStatusCode.Created, """{"number":4,"html_url":"https://github.com/PascalA94/sandbox/issues/4"}"""))));
        var settings = new CreateIssueSettings { Repository = "PascalA94/sandbox", Title = "t", DedupeKey = "k" };

        var first = await rig.RunAsync(new CreateIssueAction(rig.Infrastructure, rig.Scopes), settings);
        var second = await rig.RunAsync(new CreateIssueAction(rig.Infrastructure, rig.Scopes), settings);

        Assert.Equal(ActionResultStatus.Failed, first.Status);
        Assert.Equal(ActionResultStatus.Success, second.Status);
        Assert.False(((IssueOutput)second.OutputData!).Duplicate);
        Assert.Equal(2, rig.Handler.Requests.Count);
    }

    [Fact]
    public async Task CreateIssue_DedupeHit_StillChecksTheCredentialAndAllowList()
    {
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, """{"number":3,"html_url":"https://github.com/PascalA94/sandbox/issues/3"}"""))));
        var cache = new DedupeCache(rig.Client.Time, Microsoft.Extensions.Options.Options.Create(rig.Client.Options));
        UseDedupe(rig, rig.Client.Client(), cache);
        var settings = new CreateIssueSettings { Repository = "PascalA94/sandbox", Title = "t", DedupeKey = "k" };
        await rig.RunAsync(new CreateIssueAction(rig.Infrastructure, rig.Scopes), settings);

        // The credential is changed after the first run: the same key must not skip the check.
        var revoked = Substitute.For<IGitHubClient>();
        revoked.When(c => c.Preflight(Arg.Any<string>(), Arg.Any<RepositoryRef>())).Do(_ => throw new GitHubException(StepRunErrorCategory.ConfigurationError, "The repository is not on this credential's allowed repositories list."));
        UseDedupe(rig, revoked, cache);
        var second = await rig.RunAsync(new CreateIssueAction(rig.Infrastructure, rig.Scopes), settings);

        Assert.Equal(StepRunErrorCategory.ConfigurationError, second.ErrorCategory);
        await revoked.DidNotReceiveWithAnyArgs().CreateIssueAsync(default!, default!, default!, default, default!, default!, default);
    }

    [Fact]
    public async Task AddComment_DedupeHit_StillChecksTheCredentialAndAllowList()
    {
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, """{"id":8,"html_url":"https://github.com/PascalA94/sandbox/issues/1#issuecomment-8"}"""))));
        var cache = new DedupeCache(rig.Client.Time, Microsoft.Extensions.Options.Options.Create(rig.Client.Options));
        UseDedupe(rig, rig.Client.Client(), cache);
        var settings = new AddIssueCommentSettings { Repository = "PascalA94/sandbox", IssueNumber = "1", Body = "c", DedupeKey = "k" };
        await rig.RunAsync(new AddIssueCommentAction(rig.Infrastructure, rig.Scopes), settings);

        var revoked = Substitute.For<IGitHubClient>();
        revoked.When(c => c.Preflight(Arg.Any<string>(), Arg.Any<RepositoryRef>())).Do(_ => throw new GitHubException(StepRunErrorCategory.ConfigurationError, "The repository is not on this credential's allowed repositories list."));
        UseDedupe(rig, revoked, cache);
        var second = await rig.RunAsync(new AddIssueCommentAction(rig.Infrastructure, rig.Scopes), settings);

        Assert.Equal(StepRunErrorCategory.ConfigurationError, second.ErrorCategory);
    }

    [Fact]
    public async Task CreateIssue_BlankDedupeKey_SaysSoInTheStepLog()
    {
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, """{"number":3,"html_url":"https://github.com/PascalA94/sandbox/issues/3"}"""))));

        await rig.RunAsync(new CreateIssueAction(rig.Infrastructure, rig.Scopes), new CreateIssueSettings { Repository = "PascalA94/sandbox", Title = "t", DedupeKey = "   " });

        Assert.Contains(rig.LogMessages, m => m.Contains("dedupe key", StringComparison.OrdinalIgnoreCase));
    }

    // ---- The token (QA 5) -------------------------------------------------------------------------------------

    private static ClientRig RigWithToken(string token) => new(
        new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"status":"queued"}"""))),
        new Dictionary<string, string?>
        {
            [$"{GitHubCredentialStore.Prefix}:{ClientRig.Credential}:Token"] = token,
            [$"{GitHubCredentialStore.Prefix}:{ClientRig.Credential}:AllowedRepositories"] = ClientRig.Allowed,
        });

    [Fact]
    public async Task Token_WithATrailingNewline_IsTrimmedAndUsed()
    {
        var rig = RigWithToken("github_pat_abc\n");

        await rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default);

        Assert.Equal("Bearer github_pat_abc", Assert.Single(rig.Handler.Requests).Authorization);
    }

    [Theory]
    [InlineData("github_pat_a b")]
    [InlineData("github_pat_a\nb")]
    [InlineData("github_pat_é")]
    public async Task Token_WithWhitespaceInsideOrNonAscii_IsAConfigurationError_NotARawException(string token)
    {
        var rig = RigWithToken(token);

        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default));

        Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
        Assert.Empty(rig.Handler.Requests);
    }

    // ---- putFile limits (security S1, S2) ----------------------------------------------------------------------

    [Theory]
    [InlineData(".github/workflows/deploy.yml")]
    [InlineData(".GitHub/CODEOWNERS")]
    [InlineData(".github")]
    public void Path_UnderTheDotGithubFolder_IsRefused(string path) => Assert.False(PathRules.TryNormalise(path, out _));

    [Fact]
    public void Path_WithDotGithubDeeperDown_IsStillAllowed() => Assert.True(PathRules.TryNormalise("docs/.github/notes.md", out _));

    private static ClientRig RigWithLimits(string? branches, string? prefixes)
    {
        var values = new Dictionary<string, string?>
        {
            [$"{GitHubCredentialStore.Prefix}:{ClientRig.Credential}:Token"] = ClientRig.Token,
            [$"{GitHubCredentialStore.Prefix}:{ClientRig.Credential}:AllowedRepositories"] = ClientRig.Allowed,
        };
        if (branches is not null)
        {
            values[$"{GitHubCredentialStore.Prefix}:{ClientRig.Credential}:AllowedBranches"] = branches;
        }

        if (prefixes is not null)
        {
            values[$"{GitHubCredentialStore.Prefix}:{ClientRig.Credential}:AllowedPathPrefixes"] = prefixes;
        }

        return new ClientRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"commit":{"sha":"89abcdef0123456789abcdef0123456789abcdef"}}"""))), values);
    }

    [Theory]
    [InlineData("main, content-updates", "main", true)]
    [InlineData("main, content-updates", "Content-Updates", false)]
    [InlineData("main", "release/1", false)]
    [InlineData(null, "anything", true)]
    public async Task PutFile_BranchLimit_IsEnforcedBeforeAnyRequest(string? allowed, string branch, bool expected)
    {
        var rig = RigWithLimits(allowed, null);

        var act = () => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "content/a.md", branch, "x", "msg", false, default);

        if (expected)
        {
            await act();
            Assert.Single(rig.Handler.Requests);
        }
        else
        {
            var ex = await Assert.ThrowsAsync<GitHubException>(act);
            Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
            Assert.Empty(rig.Handler.Requests);
        }
    }

    [Theory]
    [InlineData("content/", "content/a.md", true)]
    [InlineData("content", "content/a/b.md", true)]
    [InlineData("content/, data/pages", "data/pages/x.json", true)]
    [InlineData("content/", "contentx/a.md", false)]
    [InlineData("content/", "other/a.md", false)]
    [InlineData("content/", "content", false)]
    [InlineData(null, "anywhere/a.md", true)]
    public async Task PutFile_PathPrefixLimit_IsEnforcedBeforeAnyRequest(string? prefixes, string path, bool expected)
    {
        var rig = RigWithLimits(null, prefixes);

        var act = () => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, path, "main", "x", "msg", false, default);

        if (expected)
        {
            await act();
            Assert.Single(rig.Handler.Requests);
        }
        else
        {
            var ex = await Assert.ThrowsAsync<GitHubException>(act);
            Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
            Assert.Empty(rig.Handler.Requests);
        }
    }

    // ---- Frozen surface (QA 6, security S2, decisions A to D) --------------------------------------------------

    private static readonly string[] ExpectedSurface =
    [
        "community.github.addIssueComment|AddIssueCommentSettings:Repository=String,IssueNumber=String,Body=String,DedupeKey=String|CommentOutput:CommentId,Url,Duplicate",
        "community.github.createIssue|CreateIssueSettings:Repository=String,Title=String,Body=String,Labels=String,Assignees=String,DedupeKey=String|IssueOutput:Number,Url,Duplicate",
        "community.github.dispatchWorkflow|DispatchWorkflowSettings:Repository=String,Workflow=String,Ref=String,Inputs=List|DispatchOutput:Status,BatchId,RunId,RunUrl",
        "community.github.getWorkflowRun|GetWorkflowRunSettings:Repository=String,RunId=String|WorkflowRunOutput:Status,Conclusion,Completed,Url",
        "community.github.putFile|PutFileSettings:Repository=String,Path=String,Branch=String,Content=String,CommitMessage=String,Overwrite=Boolean|PutFileOutput:CommitSha,FileUrl",
        "community.github.readWebhookEvent|ReadWebhookEventSettings:Body=String,Headers=String|ReadWebhookEventOutput:Parsed,Warning,Event,Action,Repository,Sender,ReleaseTag,ReleaseName,ReleaseUrl,Prerelease,Draft,WorkflowName,RunId,RunNumber,Status,Conclusion,RunUrl,HeadBranch,IssueNumber,IssueTitle,IssueUrl,Labels",
        "community.github.repositoryDispatch|RepositoryDispatchSettings:Repository=String,EventType=String,ClientPayload=List|RepositoryDispatchOutput:Status,BatchId",
    ];

    [Fact]
    public void FrozenSurface_AliasesSettingsAndOutputs_AreUnchanged()
    {
        var actual = typeof(GitHubAssemblyMarker).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<ActionAttribute>() is not null)
            .Select(t =>
            {
                var attribute = t.GetCustomAttribute<ActionAttribute>()!;
                var generic = t.BaseType!.GetGenericArguments();
                string Props(Type type, bool withTypes) => string.Join(',', type.GetProperties().OrderBy(p => p.MetadataToken).Select(p =>
                    withTypes ? $"{p.Name}={(p.PropertyType.IsGenericType ? p.PropertyType.Name[..p.PropertyType.Name.IndexOf('`')] : p.PropertyType.Name)}" : p.Name));
                return $"{attribute.Alias}|{generic[0].Name}:{Props(generic[0], true)}|{generic[1].Name}:{Props(generic[1], false)}";
            })
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(ExpectedSurface.Order(StringComparer.Ordinal), actual);
    }

    [Fact]
    public void FrozenSurface_ConnectionAndBindings_AreUnchanged()
    {
        Assert.Equal("community.github.token", GitHubConnectionType.ConnectionAlias);
        Assert.Equal(
            ["CredentialName", "CoalesceSeconds", "MaxWaitSeconds"],
            typeof(GitHubConnectionSettings).GetProperties().OrderBy(p => p.MetadataToken).Select(p => p.Name));

        bool Bindings(Type type, string property) => type.GetProperty(property)!.GetCustomAttribute<FieldAttribute>()!.SupportsBindings;

        // A bound repository or branch would let content steer a write to another repository or branch.
        Assert.False(Bindings(typeof(PutFileSettings), nameof(PutFileSettings.Repository)));
        Assert.False(Bindings(typeof(PutFileSettings), nameof(PutFileSettings.Branch)));
        Assert.True(Bindings(typeof(PutFileSettings), nameof(PutFileSettings.Path)));
    }

    [Fact]
    public void Connection_Defaults_DispatchAtOnce() => Assert.Equal(0, new GitHubConnectionSettings().CoalesceSeconds);

    [Fact]
    public void KeyValueFields_UseAutomatesKeyValueEditor()
    {
        foreach (var (type, property) in new[] { (typeof(DispatchWorkflowSettings), "Inputs"), (typeof(RepositoryDispatchSettings), "ClientPayload") })
        {
            var info = type.GetProperty(property)!;
            Assert.Equal(typeof(List<HttpRequestKeyValue>), info.PropertyType);
            Assert.Equal("UmbracoAutomate.PropertyEditorUi.KeyValueEditor", info.GetCustomAttribute<FieldAttribute>()!.EditorUiAlias);
        }
    }

    // ---- Inputs and payload rows (QA 4) ----------------------------------------------------------------------------

    private static List<HttpRequestKeyValue> Rows(params (string Key, string? Value)[] rows) => rows.Select(r => new HttpRequestKeyValue { Key = r.Key, Value = r.Value }).ToList();

    [Fact]
    public void InputRows_ABoundValueStaysOneValue_AndNeverAddsOrReplacesAKey()
    {
        var inputs = InputRules.InputsFromRows(Rows(("env", "staging"), ("page", "x\",\"env\":\"production")));

        Assert.Equal("staging", inputs["env"]);
        Assert.Equal("x\",\"env\":\"production", inputs["page"]);
        Assert.Equal(2, inputs.Count);
    }

    [Theory]
    [InlineData("env", "env")]
    [InlineData("env", "ENV")]
    public void InputRows_DuplicateNames_AreRefused(string a, string b)
    {
        var ex = Assert.Throws<GitHubException>(() => InputRules.InputsFromRows(Rows((a, "1"), (b, "2"))));

        Assert.Equal(StepRunErrorCategory.Validation, ex.Category);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("a/b")]
    public void InputRows_BadNames_AreRefused(string name) => Assert.Throws<GitHubException>(() => InputRules.InputsFromRows(Rows((name, "1"))));

    [Fact]
    public void InputRows_NullValue_IsSentAsEmptyText() => Assert.Equal(string.Empty, InputRules.InputsFromRows(Rows(("a", null)))["a"]);

    [Fact]
    public void PayloadRows_BuildAJsonObjectOfText()
    {
        var json = InputRules.PayloadFromRows(Rows(("page", "Home \"One\""), ("n", "3")));

        using var document = JsonDocument.Parse(json);
        Assert.Equal("Home \"One\"", document.RootElement.GetProperty("page").GetString());
        Assert.Equal("3", document.RootElement.GetProperty("n").GetString());
    }

    [Fact]
    public void Payload_WithMoreThanTenTopLevelProperties_IsRefusedWithItsOwnMessage()
    {
        var payload = JsonSerializer.Serialize(Enumerable.Range(0, 11).ToDictionary(i => $"k{i}", i => i));

        var ex = Assert.Throws<GitHubException>(() => InputRules.RepositoryDispatch("evt", payload, new GitHubOptions()));

        Assert.Equal(StepRunErrorCategory.Validation, ex.Category);
        Assert.Contains("10", ex.Message);
    }

    [Fact]
    public async Task DispatchAction_SendsTheRowsAsInputs()
    {
        var rig = new ActionRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.NoContent, string.Empty))));

        await rig.RunAsync(new DispatchWorkflowAction(rig.Infrastructure, rig.Scopes), new DispatchWorkflowSettings { Repository = "PascalA94/sandbox", Workflow = "sandbox.yml", Ref = "main", Inputs = Rows(("note", "hi")) });

        using var body = JsonDocument.Parse(Assert.Single(rig.Handler.Requests).Body!);
        Assert.Equal("hi", body.RootElement.GetProperty("inputs").GetProperty("note").GetString());
    }

    // ---- Number fields as text (decision C) ------------------------------------------------------------------------

    [Theory]
    [InlineData(" 12 ", true)]
    [InlineData("12", true)]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("0", false)]
    [InlineData("-3", false)]
    [InlineData("1.5", false)]
    [InlineData("99999999999", false)]
    public async Task AddComment_IssueNumberText_IsParsedByThePackage(string number, bool valid)
    {
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, """{"id":8,"html_url":"https://github.com/PascalA94/sandbox/issues/12#issuecomment-8"}"""))));

        var result = await rig.RunAsync(new AddIssueCommentAction(rig.Infrastructure, rig.Scopes), new AddIssueCommentSettings { Repository = "PascalA94/sandbox", IssueNumber = number, Body = "c" });

        if (valid)
        {
            Assert.Equal(ActionResultStatus.Success, result.Status);
            Assert.EndsWith("/issues/12/comments", Assert.Single(rig.Handler.Requests).Uri.AbsolutePath);
        }
        else
        {
            Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
            Assert.Empty(rig.Handler.Requests);
        }
    }

    [Theory]
    [InlineData("7", true)]
    [InlineData("", false)]
    [InlineData("run", false)]
    [InlineData("0", false)]
    public async Task GetRun_RunIdText_IsParsedByThePackage(string runId, bool valid)
    {
        var rig = new ActionRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"status":"queued"}"""))));

        var result = await rig.RunAsync(new GetWorkflowRunAction(rig.Infrastructure, rig.Scopes), new GetWorkflowRunSettings { Repository = "PascalA94/sandbox", RunId = runId });

        Assert.Equal(valid ? ActionResultStatus.Success : ActionResultStatus.Failed, result.Status);
        Assert.Equal(valid ? 1 : 0, rig.Handler.Requests.Count);
        if (!valid)
        {
            Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        }
    }

    // ---- Sent has no batch (frozen output) ---------------------------------------------------------------------

    [Fact]
    public async Task Dispatch_Sent_HasNoBatchId()
    {
        var rig = new ActionRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.NoContent, string.Empty))));

        var result = await rig.RunAsync(new DispatchWorkflowAction(rig.Infrastructure, rig.Scopes), new DispatchWorkflowSettings { Repository = "PascalA94/sandbox", Workflow = "sandbox.yml", Ref = "main" });

        Assert.Null(Assert.IsType<DispatchOutput>(result.OutputData).BatchId);
    }

    // ---- Urls, keys, options ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("https://evil@github.com/PascalA94/sandbox/issues/1")]
    [InlineData("https://github.com:8443/PascalA94/sandbox/issues/1")]
    [InlineData("https://github.com/other/repo/issues/1")]
    [InlineData("https://github.com/PascalA94/sandbox-other/issues/1")]
    [InlineData("https://gist.github.com/PascalA94/sandbox/1")]
    public async Task AnswerUrl_OutsideTheRepository_IsDropped(string url)
    {
        var rig = new ClientRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, $$"""{"number":1,"html_url":"{{url}}"}"""))));

        var issue = await rig.Client().CreateIssueAsync(ClientRig.Credential, ClientRig.Repo, "t", null, [], [], default);

        Assert.Null(issue.Url);
    }

    [Fact]
    public async Task AnswerUrl_InTheRepository_IsKept_EvenWithDifferentCase()
    {
        var rig = new ClientRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, """{"number":1,"html_url":"https://github.com/pascala94/Sandbox/issues/1"}"""))));

        var issue = await rig.Client().CreateIssueAsync(ClientRig.Credential, ClientRig.Repo, "t", null, [], [], default);

        Assert.Equal("https://github.com/pascala94/Sandbox/issues/1", issue.Url);
    }

    [Fact]
    public void CoalescingKey_UsesTheFullSha256()
    {
        var key = DispatchKey.ForWorkflow(Guid.NewGuid(), ClientRig.Repo, "sandbox.yml", "main", new Dictionary<string, string> { ["a"] = "b" });

        Assert.Matches(new Regex("[0-9A-F]{64}$"), key.Kind);
    }

    [Fact]
    public void Options_HaveUpperBounds()
    {
        var options = new GitHubOptions { TimeoutSeconds = int.MaxValue, MaxFileBytes = int.MaxValue, MaxDispatchInputs = int.MaxValue, MaxPayloadBytes = int.MaxValue, DedupeWindowMinutes = int.MaxValue };

        Assert.True(options.TimeoutSeconds <= 300);
        Assert.True(options.MaxFileBytes <= 1_048_576 * 4 || options.MaxFileBytes <= 100_000_000);
        Assert.True(options.MaxDispatchInputs <= 25);
        Assert.True(options.MaxPayloadBytes <= 65_535);
        Assert.True(options.DedupeWindowMinutes <= 1_440);
    }

    // ---- The factory and the host (QA 7) -----------------------------------------------------------------------------

    [Fact]
    public async Task EveryRequest_UsesAutomatesNoRedirectClient_AndTheFixedHost()
    {
        var rig = new ClientRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"status":"queued"}"""))));

        await rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default);

        rig.Factory.Received().CreateClient(Umbraco.Automate.Core.Constants.HttpClients.NoRedirect);
        rig.Factory.DidNotReceive().CreateClient(Arg.Is<string>(n => n != Umbraco.Automate.Core.Constants.HttpClients.NoRedirect));
        Assert.StartsWith("https://api.github.com/", Assert.Single(rig.Handler.Requests).Uri.AbsoluteUri);
    }

    // ---- The save-time name guard (QA 8) -----------------------------------------------------------------------------

    private static ConnectionSavingNotification Saving(string name)
    {
        var connection = new Umbraco.Automate.Core.Connections.Connection
        {
            Id = Guid.NewGuid(),
            Alias = "c",
            Name = "c",
            Type = GitHubConnectionType.ConnectionAlias,
            Settings = new Dictionary<string, object?> { ["credentialName"] = name },
        };
        var constructor = typeof(ConnectionSavingNotification).GetConstructors().Single();
        var args = constructor.GetParameters().Select(p => p.ParameterType == typeof(Umbraco.Automate.Core.Connections.Connection) ? (object)connection : p.ParameterType == typeof(EventMessages) ? new EventMessages() : throw new InvalidOperationException("Unexpected constructor parameter")).ToArray();
        return (ConnectionSavingNotification)constructor.Invoke(args);
    }

    [Fact]
    public void NameGuard_CanReadTheProtectedTarget() => Assert.NotNull(CredentialNameSavingHandler.TargetProperty);

    [Theory]
    [InlineData("github_pat_abc123", true)]
    [InlineData("Sandbox", true)]
    [InlineData(" sandbox", true)]
    [InlineData("$Umbraco:Automate:Secrets:x", true)]
    [InlineData("sandbox", false)]
    public void NameGuard_CancelsASaveWhoseNameIsNotAPlainName(string name, bool cancelled)
    {
        var rig = new ClientRig(new RecordingHandler());
        var handler = new CredentialNameSavingHandler(rig.Store, NullLogger<CredentialNameSavingHandler>.Instance);
        var notification = Saving(name);

        handler.Handle(notification);

        Assert.Equal(cancelled, notification.Cancel);
    }
}
