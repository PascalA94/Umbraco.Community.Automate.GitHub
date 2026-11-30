using Umbraco.Automate.Core.Actions;

namespace Umbraco.Community.Automate.GitHub.Tests;

public class AllowListTests
{
    [Theory]
    [InlineData("PascalA94/automate-github-sandbox")]
    [InlineData("a/b")]
    [InlineData("A-b/repo.name_1")]
    public void TryParse_Valid_Succeeds(string value)
    {
        Assert.True(RepositoryRef.TryParse(value, out var repo));
        Assert.Equal(value, repo.ToString());
    }

    // Review Focus 1: a repository that is not a plain owner/name never reaches a request.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("a/b/c")]
    [InlineData("a/../b")]
    [InlineData("a/..")]
    [InlineData("a/.")]
    [InlineData("/b")]
    [InlineData("a/")]
    [InlineData("-a/b")]
    [InlineData("a-/b")]
    [InlineData("a b/c")]
    [InlineData("a/b c")]
    [InlineData("a//b")]
    [InlineData("a/b\n")]
    [InlineData("a/b?x=1")]
    [InlineData("a/b#frag")]
    [InlineData("a%2Fb/c")]
    public void TryParse_Hostile_Fails(string? value)
    {
        Assert.False(RepositoryRef.TryParse(value, out _));
    }

    [Fact]
    public void TryParse_OwnerOver39Chars_Fails()
    {
        Assert.False(RepositoryRef.TryParse(new string('a', 40) + "/b", out _));
        Assert.True(RepositoryRef.TryParse(new string('a', 39) + "/b", out _));
    }

    [Theory]
    [InlineData("PascalA94/sandbox", "PascalA94/sandbox", true)]
    [InlineData("PascalA94/sandbox", "pascala94/SANDBOX", true)]
    [InlineData("PascalA94/sandbox, other/repo", "other/repo", true)]
    [InlineData("PascalA94/sandbox", "PascalA94/sandbox2", false)]
    [InlineData("PascalA94/sandbox", "PascalA941/sandbox", false)]
    [InlineData("PascalA94/sandbox", "xPascalA94/sandbox", false)]
    public void AllowList_Theory(string configured, string requested, bool allowed)
    {
        var list = AllowedRepositoryGuard.ParseList(configured);
        Assert.True(RepositoryRef.TryParse(requested, out var repo));

        if (allowed)
        {
            AllowedRepositoryGuard.Check(list, repo);
            return;
        }

        var ex = Assert.Throws<GitHubException>(() => AllowedRepositoryGuard.Check(list, repo));
        Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
        Assert.Null(ex.InnerException);
        Assert.DoesNotContain("sandbox2", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ,  ")]
    public void ParseList_Empty_AllowsNothing(string? configured)
    {
        var list = AllowedRepositoryGuard.ParseList(configured);
        Assert.Empty(list);
        Assert.True(RepositoryRef.TryParse("a/b", out var repo));
        var ex = Assert.Throws<GitHubException>(() => AllowedRepositoryGuard.Check(list, repo));
        Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
    }

    [Theory]
    [InlineData("a/b, not-a-repo")]
    [InlineData("a/b,a/../c")]
    public void ParseList_InvalidEntry_FailsWithoutEchoingIt(string configured)
    {
        var ex = Assert.Throws<GitHubException>(() => AllowedRepositoryGuard.ParseList(configured));
        Assert.Equal(StepRunErrorCategory.ConfigurationError, ex.Category);
        Assert.DoesNotContain("not-a-repo", ex.Message);
        Assert.Null(ex.InnerException);
    }

    [Fact]
    public void ParseList_IgnoresBlanksAndDuplicates()
    {
        var list = AllowedRepositoryGuard.ParseList(" a/b ,, A/B , c/d ");
        Assert.Equal(2, list.Count);
    }
}
