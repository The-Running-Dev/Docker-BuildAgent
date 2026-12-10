using System.Diagnostics;

using Nuke.Common;
using Microsoft.Extensions.Logging;

using Extensions;
using Parameters;
using Notifications;

/// <summary>
/// The <c>node-template</c> build type: builds a documentation site from a template repository
/// (design/30-slices.md § S14).
/// </summary>
/// <remarks>
/// The project configuration file is validated in-process by the same gate as every other type, before
/// anything runs. The steps themselves stay in <c>node-template.ps1</c>, which this build runs with the
/// resolved values. Two settings are internal to the image and come from the environment, not from
/// parameters: <see cref="ScriptVariable"/> (the script's path) and <see cref="TemplateDirectoryVariable"/>
/// (where the template is cloned).
/// </remarks>
public class NodeTemplate : Base<NodeTemplateParams, DiscordNotifications>
{
    /// <summary>The path of <c>node-template.ps1</c>; by default the image's scripts directory.</summary>
    public const string ScriptVariable = "BUILDAGENT_NODE_TEMPLATE_SCRIPT";

    /// <summary>Where the template repository is cloned; by default <c>/node-template</c>.</summary>
    public const string TemplateDirectoryVariable = "BUILDAGENT_NODE_TEMPLATE_DIR";

    [Parameter("The application directory, relative to the project root")]
    public readonly string? AppDir;

    [Parameter("The package manager: npm, pnpm or yarn (detected when omitted)")]
    public readonly string? PackageManager;

    // Nullable so an explicit false is told apart from an absent value: Hydrate keeps the Params default
    // whenever the parameter equals its type's default, which would turn `--is-production false` back on.
    [Parameter("Skip the dependency install")]
    public readonly bool? SkipInstall;

    [Parameter("Run build:prod after the install")]
    public readonly bool? IsProduction;

    [Parameter("The template repository; a #branch suffix selects a branch")]
    public readonly string? NodeTemplateRepositoryUrl;

    protected override void Configure()
    {
        Parameters.Hydrate(this, verbose: Verbosity == Verbosity.Verbose);

        if (!string.IsNullOrWhiteSpace(AppDir))
        {
            Parameters.AppDir = AppDir;
        }

        if (!string.IsNullOrWhiteSpace(PackageManager))
        {
            Parameters.PackageManager = PackageManager;
        }

        if (SkipInstall is { } skipInstall)
        {
            Parameters.SkipInstall = skipInstall;
        }

        if (IsProduction is { } isProduction)
        {
            Parameters.IsProduction = isProduction;
        }

        if (!string.IsNullOrWhiteSpace(NodeTemplateRepositoryUrl))
        {
            Parameters.NodeTemplateRepositoryUrl = NodeTemplateRepositoryUrl;
        }
    }

    public static int Main()
    {
        return Build<NodeTemplate>(new Config.ProjectConfigurationGate("node-template"), x => x.Build);
    }

    public Target Build => _ => _
        .Executes(() =>
        {
            Logger.LogInformation($"{System.Environment.NewLine}{Parameters.ToDisplayString()}");

            var exitCode = RunScript(Parameters, RootDirectory);
            if (exitCode != 0)
            {
                throw new BuildFailureException(exitCode, $"node-template.ps1 Failed with Exit Code: {exitCode}");
            }

            Logger.Ok($"Build Complete (Forge: {GetType().Name}, Target: {nameof(Build)})");
        });

    /// <summary>The arguments that run <c>node-template.ps1</c> with <paramref name="parameters"/>.</summary>
    public static List<string> ScriptArguments(NodeTemplateParams parameters, string workingDirectory, string scriptPath, string templateDirectory)
    {
        var arguments = new List<string>
        {
            "-NoProfile", "-NonInteractive", "-File", scriptPath,
            "-workingDir", workingDirectory,
            "-appDir", parameters.AppDir,
            "-nodeTemplateRepositoryUrl", parameters.NodeTemplateRepositoryUrl,
            "-nodeTemplateDirPath", templateDirectory,
        };

        if (!string.IsNullOrWhiteSpace(parameters.PackageManager))
        {
            arguments.Add("-packageManager");
            arguments.Add(parameters.PackageManager);
        }

        if (parameters.SkipInstall)
        {
            arguments.Add("-skipInstall");
        }

        if (parameters.IsProduction)
        {
            arguments.Add("-isProduction");
        }

        return arguments;
    }

    private static int RunScript(NodeTemplateParams parameters, string workingDirectory)
    {
        var scriptPath = System.Environment.GetEnvironmentVariable(ScriptVariable);
        if (string.IsNullOrWhiteSpace(scriptPath))
        {
            scriptPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "scripts", "node-template.ps1"));
        }

        var templateDirectory = System.Environment.GetEnvironmentVariable(TemplateDirectoryVariable);
        if (string.IsNullOrWhiteSpace(templateDirectory))
        {
            templateDirectory = "/node-template";
        }

        var info = new ProcessStartInfo("pwsh") { WorkingDirectory = workingDirectory };
        foreach (var argument in ScriptArguments(parameters, workingDirectory, scriptPath, templateDirectory))
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)
            ?? throw new BuildFailureException(1, "Could Not Start pwsh for node-template.ps1");
        process.WaitForExit();

        return process.ExitCode;
    }
}
