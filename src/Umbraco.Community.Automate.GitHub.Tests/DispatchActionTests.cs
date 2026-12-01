using System.Net;
using System.Text.Json;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Actions;
using Umbraco.Community.Automate.GitHub.Connection;

namespace Umbraco.Community.Automate.GitHub.Tests;

public class DispatchActionTests
{
    private static DispatchWorkflowAction Workflow(ActionRig rig) => new(rig.Infrastructure, rig.Scopes);

    private static RepositoryDispatchAction RepoDispatch(ActionRig rig) => new(rig.Infrastructure, rig.Scopes);

    private static RecordingHandler Respond(HttpStatusCode code, string body = "") =>
        new((_, _) => Task.FromResult(RecordingHandler.Json(code, body)));

    private static List<Umbraco.Automate.Core.Actions.BuiltIn.HttpRequestKeyValue> Rows(params (string Key, string Value)[] rows) =>
        rows.Select(r => new Umbraco.Automate.Core.Actions.BuiltIn.HttpRequestKeyValue { Key = r.Key, Value = r.Value }).ToList();

    private static DispatchWorkflowSettings Settings(params (string Key, string Value)[] inputs) =>
        new() { Repository = "PascalA94/sandbox", Workflow = "sandbox.yml", Ref = "main", Inputs = Rows(inputs) };

    [Fact]
    public async Task Workflow_Inline_Success_StatusSent_WithRunId()
    {
        var rig = new ActionRig(Respond(HttpStatusCode.OK, """{"workflow_run_id":77,"html_url":"https://github.com/PascalA94/sandbox/actions/runs/77"}"""));

        var result = await rig.RunAsync(Workflow(rig), Settings(("note", "hello"), ("count", "3"), ("flag", "true")));

        Assert.Equal(ActionResultStatus.Success, result.Status);
        var output = Assert.IsType<DispatchOutput>(result.OutputData);
        Assert.Equal("Sent", output.Status);
        Assert.Equal(77, output.RunId);
        Assert.Equal("https://github.com/PascalA94/sandbox/actions/runs/77", output.RunUrl);
        var request = Assert.Single(rig.Handler.Requests);
        using var body = JsonDocument.Parse(request.Body!);
        var inputs = body.RootElement.GetProperty("inputs");
        Assert.Equal("hello", inputs.GetProperty("note").GetString());
        Assert.Equal("3", inputs.GetProperty("count").GetString());
        Assert.Equal("true", inputs.GetProperty("flag").GetString());
    }

    // Spike S2 / design C7: with no run id in the answer the outputs are null, not a failure.
    [Fact]
    public async Task Workflow_RunIdNull_WhenGitHubReturnsNone()
    {
        var rig = new ActionRig(Respond(HttpStatusCode.NoContent));

        var result = await rig.RunAsync(Workflow(rig), Settings());

        var output = Assert.IsType<DispatchOutput>(result.OutputData);
        Assert.Equal("Sent", output.Status);
        Assert.Null(output.RunId);
        Assert.Null(output.RunUrl);
    }

    [Fact]
    public async Task Workflow_Coalesced_FirstQueued_ThenJoined_SameBatchId_OneRequest()
    {
        var rig = new ActionRig(Respond(HttpStatusCode.NoContent));
        rig.Connection = new GitHubConnectionSettings { CredentialName = ClientRig.Credential, CoalesceSeconds = 60, MaxWaitSeconds = 300 };

        var first = Assert.IsType<DispatchOutput>((await rig.RunAsync(Workflow(rig), Settings())).OutputData);
        rig.Client.Time.Advance(TimeSpan.FromSeconds(10));
        var second = Assert.IsType<DispatchOutput>((await rig.RunAsync(Workflow(rig), Settings())).OutputData);

        Assert.Equal("Queued", first.Status);
        Assert.Equal("Joined", second.Status);
        Assert.Equal(first.BatchId, second.BatchId);
        Assert.Empty(rig.Handler.Requests);

        rig.Client.Time.Advance(TimeSpan.FromSeconds(61));
        await Until(() => rig.Handler.Requests.Count == 1);
        await rig.Dispatcher.WhenIdleAsync();
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task Workflow_Coalesced_DifferentInputs_AreDifferentBatches()
    {
        var rig = new ActionRig(Respond(HttpStatusCode.NoContent));
        rig.Connection = new GitHubConnectionSettings { CredentialName = ClientRig.Credential, CoalesceSeconds = 60, MaxWaitSeconds = 300 };

        var a = Assert.IsType<DispatchOutput>((await rig.RunAsync(Workflow(rig), Settings(("note", "a")))).OutputData);
        var b = Assert.IsType<DispatchOutput>((await rig.RunAsync(Workflow(rig), Settings(("note", "b")))).OutputData);

        Assert.NotEqual(a.BatchId, b.BatchId);
        Assert.Equal("Queued", b.Status);
    }

    [Theory]
    [InlineData("not-a-repo")]
    [InlineData("a/b/c")]
    [InlineData("")]
    public async Task Workflow_BadRepository_FailsValidation_WithNoRequest(string repository)
    {
        var rig = new ActionRig();
        var settings = Settings();
        settings.Repository = repository;

        var result = await rig.RunAsync(Workflow(rig), settings);

        Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task Workflow_RepositoryNotAllowed_FailsConfiguration_WithNoRequest_EvenWhenCoalesced()
    {
        var rig = new ActionRig();
        rig.Connection = new GitHubConnectionSettings { CredentialName = ClientRig.Credential, CoalesceSeconds = 60 };
        var settings = Settings();
        settings.Repository = "someone/else";

        var result = await rig.RunAsync(Workflow(rig), settings);

        Assert.Equal(StepRunErrorCategory.ConfigurationError, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Theory]
    [InlineData("bad name", "bad name")]
    [InlineData("", "")]
    [InlineData("a", "a")]
    public async Task Workflow_BadInputs_FailValidation_WithNoRequest(string first, string second)
    {
        var rig = new ActionRig();

        var result = await rig.RunAsync(Workflow(rig), Settings((first, "1"), (second, "2")));

        Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        Assert.Null(result.Exception!.InnerException);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task Workflow_NoConnection_FailsConfiguration()
    {
        var rig = new ActionRig();
        var result = await rig.RunAsync(Workflow(rig), Settings(), noConnection: true);
        Assert.Equal(StepRunErrorCategory.ConfigurationError, result.ErrorCategory);
    }

    [Fact]
    public async Task Workflow_GitHubRefusesToken_FailsAuthentication_WithoutLeaking()
    {
        var rig = new ActionRig(Respond(HttpStatusCode.Unauthorized, $$"""{"message":"{{ClientRig.Token}}"}"""));

        var result = await rig.RunAsync(Workflow(rig), Settings());

        Assert.Equal(StepRunErrorCategory.Authentication, result.ErrorCategory);
        Assert.DoesNotContain(ClientRig.Token, result.Exception!.Message);
        Assert.Null(result.Exception.InnerException);
        Assert.DoesNotContain(rig.LogMessages, m => m.Contains(ClientRig.Token));
    }

    [Fact]
    public async Task RepositoryDispatch_Inline_Success_SendsPayload()
    {
        var rig = new ActionRig(Respond(HttpStatusCode.NoContent));

        var result = await rig.RunAsync(RepoDispatch(rig), new RepositoryDispatchSettings { Repository = "PascalA94/sandbox", EventType = "automate-test", ClientPayload = Rows(("page", "Home")) });

        Assert.Equal(ActionResultStatus.Success, result.Status);
        var output = Assert.IsType<RepositoryDispatchOutput>(result.OutputData);
        Assert.Equal("Sent", output.Status);
        var request = Assert.Single(rig.Handler.Requests);
        Assert.Equal("https://api.github.com/repos/PascalA94/sandbox/dispatches", request.Uri.ToString());
    }

    [Fact]
    public async Task RepositoryDispatch_Coalesced_IdenticalPayloads_Join()
    {
        var rig = new ActionRig(Respond(HttpStatusCode.NoContent));
        rig.Connection = new GitHubConnectionSettings { CredentialName = ClientRig.Credential, CoalesceSeconds = 60 };
        var settings = new RepositoryDispatchSettings { Repository = "PascalA94/sandbox", EventType = "automate-test", ClientPayload = [] };

        var first = Assert.IsType<RepositoryDispatchOutput>((await rig.RunAsync(RepoDispatch(rig), settings)).OutputData);
        var second = Assert.IsType<RepositoryDispatchOutput>((await rig.RunAsync(RepoDispatch(rig), settings)).OutputData);

        Assert.Equal("Queued", first.Status);
        Assert.Equal("Joined", second.Status);
        Assert.Equal(first.BatchId, second.BatchId);
    }

    [Theory]
    [InlineData("bad event!", 0)]
    [InlineData("ok", 11)]
    public async Task RepositoryDispatch_BadInput_FailsValidation_WithNoRequest(string eventType, int properties)
    {
        var rig = new ActionRig();

        var result = await rig.RunAsync(RepoDispatch(rig), new RepositoryDispatchSettings { Repository = "PascalA94/sandbox", EventType = eventType, ClientPayload = Rows(Enumerable.Range(0, properties).Select(i => ($"k{i}", "v")).ToArray()) });

        Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out.");
            await Task.Delay(5);
        }
    }
}
