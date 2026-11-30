using System.Net;
using System.Text;
using System.Text.Json;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Actions;
using Umbraco.Community.Automate.GitHub.Client;

namespace Umbraco.Community.Automate.GitHub.Tests;

public class PutFileTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";
    private const string CommitSha = "89abcdef0123456789abcdef0123456789abcdef";

    private static string PutAnswer => "{\"commit\":{\"sha\":\"" + CommitSha + "\"},\"content\":{\"html_url\":\"https://github.com/PascalA94/sandbox/blob/main/content/home.json\"}}";

    private static ClientRig Rig(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond, GitHubOptionsTweak? tweak = null)
    {
        var options = new Configuration.GitHubOptions();
        tweak?.Invoke(options);
        return new ClientRig(new RecordingHandler((request, _) => respond(request)), options: options);
    }

    private delegate void GitHubOptionsTweak(Configuration.GitHubOptions options);

    [Theory]
    [InlineData("content/home.json")]
    [InlineData("a.md")]
    [InlineData("Docs/Release-Notes_1.2.md")]
    public void Path_Valid_IsAccepted(string path)
    {
        Assert.True(PathRules.TryNormalise(path, out var normalised));
        Assert.Equal(path, normalised);
    }

    // Review Focus 3: a hostile path never becomes a request.
    [Theory]
    [InlineData("")]
    [InlineData("../x")]
    [InlineData("/abs")]
    [InlineData("a/../b")]
    [InlineData("a/./b")]
    [InlineData("a//b")]
    [InlineData("a/")]
    [InlineData(".git/config")]
    [InlineData("a/.GIT/x")]
    [InlineData("a b")]
    [InlineData("a\\b")]
    [InlineData("a/b\n")]
    [InlineData("x?y=1")]
    [InlineData("a%2Fb")]
    [InlineData("a\u0000b")]
    public async Task PutFile_HostilePaths_Rejected(string path)
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, PutAnswer)));

        var ex = await Assert.ThrowsAsync<GitHubException>(() =>
            rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, path, "main", "x", "msg", overwrite: false, default));

        Assert.Equal(StepRunErrorCategory.Validation, ex.Category);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task PutFile_PathOver255Characters_Rejected()
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, PutAnswer)));
        var path = string.Join('/', Enumerable.Repeat(new string('a', 50), 6));

        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, path, "main", "x", "msg", false, default));
        Assert.Empty(rig.Handler.Requests);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("/main")]
    [InlineData("a b")]
    [InlineData("")]
    public async Task PutFile_BadBranch_Rejected(string branch)
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, PutAnswer)));
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "a.md", branch, "x", "msg", false, default));
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task PutFile_OverMaxBytes_Rejected_AndAtTheLimitAccepted()
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, PutAnswer)), o => o.MaxFileBytes = 10);

        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "a.md", "main", new string('x', 11), "msg", false, default));
        Assert.Empty(rig.Handler.Requests);

        await rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "a.md", "main", new string('x', 10), "msg", false, default);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task PutFile_MultiByteContent_IsMeasuredInBytes()
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, PutAnswer)), o => o.MaxFileBytes = 10);
        // Six two-byte characters are 12 bytes, over the limit although only six characters long.
        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "a.md", "main", new string('é', 6), "msg", false, default));
    }

    [Fact]
    public async Task PutFile_DefaultsToCreateOnly_NoReadAndNoSha()
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, PutAnswer)));

        var result = await rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "content/home.json", "main", "héllo", "Add home", overwrite: false, default);

        var request = Assert.Single(rig.Handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("https://api.github.com/repos/PascalA94/sandbox/contents/content/home.json", request.Uri.ToString());
        using var body = JsonDocument.Parse(request.Body!);
        Assert.False(body.RootElement.TryGetProperty("sha", out _));
        Assert.Equal("main", body.RootElement.GetProperty("branch").GetString());
        Assert.Equal("Add home", body.RootElement.GetProperty("message").GetString());
        Assert.Equal("héllo", Encoding.UTF8.GetString(Convert.FromBase64String(body.RootElement.GetProperty("content").GetString()!)));
        Assert.Equal(CommitSha, result.CommitSha);
        Assert.Equal("https://github.com/PascalA94/sandbox/blob/main/content/home.json", result.FileUrl);
    }

    [Fact]
    public async Task PutFile_Overwrite_UsesCurrentSha()
    {
        var rig = Rig(request => Task.FromResult(request.Method == HttpMethod.Get
            ? RecordingHandler.Json(HttpStatusCode.OK, $$"""{"sha":"{{Sha}}"}""")
            : RecordingHandler.Json(HttpStatusCode.OK, PutAnswer)));

        await rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "content/home.json", "main", "x", "Update home", overwrite: true, default);

        Assert.Equal(2, rig.Handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, rig.Handler.Requests[0].Method);
        Assert.EndsWith("/contents/content/home.json?ref=main", rig.Handler.Requests[0].Uri.ToString());
        using var body = JsonDocument.Parse(rig.Handler.Requests[1].Body!);
        Assert.Equal(Sha, body.RootElement.GetProperty("sha").GetString());
    }

    [Fact]
    public async Task PutFile_Overwrite_FileMissing_Creates()
    {
        var rig = Rig(request => Task.FromResult(request.Method == HttpMethod.Get
            ? RecordingHandler.Json(HttpStatusCode.NotFound, "{}")
            : RecordingHandler.Json(HttpStatusCode.Created, PutAnswer)));

        await rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "new.md", "main", "x", "Add", overwrite: true, default);

        using var body = JsonDocument.Parse(rig.Handler.Requests[1].Body!);
        Assert.False(body.RootElement.TryGetProperty("sha", out _));
    }

    [Fact]
    public async Task PutFile_ShaConflict_MapsToValidation()
    {
        var rig = Rig(request => Task.FromResult(request.Method == HttpMethod.Get
            ? RecordingHandler.Json(HttpStatusCode.OK, $$"""{"sha":"{{Sha}}"}""")
            : RecordingHandler.Json(HttpStatusCode.Conflict, """{"message":"does not match"}""")));

        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "a.md", "main", "x", "m", true, default));
        Assert.Equal(StepRunErrorCategory.Validation, ex.Category);
        Assert.DoesNotContain("does not match", ex.Message);
    }

    [Fact]
    public async Task PutFile_CreateOnly_ExistingFile_IsAValidationFailure()
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.UnprocessableEntity, """{"message":"sha wasn't supplied"}""")));

        var ex = await Assert.ThrowsAsync<GitHubException>(() => rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "a.md", "main", "x", "m", false, default));
        Assert.Equal(StepRunErrorCategory.Validation, ex.Category);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task PutFile_HostileShaOrUrlInAnswer_IsDropped()
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, """{"commit":{"sha":"<script>"},"content":{"html_url":"https://evil.example/x"}}""")));
        var result = await rig.Client().PutFileAsync(ClientRig.Credential, ClientRig.Repo, "a.md", "main", "x", "m", false, default);
        Assert.Null(result.CommitSha);
        Assert.Null(result.FileUrl);
    }

    [Fact]
    public async Task PutFile_RepositoryNotAllowed_FailsBeforeAnyRequest()
    {
        var rig = Rig(_ => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, PutAnswer)));
        Assert.True(RepositoryRef.TryParse("someone/else", out var other));

        await Assert.ThrowsAsync<GitHubException>(() => rig.Client().PutFileAsync(ClientRig.Credential, other, "a.md", "main", "x", "m", false, default));
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task PutFileAction_DefaultsToCreateOnly_AndReturnsOutputs()
    {
        var rig = new ActionRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.Created, PutAnswer))));
        var settings = new PutFileSettings { Repository = "PascalA94/sandbox", Path = "content/home.json", Content = "{}", CommitMessage = "Add home" };

        Assert.False(settings.Overwrite);
        var result = await rig.RunAsync(new PutFileAction(rig.Infrastructure, rig.Scopes), settings);

        Assert.Equal(ActionResultStatus.Success, result.Status);
        var output = Assert.IsType<PutFileOutput>(result.OutputData);
        Assert.Equal(CommitSha, output.CommitSha);
        Assert.Equal("main", Assert.IsType<PutFileSettings>(settings).Branch);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task PutFileAction_RepositoryNotAllowed_FailsConfiguration_WithNoRequest()
    {
        var rig = new ActionRig();
        var settings = new PutFileSettings { Repository = "someone/else", Path = "a.md", Content = "x", CommitMessage = "m" };

        var result = await rig.RunAsync(new PutFileAction(rig.Infrastructure, rig.Scopes), settings);

        Assert.Equal(StepRunErrorCategory.ConfigurationError, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task PutFileAction_HostilePath_FailsValidation_WithNoRequest()
    {
        var rig = new ActionRig();
        var settings = new PutFileSettings { Repository = "PascalA94/sandbox", Path = "../etc/passwd", Content = "x", CommitMessage = "m" };

        var result = await rig.RunAsync(new PutFileAction(rig.Infrastructure, rig.Scopes), settings);

        Assert.Equal(StepRunErrorCategory.Validation, result.ErrorCategory);
        Assert.Empty(rig.Handler.Requests);
    }
}
