using Umbraco.Automate.Core.Settings;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Settings for <c>community.github.putFile</c>. Property names are permanent once released.</summary>
public sealed class PutFileSettings
{
    [Field(Label = "Repository", Description = "The repository as owner/name. It must be on the credential's AllowedRepositories list. The content is committed into this repository, so use a private repository unless the content is public.", SupportsBindings = false, SortOrder = 1)]
    public string Repository { get; set; } = string.Empty;

    [Field(Label = "Path", Description = "The file path inside the repository, for example content/home.json. Plain segments separated by slashes: no .., no leading slash and no .git.", SupportsBindings = true, SortOrder = 2)]
    public string Path { get; set; } = string.Empty;

    [Field(Label = "Branch", Description = "The branch to commit to. The package never force-pushes.", SupportsBindings = false, SortOrder = 3)]
    public string Branch { get; set; } = "main";

    [Field(Label = "Content", Description = "The file text (UTF-8). Up to 1 MB by default.", SupportsBindings = true, SortOrder = 4)]
    public string Content { get; set; } = string.Empty;

    [Field(Label = "Commit message", Description = "The commit message, up to 1,000 characters.", SupportsBindings = true, SortOrder = 5)]
    public string CommitMessage { get; set; } = string.Empty;

    [Field(Label = "Overwrite an existing file", Description = "Off by default: the step fails if the file already exists. When on, the file's current version is replaced.", SupportsBindings = false, SortOrder = 6)]
    public bool Overwrite { get; set; }
}
