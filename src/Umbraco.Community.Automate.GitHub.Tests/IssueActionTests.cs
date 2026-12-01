using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Actions;
using Umbraco.Community.Automate.GitHub.Dedupe;

namespace Umbraco.Community.Automate.GitHub.Tests;

public class IssueActionTests
{
    private static RecordingHandler IssueHandler(HttpStatusCode code = HttpStatusCode.Created, int number = 12) =>
        new((_, _) => Task.FromResult(RecordingHandler.Json(code, code == HttpStatusCode.Created
            ? $$"""{"number":{{number}},"id":99,"html_url":"https://github.com/PascalA94/sandbox/issues/{{number}}"}"""
            : "{}")));

    private static ActionRig RigWithDedupe(RecordingHandler handler)
    {
        var rig = new ActionRig(handler);
        var services = new ServiceCollection();
        services.AddSingleton<Umbraco.Community.Automate.GitHub.Client.IGitHubClient>(rig.Client.Client());
        services.AddSingleton(new DedupeCache(rig.Client.Time, Microsoft.Extensions.Options.Options.Create(rig.Client.Options)));
        rig.UseServices(services);
        return rig;
    }

    private static CreateIssueAction Create(ActionRig rig) => new(rig.Infrastructure, rig.Scopes);

    private static AddIssueCommentAction Comment(ActionRig rig) => new(rig.Infrastructure, rig.Scopes);

    private static CreateIssueSettings Issue(string? key = null) =>
        new() { Repository = "PascalA94/sandbox", Title = "Page unpublished", Body = "Home was unpublished.", Labels = "bug, content", Assignees = "PascalA94", DedupeKey = key };

    [Fact]
    public async Task CreateIssue_Success_ReturnsNumberUrlAndNotDuplicate()
    {
        var rig = RigWithDedupe(IssueHandler());

        var result = await rig.RunAsync(Create(rig), Issue());

        Assert.Equal(ActionResultStatus.Success, result.Status);
        var output = Assert.IsType<IssueOutput>(result.OutputData);
        Assert.Equal(12, output.Number);
        Assert.Equal("https://github.com/PascalA94/sandbox/issues/12", output.Url);
        Assert.False(output.Duplicate);
        using var body = JsonDocument.Parse(Assert.Single(rig.Handler.Requests).Body!);
        Assert.Equal(["bug", "content"], body.RootElement.GetProperty("labels").EnumerateArray().Select(e => e.GetString()).ToArray());
    }

    [Fact]
    public async Task CreateIssue_SameDedupeKey_ReturnsExistingNotError()
    {
        var rig = RigWithDedupe(IssueHandler());

        var first = Assert.IsType<IssueOutput>((await rig.RunAsync(Create(rig), Issue("home-unpublished"))).OutputData);
        var second = await rig.RunAsync(Create(rig), Issue("home-unpublished"));

        Assert.Equal(ActionResultStatus.Success, second.Status);
        var repeat = Assert.IsType<IssueOutput>(second.OutputData);
        Assert.True(repeat.Duplicate);
        Assert.Equal(first.Number, repeat.Number);
        Assert.Equal(first.Url, repeat.Url);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task CreateIssue_NoKey_NeverDedupes()
    {
        var rig = RigWithDedupe(IssueHandler());

        await rig.RunAsync(Create(rig), Issue());
        await rig.RunAsync(Create(rig), Issue());

        Assert.Equal(2, rig.Handler.Requests.Count);
    }

    [Fact]
    public async Task Dedupe_WindowExpires()
    {
        var rig = RigWithDedupe(IssueHandler());

        await rig.RunAsync(Create(rig), Issue("k"));
        rig.Client.Time.Advance(TimeSpan.FromMinutes(rig.Client.Options.DedupeWindowMinutes - 1));
        await rig.RunAsync(Create(rig), Issue("k"));
        Assert.Single(rig.Handler.Requests);

        rig.Client.Time.Advance(TimeSpan.FromMinutes(2));
        await rig.RunAsync(Create(rig), Issue("k"));
        Assert.Equal(2, rig.Handler.Requests.Count);
    }

    [Fact]
    public async Task Dedupe_IsScopedToConnectionAndRepository()
    {
        var rig = RigWithDedupe(IssueHandler());

        await rig.RunAsync(Create(rig), Issue("k"));
        rig.ConnectionId = Guid.NewGuid();
        await rig.RunAsync(Create(rig), Issue("k"));
        var other = Issue("k");
        other.Repository = "other/repo";
        await rig.RunAsync(Create(rig), other);

        Assert.Equal(3, rig.Handler.Requests.Count);
    }

    [Fact]
    public async Task CreateIssue_Failure_IsNotRemembered()
    {
        var calls = 0;
        var rig = RigWithDedupe(new RecordingHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(calls == 1
                ? RecordingHandler.Json(HttpStatusCode.InternalServerError, "{}")
                : RecordingHandler.Json(HttpStatusCode.Created, """{"number":5,"html_url":"https://github.com/PascalA94/sandbox/issues/5"}"""));
        }));

        var failed = await rig.RunAsync(Create(rig), Issue("k"));
        var retried = await rig.RunAsync(Create(rig), Issue("k"));

        Assert.Equal(StepRunErrorCategory.ServiceUnavailable, failed.ErrorCategory);
        Assert.Equal(5, Assert.IsType<IssueOutput>(retried.OutputData).Number);
        Assert.False(((IssueOutput)retried.OutputData!).Duplicate);
    }

    [Theory]
    [InlineData("", "title")]
    [InlineData("PascalA94/sandbox", "")]
    public async Task CreateIssue_MissingRepositoryOrTitle_FailsValidation_WithNoRequest(string repository, string title)
    {
        var rig = RigWithDedupe(IssueHandler());
        var settings = Issue();
        settings.Repository = repository;
        settings.Title = title;

        var result = await rig.RunAsync(Create(rig), settings);

        Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task CreateIssue_RepositoryNotAllowed_FailsConfiguration_WithNoRequest()
    {
        var rig = RigWithDedupe(IssueHandler());
        var settings = Issue();
        settings.Repository = "someone/else";

        var result = await rig.RunAsync(Create(rig), settings);

        Assert.Equal(StepRunErrorCategory.ConfigurationError, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task AddComment_Success_AndSameDedupeKeyReturnsExisting()
    {
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, """{"id":99,"html_url":"https://github.com/PascalA94/sandbox/issues/12#issuecomment-99"}"""))));
        var settings = new AddIssueCommentSettings { Repository = "PascalA94/sandbox", IssueNumber = "12", Body = "Hello", DedupeKey = "c1" };

        var first = Assert.IsType<CommentOutput>((await rig.RunAsync(Comment(rig), settings)).OutputData);
        var second = Assert.IsType<CommentOutput>((await rig.RunAsync(Comment(rig), settings)).OutputData);

        Assert.Equal(99, first.CommentId);
        Assert.False(first.Duplicate);
        Assert.True(second.Duplicate);
        Assert.Equal(99, second.CommentId);
        Assert.Single(rig.Handler.Requests);
    }

    [Theory]
    [InlineData(0, "x")]
    [InlineData(5, "")]
    public async Task AddComment_BadInput_FailsValidation_WithNoRequest(int number, string body)
    {
        var rig = RigWithDedupe(IssueHandler());

        var result = await rig.RunAsync(Comment(rig), new AddIssueCommentSettings { Repository = "PascalA94/sandbox", IssueNumber = number.ToString(), Body = body });

        Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task Failure_NeverLeaksTheTokenOrTheBody()
    {
        var rig = RigWithDedupe(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Unauthorized, $$"""{"message":"{{ClientRig.Token}}"}"""))));

        var result = await rig.RunAsync(Create(rig), Issue());

        Assert.DoesNotContain(ClientRig.Token, result.Exception!.Message);
        Assert.Null(result.Exception.InnerException);
        Assert.DoesNotContain(rig.LogMessages, m => m.Contains(ClientRig.Token));
    }

    [Fact]
    public async Task DedupeCache_PrunesExpired_AndCapsItsSize()
    {
        var rig = new ClientRig(new RecordingHandler());
        var cache = new DedupeCache(rig.Time, Microsoft.Extensions.Options.Options.Create(rig.Options));

        for (var i = 0; i < DedupeCache.MaxEntries + 50; i++)
        {
            await cache.RunOnceAsync($"k{i}", () => Task.FromResult(i));
        }

        Assert.True(cache.Count <= DedupeCache.MaxEntries);

        rig.Time.Advance(TimeSpan.FromMinutes(rig.Options.DedupeWindowMinutes + 1));
        await cache.RunOnceAsync("fresh", () => Task.FromResult(1));
        Assert.Equal(1, cache.Count);
        var (_, duplicate) = await cache.RunOnceAsync("k1", () => Task.FromResult(1));
        Assert.False(duplicate);
    }
}
