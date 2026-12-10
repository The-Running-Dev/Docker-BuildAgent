#nullable enable
namespace Parameters;

/// <summary>
/// The parameters of the <c>node-template</c> build type: a documentation site built from a template repository
/// (design/30-slices.md § S14).
/// </summary>
public class NodeTemplateParams : ForgeParams
{
    /// <summary>The application directory, relative to the project root.</summary>
    public string AppDir { get; set; } = "documentation";

    /// <summary>The package manager: <c>npm</c>, <c>pnpm</c> or <c>yarn</c>. None means detected from the lock file.</summary>
    public string? PackageManager { get; set; }

    /// <summary>Skips the dependency install.</summary>
    public bool SkipInstall { get; set; }

    /// <summary>Runs <c>build:prod</c> after the install.</summary>
    public bool IsProduction { get; set; } = true;

    /// <summary>The template repository. A <c>#branch</c> suffix selects a branch.</summary>
    public string NodeTemplateRepositoryUrl { get; set; } = "https://github.com/The-Running-Dev/Docusaurus-Template.git";
}
