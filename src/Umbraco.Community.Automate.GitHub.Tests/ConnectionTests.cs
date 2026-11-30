using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Umbraco.Automate.Core.Connections;
using Umbraco.Automate.Core.Settings;
using Umbraco.Community.Automate.GitHub.Connection;
using Umbraco.Community.Automate.GitHub.Credentials;

namespace Umbraco.Community.Automate.GitHub.Tests;

public sealed class ConnectionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("github-conn-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ConnectionTypeInfrastructure Infrastructure() => new(Substitute.For<IEditableModelResolver>());

    private static GitHubConnectionType TypeFor(ClientRig rig, IConfiguration? configuration = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<Client.IGitHubClient>(rig.Client());
        services.AddSingleton(rig.Store);
        services.AddSingleton(configuration ?? new ConfigurationBuilder().Build());
        services.AddSingleton<GitHubCredentialSourceCheck>();
        return ActivatorUtilities.CreateInstance<GitHubConnectionType>(services.BuildServiceProvider(), Infrastructure());
    }

    private static ClientRig Rig(HttpStatusCode code = HttpStatusCode.OK) =>
        new(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(code, """{"full_name":"PascalA94/sandbox"}"""))));

    [Fact]
    public async Task Test_ReadsOneAllowedRepository_AndChangesNothing()
    {
        var rig = Rig();

        var result = await TypeFor(rig).ValidateAsync(new GitHubConnectionSettings { CredentialName = ClientRig.Credential }, CancellationToken.None);

        Assert.Equal(ConnectionValidationStatus.Success, result.Status);
        var request = Assert.Single(rig.Handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/repos/PascalA94/sandbox", request.Uri.ToString());
        Assert.DoesNotContain(ClientRig.Token, result.Message ?? string.Empty);
    }

    [Fact]
    public async Task Test_UnknownCredential_FailsWithoutARequest()
    {
        var rig = Rig();

        var result = await TypeFor(rig).ValidateAsync(new GitHubConnectionSettings { CredentialName = "nothere" }, CancellationToken.None);

        Assert.Equal(ConnectionValidationStatus.Failure, result.Status);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task Test_EmptyAllowList_FailsClearly()
    {
        var config = new Dictionary<string, string?>
        {
            [$"{GitHubCredentialStore.Prefix}:sandbox:Token"] = ClientRig.Token,
            [$"{GitHubCredentialStore.Prefix}:sandbox:AllowedRepositories"] = "",
        };
        var rig = new ClientRig(new RecordingHandler(), config);

        var result = await TypeFor(rig).ValidateAsync(new GitHubConnectionSettings { CredentialName = "sandbox" }, CancellationToken.None);

        Assert.Equal(ConnectionValidationStatus.Failure, result.Status);
        Assert.Contains("AllowedRepositories", result.Message ?? string.Empty);
        Assert.Empty(rig.Handler.Requests);
    }

    [Fact]
    public async Task Test_RefusedToken_FailsWithAuthenticationText()
    {
        var rig = Rig(HttpStatusCode.Unauthorized);

        var result = await TypeFor(rig).ValidateAsync(new GitHubConnectionSettings { CredentialName = ClientRig.Credential }, CancellationToken.None);

        Assert.Equal(ConnectionValidationStatus.Failure, result.Status);
        Assert.Contains("refused the token", result.Message ?? string.Empty);
    }

    [Fact]
    public async Task Test_WrongSettingsType_FailsGracefully()
    {
        var result = await TypeFor(Rig()).ValidateAsync(new object(), CancellationToken.None);
        Assert.Equal(ConnectionValidationStatus.Failure, result.Status);
    }

    [Fact]
    public async Task Test_TokenInAppsettingsFile_WarnsWithoutRevealingIt()
    {
        var file = Path.Combine(_dir, "appsettings.json");
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { Umbraco = new { Automate = new { GitHub = new { Credentials = new { sandbox = new { Token = ClientRig.Token, AllowedRepositories = "PascalA94/sandbox" } } } } } }));
        var configuration = new ConfigurationBuilder().AddJsonFile(file).Build();
        var rig = new ClientRig(new RecordingHandler((_, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, "{}"))), configuration.AsEnumerable().ToDictionary(p => p.Key, p => p.Value));

        var result = await TypeFor(rig, configuration).ValidateAsync(new GitHubConnectionSettings { CredentialName = "sandbox" }, CancellationToken.None);

        Assert.Equal(ConnectionValidationStatus.Success, result.Status);
        Assert.Contains("appsettings.json", result.Message);
        Assert.DoesNotContain(ClientRig.Token, result.Message);
    }

    [Theory]
    [InlineData("sandbox", true)]
    [InlineData("a1", true)]
    [InlineData("", false)]
    [InlineData("Sandbox", false)]
    [InlineData("github_pat_abcdefghijklmnopqrstuvwxyz0123456789", false)]
    [InlineData("$Umbraco:Automate:Secrets:Token", false)]
    [InlineData("https://api.github.com", false)]
    public void Store_NameRule_Matches(string name, bool valid)
    {
        Assert.Equal(valid, Rig().Store.MatchesNameRule(name));
    }
}
