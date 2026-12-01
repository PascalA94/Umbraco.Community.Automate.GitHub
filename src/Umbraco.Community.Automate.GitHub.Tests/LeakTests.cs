using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Actions;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Connection;
using Umbraco.Community.Automate.GitHub.Dedupe;

namespace Umbraco.Community.Automate.GitHub.Tests;

/// <summary>Package-level leak tests (plan Task 11). The contract suites prove the store; these prove the client and every action.</summary>
public class LeakTests
{
    // Fragments of the configured token. Any of them in any output is a leak.
    private static readonly string[] Sentinels = [ClientRig.Token, "SENTINELTOKEN", "github_pat_"];

    public static TheoryData<string> FailureScenarios() => new()
    {
        "redirect-307", "bad-request-400", "unauthorized-401", "forbidden-403", "not-found-404", "conflict-409", "invalid-422",
        "rate-429", "rate-403-secondary", "server-error-500", "hostile-echo-body-500", "network-exception", "missing-credential", "repository-not-allowed",
    };

    public static TheoryData<string> Actions() => new() { "dispatchWorkflow", "repositoryDispatch", "createIssue", "addComment", "putFile", "getRun" };

    // Review Focus 4: a 401, 403 or 404 body that echoes the token, or an Authorization header in an exception, reaches nothing.
    [Theory]
    [MemberData(nameof(FailureScenarios))]
    public async Task Errors_NeverContainToken(string scenario)
    {
        foreach (var action in new[] { "dispatchWorkflow", "dispatchWorkflow-coalesced", "repositoryDispatch", "createIssue", "addComment", "putFile", "getRun" })
        {
            await AssertNoLeakAsync(scenario, action);
        }
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task SuccessPaths_AlsoClean(string action)
    {
        var echo = $"{ClientRig.Token} {{\"number\":3,\"id\":4,\"html_url\":\"https://github.com/PascalA94/sandbox/issues/3\",\"workflow_run_id\":5,\"status\":\"completed\"}}";
        var rig = Rig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, $$"""{"number":3,"id":4,"html_url":"https://github.com/PascalA94/sandbox/issues/3","workflow_run_id":5,"status":"completed","commit":{"sha":"{{new string('a', 40)}}"},"echo":"{{ClientRig.Token}}","note":"{{echo.Replace("\"", "'")}}"}"""))));

        var result = await Run(rig, action);

        AssertClean(Collect(rig, result), $"success/{action}");
    }

    private static ActionRig Rig(RecordingHandler handler, Dictionary<string, string?>? config = null)
    {
        var rig = new ActionRig(handler, config);
        var services = new ServiceCollection();
        services.AddSingleton<IGitHubClient>(rig.Client.Client());
        services.AddSingleton(new DedupeCache(rig.Client.Time, Microsoft.Extensions.Options.Options.Create(rig.Client.Options)));
        rig.UseServices(services);
        return rig;
    }

    private static Task<ActionResult> Run(ActionRig rig, string action)
    {
        const string repo = "PascalA94/sandbox";
        var infra = rig.Infrastructure;
        var scopes = rig.Scopes;
        return action switch
        {
            "dispatchWorkflow" or "dispatchWorkflow-coalesced" => rig.RunAsync(new DispatchWorkflowAction(infra, scopes), new DispatchWorkflowSettings { Repository = repo, Workflow = "sandbox.yml", Ref = "main", Inputs = [new() { Key = "note", Value = "x" }] }),
            "repositoryDispatch" => rig.RunAsync(new RepositoryDispatchAction(infra, scopes), new RepositoryDispatchSettings { Repository = repo, EventType = "automate-test", ClientPayload = [] }),
            "createIssue" => rig.RunAsync(new CreateIssueAction(infra, scopes), new CreateIssueSettings { Repository = repo, Title = "t", Body = "b", DedupeKey = "k" }),
            "addComment" => rig.RunAsync(new AddIssueCommentAction(infra, scopes), new AddIssueCommentSettings { Repository = repo, IssueNumber = "1", Body = "c" }),
            "putFile" => rig.RunAsync(new PutFileAction(infra, scopes), new PutFileSettings { Repository = repo, Path = "a.md", Content = "x", CommitMessage = "m", Overwrite = true }),
            _ => rig.RunAsync(new GetWorkflowRunAction(infra, scopes), new GetWorkflowRunSettings { Repository = repo, RunId = "1" }),
        };
    }

    private static async Task AssertNoLeakAsync(string scenario, string action)
    {
        var label = $"{scenario}/{action}";
        var tags = new List<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => tags.AddRange(activity.Tags.Select(t => $"{t.Key}={t.Value}").Concat(activity.Events.SelectMany(e => e.Tags.Select(t => $"{t.Key}={t.Value}")))),
        };
        ActivitySource.AddActivityListener(listener);

        var echo = $$"""{"message":"echo {{ClientRig.Token}} Bearer {{ClientRig.Token}}"}""";
        Func<HttpRequestMessage, Task<HttpResponseMessage>> respond = scenario switch
        {
            "redirect-307" => _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri("https://evil.example/" + ClientRig.Token) } }),
            "bad-request-400" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.BadRequest, echo)),
            "unauthorized-401" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Unauthorized, echo)),
            "forbidden-403" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Forbidden, echo)),
            "not-found-404" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.NotFound, echo)),
            "conflict-409" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Conflict, echo)),
            "invalid-422" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.UnprocessableEntity, echo)),
            "rate-429" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.TooManyRequests, echo)),
            "rate-403-secondary" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Forbidden, $$"""{"message":"secondary rate limit {{ClientRig.Token}}"}""")),
            "server-error-500" => _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
            "hostile-echo-body-500" => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.InternalServerError, echo)),
            // The framework puts the request URI (and with it a path) in some exception messages: the package must not forward it.
            "network-exception" => request => throw new HttpRequestException($"Name or service not known ({request.RequestUri}) Bearer {ClientRig.Token}", new InvalidOperationException(echo)),
            _ => _ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, "{}")),
        };

        var config = scenario == "missing-credential" ? new Dictionary<string, string?>() : null;
        var rig = Rig(new RecordingHandler((request, _) => respond(request)), config);
        var coalesced = action.EndsWith("-coalesced", StringComparison.Ordinal);
        rig.Connection = new GitHubConnectionSettings { CredentialName = ClientRig.Credential, CoalesceSeconds = coalesced ? 60 : 0, MaxWaitSeconds = 300 };

        var result = scenario == "repository-not-allowed"
            ? await RunNotAllowed(rig, action)
            : await Run(rig, action);

        if (coalesced)
        {
            await DrainAsync(rig);
        }

        AssertClean(Collect(rig, result).Concat(tags).ToList(), label);

        // Not vacuous: an inline failure must really have failed the step, with no inner exception.
        var httpScenario = scenario is not ("missing-credential" or "repository-not-allowed");
        if (!coalesced)
        {
            Assert.Equal(ActionResultStatus.Failed, result.Status);
            Assert.Null(result.Exception!.InnerException);
        }

        if (httpScenario && coalesced)
        {
            Assert.Contains(rig.DispatcherLogger.Collector.GetSnapshot(), r => r.Message.Contains("failed:", StringComparison.Ordinal));
        }

        if (!httpScenario)
        {
            Assert.Empty(rig.Handler.Requests);
        }
    }

    private static Task<ActionResult> RunNotAllowed(ActionRig rig, string action)
    {
        const string repo = "someone/else";
        var infra = rig.Infrastructure;
        var scopes = rig.Scopes;
        return action switch
        {
            "dispatchWorkflow" or "dispatchWorkflow-coalesced" => rig.RunAsync(new DispatchWorkflowAction(infra, scopes), new DispatchWorkflowSettings { Repository = repo, Workflow = "sandbox.yml", Ref = "main" }),
            "repositoryDispatch" => rig.RunAsync(new RepositoryDispatchAction(infra, scopes), new RepositoryDispatchSettings { Repository = repo, EventType = "e", ClientPayload = [] }),
            "createIssue" => rig.RunAsync(new CreateIssueAction(infra, scopes), new CreateIssueSettings { Repository = repo, Title = "t" }),
            "addComment" => rig.RunAsync(new AddIssueCommentAction(infra, scopes), new AddIssueCommentSettings { Repository = repo, IssueNumber = "1", Body = "c" }),
            "putFile" => rig.RunAsync(new PutFileAction(infra, scopes), new PutFileSettings { Repository = repo, Path = "a.md", Content = "x", CommitMessage = "m" }),
            _ => rig.RunAsync(new GetWorkflowRunAction(infra, scopes), new GetWorkflowRunSettings { Repository = repo, RunId = "1" }),
        };
    }

    // Advances the fake clock through the window and the back-offs until the dispatcher has nothing in flight.
    private static async Task DrainAsync(ActionRig rig)
    {
        for (var i = 0; i < 40; i++)
        {
            rig.Client.Time.Advance(TimeSpan.FromSeconds(61));
            await Task.Delay(15);
            if (rig.Dispatcher.WhenIdleAsync().IsCompleted && rig.Handler.Requests.Count > 0)
            {
                rig.Client.Time.Advance(TimeSpan.FromSeconds(61));
                await Task.Delay(15);
                if (rig.Dispatcher.WhenIdleAsync().IsCompleted)
                {
                    return;
                }
            }
        }
    }

    private static List<string> Collect(ActionRig rig, params ActionResult[] results)
    {
        var texts = new List<string>();
        foreach (var result in results)
        {
            texts.Add(result.Exception?.ToString() ?? string.Empty);
            texts.Add(result.Exception?.Message ?? string.Empty);
            texts.Add(result.Reason ?? string.Empty);
            texts.Add(result.OutputData is null ? string.Empty : JsonSerializer.Serialize(result.OutputData, result.OutputData.GetType()));
        }

        texts.AddRange(rig.LogMessages);
        texts.AddRange(rig.Client.AllLogText());
        texts.AddRange(rig.DispatcherLogger.Collector.GetSnapshot().Select(r => r.Message + " " + string.Join(' ', r.StructuredState?.Select(p => p.Value) ?? [])));
        return texts;
    }

    private static void AssertClean(IEnumerable<string> texts, string label)
    {
        var all = string.Join('\n', texts);
        foreach (var sentinel in Sentinels)
        {
            Assert.False(all.Contains(sentinel, StringComparison.OrdinalIgnoreCase), $"{label}: output carries '{sentinel[..Math.Min(12, sentinel.Length)]}…'.");
        }
    }
}
