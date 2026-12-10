using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Parameters;
using Xunit;

namespace Config.Tests;

/// <summary>
/// S14 — the <c>node-template</c> build reads the project configuration file. Each case runs the real
/// NodeTemplate entry point (or the <c>build.ps1</c> wrapper) against a temporary project root, a local git
/// fixture standing in for the template repository, and a fake package manager that logs its calls.
/// </summary>
public sealed class NodeTemplateBuildTests : IDisposable
{
    private readonly string _work;
    private readonly string _root;
    private readonly string _templateDir;
    private readonly string _templateRepo;
    private readonly string _fakeBin;
    private readonly string _log;

    public NodeTemplateBuildTests()
    {
        _work = Path.Combine(Path.GetTempPath(), "node-template-tests-" + Guid.NewGuid().ToString("N"));
        _root = Path.Combine(_work, "project");
        _templateDir = Path.Combine(_work, "template-clone");
        _templateRepo = Path.Combine(_work, "template-repo");
        _fakeBin = Path.Combine(_work, "bin");
        _log = Path.Combine(_work, "calls.log");
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_fakeBin);

        CreateTemplateRepository();
        CreateFakePackageManagers();

        // The setup script runs in the project root, then is deleted (S14.6, step 3).
        File.WriteAllText(
            Path.Combine(_root, "template-setup.ps1"),
            $"Add-Content -LiteralPath '{_log}' -Value 'setup'\n");
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_work, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_work, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string TemplateUrl => new Uri(_templateRepo).AbsoluteUri;

    private void CreateTemplateRepository()
    {
        Directory.CreateDirectory(_templateRepo);
        Git("init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(_templateRepo, "package.json"), "{ \"name\": \"template\" }\n");
        File.WriteAllText(Path.Combine(_templateRepo, "keep.txt"), "from-template\n");
        File.WriteAllText(Path.Combine(_templateRepo, "main.txt"), "main\n");
        Git("add", "-A");
        Git("commit", "-q", "-m", "main");
        Git("checkout", "-q", "-b", "alt");
        File.WriteAllText(Path.Combine(_templateRepo, "alt.txt"), "alt\n");
        Git("add", "-A");
        Git("commit", "-q", "-m", "alt");
        Git("checkout", "-q", "main");
    }

    private void Git(params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = _templateRepo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false" }.Concat(arguments))
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)} failed: {output.Result}{error.Result}");
    }

    // PowerShell resolves `& npm` to npm.ps1 on the path on every platform, so these shadow the real tools.
    private void CreateFakePackageManagers()
    {
        foreach (var name in new[] { "npm", "pnpm", "yarn" })
        {
            File.WriteAllText(
                Path.Combine(_fakeBin, name + ".ps1"),
                $"Add-Content -LiteralPath '{_log}' -Value (\"{name} \" + ($args -join ' ') + ' @ ' + (Split-Path -Leaf (Get-Location).Path))\nexit 0\n");
        }
    }

    private Dictionary<string, string> Environment => new()
    {
        ["NUKE_TELEMETRY_OPTOUT"] = "1",
        ["PATH"] = _fakeBin + Path.PathSeparator + System.Environment.GetEnvironmentVariable("PATH"),
        ["BUILDAGENT_NODE_TEMPLATE_SCRIPT"] = Path.Combine(RepositoryRoot, "scripts", "nuke", "node-template.ps1"),
        ["BUILDAGENT_NODE_TEMPLATE_DIR"] = _templateDir,
    };

    private static string NodeTemplateDll
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var configuration = dir.Parent!.Name;
            var forgeDir = dir.Parent.Parent!.Parent!.Parent!.FullName;
            var dll = Path.Combine(forgeDir, "NodeTemplate", "bin", configuration, "NodeTemplate.dll");
            Assert.True(File.Exists(dll), $"Build type DLL not found: {dll}");

            return dll;
        }
    }

    private static string RepositoryRoot =>
        new DirectoryInfo(Path.GetDirectoryName(NodeTemplateDll)!).Parent!.Parent!.Parent!.Parent!.FullName;

    private (int ExitCode, string Output) Start(string fileName, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in Environment)
        {
            info.Environment[name] = value;
        }

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(180_000), $"{fileName} did not exit");

        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private (int ExitCode, string Output) RunBuild(params string[] arguments) =>
        Start("dotnet", new[] { NodeTemplateDll, "--root", _root, "--notifications", "false" }.Concat(arguments));

    private (int ExitCode, string Output) RunWrapper(params string[] arguments) =>
        Start("pwsh", new[]
        {
            "-NoProfile", "-NonInteractive", "-File", Path.Combine(RepositoryRoot, "scripts", "nuke", "build.ps1"),
            "node-template", "-workingDir", _root, "-artifactsDir", Path.GetDirectoryName(NodeTemplateDll)!,
            "-nodeTemplateDirPath", _templateDir,
        }.Concat(arguments).Concat(new[] { "--notifications", "false" }));

    private void WriteFile(params string[] parameters) =>
        File.WriteAllLines(
            Path.Combine(_root, "buildagent.yml"),
            new[] { "schemaVersion: 1", "buildType: node-template", "parameters:" }.Concat(parameters.Select(p => "  " + p)));

    private string[] Calls => File.Exists(_log) ? File.ReadAllLines(_log) : Array.Empty<string>();

    private static void AssertSucceeded((int ExitCode, string Output) result) =>
        Assert.True(result.ExitCode == 0, $"expected exit 0, got {result.ExitCode}:\n{result.Output}");

    // S14.1 — the five properties carry the documented defaults.
    [Fact]
    public void S14_1_ParamsDefaults()
    {
        var parameters = new NodeTemplateParams();

        Assert.Equal("documentation", parameters.AppDir);
        Assert.Null(parameters.PackageManager);
        Assert.False(parameters.SkipInstall);
        Assert.True(parameters.IsProduction);
        Assert.Equal("https://github.com/The-Running-Dev/Docusaurus-Template.git", parameters.NodeTemplateRepositoryUrl);

        // The catalog backs node-template with NodeTemplateParams, so the resolver knows its keys.
        var resolved = ConfigResolver.Resolve(
            "node-template",
            _root,
            new Dictionary<string, string?>(),
            new Dictionary<string, string?>(),
            new Dictionary<string, string?> { ["repository-url"] = "https://example.test/repo" });

        Assert.Equal("documentation", resolved.Values["app-dir"].Value);
        Assert.Equal("true", resolved.Values["is-production"].Value);
        Assert.Equal("false", resolved.Values["skip-install"].Value);
        Assert.True(resolved.Values.ContainsKey("package-manager"));
        Assert.True(resolved.Values.ContainsKey("node-template-repository-url"));
    }

    // S14.3 — a misspelt key ends the build with 2, names the key and its nearest spelling, and clones nothing.
    [Fact]
    public void S14_3_MisspeltKey_ExitsTwoBeforeTheClone()
    {
        WriteFile("app-dirs: site");

        var (exitCode, output) = RunBuild();

        Assert.True(exitCode == 2, $"expected exit 2, got {exitCode}:\n{output}");
        Assert.Contains("UnknownKey", output, StringComparison.Ordinal);
        Assert.Contains("'app-dirs'", output, StringComparison.Ordinal);
        Assert.Contains("'app-dir'", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_templateDir), "S14.3: the template was cloned");
        Assert.False(Directory.Exists(Path.Combine(_root, "site")), "S14.3: the application directory was created");
        Assert.Empty(Calls);
    }

    // S14.4 — file values select the application directory and the package manager.
    [Fact]
    public void S14_4_FileValuesDriveTheBuild()
    {
        WriteFile("app-dir: site", "package-manager: pnpm", $"node-template-repository-url: {TemplateUrl}");

        AssertSucceeded(RunBuild());

        Assert.True(File.Exists(Path.Combine(_root, "site", "package.json")));
        Assert.Equal(new[] { "setup", "pnpm install @ site", "pnpm run build:prod @ site" }, Calls);
    }

    // S14.4 — an argument still beats the file.
    [Fact]
    public void S14_4_ArgumentBeatsTheFile()
    {
        WriteFile("app-dir: site", "package-manager: pnpm", $"node-template-repository-url: {TemplateUrl}");

        AssertSucceeded(RunBuild("--app-dir", "docs"));

        Assert.True(File.Exists(Path.Combine(_root, "docs", "package.json")));
        Assert.False(Directory.Exists(Path.Combine(_root, "site")));
        Assert.Equal(new[] { "setup", "pnpm install @ docs", "pnpm run build:prod @ docs" }, Calls);
    }

    // S14.4 — a false in the file is kept, not turned back into the true default.
    [Fact]
    public void S14_4_FalseInTheFileIsKept()
    {
        WriteFile("is-production: false", "skip-install: true", $"node-template-repository-url: {TemplateUrl}");

        AssertSucceeded(RunBuild());

        Assert.Equal(new[] { "setup" }, Calls);
    }

    // S14.5 — the PowerShell spellings still work, and an unbound one does not override the file.
    [Fact]
    public void S14_5_WrapperSpellingsAreForwarded()
    {
        WriteFile("app-dir: from-file");

        AssertSucceeded(RunWrapper(
            "-AppDir", "site", "-PackageManager", "yarn", "-IsProduction:$false", "-NodeTemplateRepositoryUrl", TemplateUrl));

        Assert.True(File.Exists(Path.Combine(_root, "site", "package.json")));
        Assert.False(Directory.Exists(Path.Combine(_root, "from-file")));
        Assert.Equal(new[] { "setup", "yarn install @ site" }, Calls);
    }

    // S14.5 — only bound values are forwarded: the file decides what the wrapper was not given.
    [Fact]
    public void S14_5_UnboundWrapperValuesLeaveTheFileInCharge()
    {
        WriteFile("app-dir: site", "package-manager: pnpm", "is-production: false", $"node-template-repository-url: {TemplateUrl}");

        AssertSucceeded(RunWrapper("-SkipInstall"));

        Assert.True(File.Exists(Path.Combine(_root, "site", "package.json")));
        Assert.Equal(new[] { "setup" }, Calls);
    }

    // S14.6 — with no file, the steps run in the same order: clone (#branch), copy without overwrite,
    // template-setup.ps1 then its removal, install, build:prod.
    [Fact]
    public void S14_6_NoFile_StepsRunInOrder()
    {
        Directory.CreateDirectory(Path.Combine(_root, "documentation"));
        File.WriteAllText(Path.Combine(_root, "documentation", "keep.txt"), "from-project\n");
        File.WriteAllText(Path.Combine(_root, "template-run.ps1"), "# dev server\n");

        var (exitCode, output) = RunBuild("--node-template-repository-url", TemplateUrl + "#alt");
        AssertSucceeded((exitCode, output));

        var appDir = Path.Combine(_root, "documentation");
        Assert.True(File.Exists(Path.Combine(appDir, "alt.txt")), "the #branch suffix did not select the branch");
        Assert.Equal("from-project\n", File.ReadAllText(Path.Combine(appDir, "keep.txt")));
        Assert.False(File.Exists(Path.Combine(_root, "template-setup.ps1")), "template-setup.ps1 was not removed");
        Assert.Equal(new[] { "setup", "npm install @ documentation", "npm run build:prod @ documentation" }, Calls);
        Assert.Contains("[INFO] Start the dev server: " + Path.Combine(_root, "template-run.ps1"), output, StringComparison.Ordinal);
    }

    // The launcher was template-build.ps1 before the template renamed it; an older template branch still has
    // that name, so it is named when template-run.ps1 is absent, and template-run.ps1 wins when both exist.
    [Theory]
    [InlineData(new[] { "template-build.ps1" }, "template-build.ps1")]
    [InlineData(new[] { "template-run.ps1", "template-build.ps1" }, "template-run.ps1")]
    public void DevServerHint_NamesTheLauncher_PreferringTheNewName(string[] present, string named)
    {
        Directory.CreateDirectory(Path.Combine(_root, "documentation"));
        foreach (var file in present)
        {
            File.WriteAllText(Path.Combine(_root, file), "# dev server\n");
        }

        var (exitCode, output) = RunBuild();
        AssertSucceeded((exitCode, output));

        Assert.Contains("[INFO] Start the dev server: " + Path.Combine(_root, named), output, StringComparison.Ordinal);
        Assert.DoesNotContain("for Local Build", output, StringComparison.Ordinal);
    }

    // S14.6 — a failing step's status is the build's status.
    [Fact]
    public void S14_6_FailingStepStatusIsTheBuildStatus()
    {
        File.WriteAllText(Path.Combine(_fakeBin, "npm.ps1"), "exit 7\n");

        var (exitCode, output) = RunBuild("--node-template-repository-url", TemplateUrl);

        Assert.True(exitCode == 7, $"expected exit 7, got {exitCode}:\n{output}");
    }
}
