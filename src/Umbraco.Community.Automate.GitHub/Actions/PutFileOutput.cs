using System.ComponentModel;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>What <c>community.github.putFile</c> returns. Property names are permanent once released.</summary>
public sealed class PutFileOutput
{
    [Description("The SHA of the commit that wrote the file, when GitHub returns a valid one.")]
    public string? CommitSha { get; set; }

    [Description("The file's page on github.com, when GitHub returns one.")]
    public string? FileUrl { get; set; }
}
