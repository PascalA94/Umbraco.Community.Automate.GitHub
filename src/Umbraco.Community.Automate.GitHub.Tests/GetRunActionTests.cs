using System.Net;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Actions;

namespace Umbraco.Community.Automate.GitHub.Tests;

public class GetRunActionTests
{
    private static GetWorkflowRunAction Action(ActionRig rig) => new(rig.Infrastructure, rig.Scopes);

    [Fact]
    public async Task GetRun_ReturnsStatusConclusionAndUrl()
    {
        var rig = new ActionRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"status":"completed","conclusion":"success","html_url":"https://github.com/PascalA94/sandbox/actions/runs/7"}"""))));

        var result = await rig.RunAsync(Action(rig), new GetWorkflowRunSettings { Repository = "PascalA94/sandbox", RunId = "7" });

        Assert.Equal(ActionResultStatus.Success, result.Status);
        var output = Assert.IsType<WorkflowRunOutput>(result.OutputData);
        Assert.Equal("completed", output.Status);
        Assert.Equal("success", output.Conclusion);
        Assert.True(output.Completed);
        Assert.Equal("https://github.com/PascalA94/sandbox/actions/runs/7", output.Url);
        Assert.Equal(HttpMethod.Get, Assert.Single(rig.Handler.Requests).Method);
    }

    [Fact]
    public async Task GetRun_InProgress_IsNotCompleted_AndHasNoConclusion()
    {
        var rig = new ActionRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"status":"in_progress","conclusion":null,"html_url":"https://github.com/PascalA94/sandbox/actions/runs/7"}"""))));

        var output = Assert.IsType<WorkflowRunOutput>((await rig.RunAsync(Action(rig), new GetWorkflowRunSettings { Repository = "PascalA94/sandbox", RunId = "7" })).OutputData);

        Assert.False(output.Completed);
        Assert.Null(output.Conclusion);
    }

    [Fact]
    public async Task GetRun_RepositoryNotAllowed_FailsConfiguration_WithNoRequest()
    {
        var rig = new ActionRig();

        var result = await rig.RunAsync(Action(rig), new GetWorkflowRunSettings { Repository = "someone/else", RunId = "7" });

        Assert.Equal(StepRunErrorCategory.ConfigurationError, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task GetRun_BadRunId_FailsValidation_WithNoRequest(long runId)
    {
        var rig = new ActionRig();

        var result = await rig.RunAsync(Action(rig), new GetWorkflowRunSettings { Repository = "PascalA94/sandbox", RunId = runId.ToString() });

        Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task GetRun_NotFound_FailsConfigurationError()
    {
        var rig = new ActionRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.NotFound, "{}"))));

        var result = await rig.RunAsync(Action(rig), new GetWorkflowRunSettings { Repository = "PascalA94/sandbox", RunId = "7" });

        Assert.Equal(StepRunErrorCategory.ConfigurationError, result.ErrorCategory);
    }
}
