using System.Net;
using System.Text.Json;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Client;

namespace Umbraco.Community.Automate.GitHub.Tests;

public class ClientTests
{
    private static ClientRig Rig(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) => new(new RecordingHandler(respond));

    private static Task<HttpResponseMessage> Reply(HttpStatusCode code, string json = "{}") => Task.FromResult(RecordingHandler.Json(code, json));

    [Fact]
    public async Task Every_Request_Carries_Token_Version_And_Accept_And_Targets_Only_Api_Host()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.NoContent));
        await rig.Client().DispatchWorkflowAsync(ClientRig.Credential, ClientRig.Repo, "sandbox.yml", "main", new Dictionary<string, string> { ["note"] = "hi" }, default);

        var request = Assert.Single(rig.Handler.Requests);
        Assert.Equal("https://api.github.com/repos/PascalA94/sandbox/actions/workflows/sandbox.yml/dispatches", request.Uri.ToString());
        Assert.Equal($"Bearer {ClientRig.Token}", request.Authorization);
        Assert.Equal(GitHubClient.ApiVersion, request.ApiVersion);
        Assert.Equal("2026-03-10", GitHubClient.ApiVersion);
        Assert.Contains("application/vnd.github+json", request.Accept);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("main", body.RootElement.GetProperty("ref").GetString());
        Assert.Equal("hi", body.RootElement.GetProperty("inputs").GetProperty("note").GetString());
    }

    // Review Focus 1: a repository that is not on the credential's list never reaches the network.
    [Fact]
    public async Task Repository_NotOnAllowList_FailsBeforeAnyRequest()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.NoContent));
        Assert.True(RepositoryRef.TryParse("someone/else", out var other));

        var ex = await Assert.ThrowsAsync<GitHubException>(() =>
            rig.Client().DispatchWorkflowAsync(ClientRig.Credential, other, "sandbox.yml", "main", new Dictionary<string, string>(), default));

        Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task UnknownCredential_FailsBeforeAnyRequest_AndNamesNoToken()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.NoContent));
        var ex = await Assert.ThrowsAsync<GitHubException>(() =>
            rig.Client().GetWorkflowRunAsync("missing", ClientRig.Repo, 1, default));
        Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
        Assert.Empty(rig.Handler.Requests);
        Assert.DoesNotContain(ClientRig.Token, ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, StepRunErrorCategory.Authentication)]
    [InlineData(HttpStatusCode.Forbidden, StepRunErrorCategory.Authentication)]
    [InlineData(HttpStatusCode.NotFound, StepRunErrorCategory.ConfigurationError)]
    [InlineData(HttpStatusCode.Conflict, StepRunErrorCategory.Validation)]
    [InlineData(HttpStatusCode.UnprocessableEntity, StepRunErrorCategory.Validation)]
    [InlineData(HttpStatusCode.InternalServerError, StepRunErrorCategory.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadGateway, StepRunErrorCategory.ServiceUnavailable)]
    [InlineData(HttpStatusCode.MovedPermanently, StepRunErrorCategory.InvalidResponse)]
    public async Task Status_MapsToCategory_WithoutEchoingTheBody(HttpStatusCode status, StepRunErrorCategory expected)
    {
        var rig = Rig((_, _) => Reply(status, $$"""{"message":"leak-{{ClientRig.Token}}"}"""));
        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default));
        Assert.Equal(expected, ex.Category);
        Assert.Null(ex.InnerException);
        Assert.DoesNotContain("leak-", ex.Message);
        Assert.DoesNotContain(ClientRig.Token, ex.Message);
        Assert.Single(rig.Handler.Requests);
    }

    // Review Focus 5: rate limiting maps to one category and the client never retries.
    [Fact]
    public async Task RateLimit_MapsAndDoesNotRetry()
    {
        var rig = Rig((_, _) =>
        {
            var response = RecordingHandler.Json(HttpStatusCode.TooManyRequests, """{"message":"rate limit"}""");
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(42));
            return Task.FromResult(response);
        });

        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default));

        Assert.Equal(StepRunErrorCategory.RateLimiting, ex.Category);
        Assert.Contains("42", ex.Message);
        Assert.Single(rig.Handler.Requests);
    }

    [Theory]
    [InlineData("""{"message":"You have exceeded a secondary rate limit. Please wait."}""")]
    [InlineData("""{"message":"API rate limit exceeded for user."}""")]
    public async Task Forbidden_WithRateLimitMessage_IsRateLimiting(string body)
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.Forbidden, body));
        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default));
        Assert.Equal(StepRunErrorCategory.RateLimiting, ex.Category);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task Forbidden_WithRemainingZeroHeader_IsRateLimiting()
    {
        var rig = Rig((_, _) =>
        {
            var response = RecordingHandler.Json(HttpStatusCode.Forbidden, "{}");
            response.Headers.Add("X-RateLimit-Remaining", "0");
            return Task.FromResult(response);
        });
        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default));
        Assert.Equal(StepRunErrorCategory.RateLimiting, ex.Category);
    }

    [Fact]
    public async Task NetworkFailure_IsServiceUnavailable_WithNullInnerAndNoLeak()
    {
        var rig = Rig((_, _) => throw new HttpRequestException($"connect failed https://api.github.com/{ClientRig.Token}"));
        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default));
        Assert.Equal(StepRunErrorCategory.ServiceUnavailable, ex.Category);
        Assert.Null(ex.InnerException);
        Assert.DoesNotContain(ClientRig.Token, ex.Message);
    }

    [Fact]
    public async Task Timeout_IsTimeoutCategory()
    {
        var rig = Rig(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var pending = rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default);
        rig.Time.Advance(TimeSpan.FromSeconds(rig.Options.TimeoutSeconds + 1));
        var ex = await Assert.ThrowsAsync<GitHubException>(() => pending);
        Assert.Equal(StepRunErrorCategory.Timeout, ex.Category);
    }

    [Fact]
    public async Task CallerCancellation_Escapes_AsCancellation()
    {
        using var cts = new CancellationTokenSource();
        var rig = Rig(async (_, ct) =>
        {
            await cts.CancelAsync();
            ct.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, cts.Token));
    }

    [Fact]
    public async Task DispatchWorkflow_204_GivesNullRunId()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.NoContent, ""));
        var result = await rig.Client().DispatchWorkflowAsync(ClientRig.Credential, ClientRig.Repo, "sandbox.yml", "main", new Dictionary<string, string>(), default);
        Assert.Null(result.RunId);
        Assert.Null(result.RunUrl);
    }

    [Fact]
    public async Task DispatchWorkflow_ReadsRunId_WhenGitHubReturnsOne()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.OK, """{"workflow_run_id":123456,"run_url":"https://api.github.com/repos/PascalA94/sandbox/actions/runs/123456","html_url":"https://github.com/PascalA94/sandbox/actions/runs/123456"}"""));
        var result = await rig.Client().DispatchWorkflowAsync(ClientRig.Credential, ClientRig.Repo, "sandbox.yml", "main", new Dictionary<string, string>(), default);
        Assert.Equal(123456, result.RunId);
        Assert.Equal("https://github.com/PascalA94/sandbox/actions/runs/123456", result.RunUrl);
    }

    [Theory]
    [InlineData("../x.yml")]
    [InlineData("a/b.yml")]
    [InlineData("")]
    [InlineData("a b.yml")]
    [InlineData("x.yml?ref=evil")]
    public async Task DispatchWorkflow_BadWorkflowName_FailsBeforeAnyRequest(string workflow)
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.NoContent));
        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().DispatchWorkflowAsync(ClientRig.Credential, ClientRig.Repo, workflow, "main", new Dictionary<string, string>(), default));
        Assert.Equal(StepRunErrorCategory.Validation, ex.Category);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task DispatchWorkflow_TooManyInputs_FailsBeforeAnyRequest()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.NoContent));
        var inputs = Enumerable.Range(0, rig.Options.MaxDispatchInputs + 1).ToDictionary(i => $"k{i}", i => "v");
        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().DispatchWorkflowAsync(ClientRig.Credential, ClientRig.Repo, "sandbox.yml", "main", inputs, default));
        Assert.Equal(StepRunErrorCategory.Validation, ex.Category);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task RepositoryDispatch_SendsEventTypeAndPayload_AndRejectsOversizeOrNonObject()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.NoContent));
        await rig.Client().RepositoryDispatchAsync(ClientRig.Credential, ClientRig.Repo, "automate-test", """{"page":"Home"}""", default);
        var request = Assert.Single(rig.Handler.Requests);
        Assert.Equal("https://api.github.com/repos/PascalA94/sandbox/dispatches", request.Uri.ToString());
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("automate-test", body.RootElement.GetProperty("event_type").GetString());
        Assert.Equal("Home", body.RootElement.GetProperty("client_payload").GetProperty("page").GetString());

        var big = "{\"x\":\"" + new string('a', rig.Options.MaxPayloadBytes) + "\"}";
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().RepositoryDispatchAsync(ClientRig.Credential, ClientRig.Repo, "e", big, default));
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().RepositoryDispatchAsync(ClientRig.Credential, ClientRig.Repo, "e", "[1,2]", default));
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().RepositoryDispatchAsync(ClientRig.Credential, ClientRig.Repo, "e", "not json", default));
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task CreateIssue_SendsFields_AndReturnsNumberAndSafeUrl()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.Created, """{"number":12,"html_url":"https://github.com/PascalA94/sandbox/issues/12"}"""));
        var result = await rig.Client().CreateIssueAsync(ClientRig.Credential, ClientRig.Repo, "Page unpublished", "Body", ["bug"], ["PascalA94"], default);
        Assert.Equal(12, result.Number);
        Assert.Equal("https://github.com/PascalA94/sandbox/issues/12", result.Url);
        var request = Assert.Single(rig.Handler.Requests);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("Page unpublished", body.RootElement.GetProperty("title").GetString());
        Assert.Equal("bug", body.RootElement.GetProperty("labels")[0].GetString());
        Assert.Equal("PascalA94", body.RootElement.GetProperty("assignees")[0].GetString());
    }

    [Fact]
    public async Task CreateIssue_HostileUrlInAnswer_IsNotPassedOn()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.Created, """{"number":12,"html_url":"https://evil.example/x"}"""));
        var result = await rig.Client().CreateIssueAsync(ClientRig.Credential, ClientRig.Repo, "t", null, [], [], default);
        Assert.Null(result.Url);
    }

    [Fact]
    public async Task CreateIssue_EmptyOrOverlongTitle_FailsBeforeAnyRequest()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.Created));
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().CreateIssueAsync(ClientRig.Credential, ClientRig.Repo, " ", null, [], [], default));
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().CreateIssueAsync(ClientRig.Credential, ClientRig.Repo, new string('a', 257), null, [], [], default));
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task AddComment_PostsToTheIssue_AndReturnsIdAndUrl()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.Created, """{"id":99,"html_url":"https://github.com/PascalA94/sandbox/issues/12#issuecomment-99"}"""));
        var result = await rig.Client().AddCommentAsync(ClientRig.Credential, ClientRig.Repo, 12, "Hello", default);
        Assert.Equal(99, result.Id);
        var request = Assert.Single(rig.Handler.Requests);
        Assert.Equal("https://api.github.com/repos/PascalA94/sandbox/issues/12/comments", request.Uri.ToString());
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().AddCommentAsync(ClientRig.Credential, ClientRig.Repo, 0, "x", default));
    }

    [Fact]
    public async Task GetWorkflowRun_ReturnsStatusConclusionAndUrl()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.OK, """{"status":"completed","conclusion":"success","html_url":"https://github.com/PascalA94/sandbox/actions/runs/7"}"""));
        var result = await rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default);
        Assert.Equal("completed", result.Status);
        Assert.Equal("success", result.Conclusion);
        Assert.Equal("https://github.com/PascalA94/sandbox/actions/runs/7", result.Url);
        Assert.Equal(HttpMethod.Get, Assert.Single(rig.Handler.Requests).Method);
    }

    [Fact]
    public async Task GetWorkflowRun_UnexpectedStatusText_IsDropped()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.OK, """{"status":"<script>alert(1)</script>","conclusion":null}"""));
        var result = await rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default);
        Assert.Equal("unknown", result.Status);
        Assert.Null(result.Conclusion);
    }

    [Fact]
    public async Task Logs_NeverContainTheTokenOrBodies()
    {
        var rig = Rig((_, _) => Reply(HttpStatusCode.Unauthorized, $$"""{"message":"{{ClientRig.Token}}"}"""));
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().GetWorkflowRunAsync(ClientRig.Credential, ClientRig.Repo, 7, default));
        Assert.DoesNotContain(rig.AllLogText(), text => text.Contains(ClientRig.Token) || text.Contains("PascalA94/sandbox"));
    }
}
