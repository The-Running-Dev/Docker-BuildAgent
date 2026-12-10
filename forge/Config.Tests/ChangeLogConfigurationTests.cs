using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Xunit;

namespace Config.Tests;

/// <summary>
/// S15 — the change log settings are build settings of <c>ForgeParams</c>, so the project configuration file
/// can set them. Each case runs the real Forge entry point against a temporary git repository with one commit.
/// </summary>
public sealed class ChangeLogConfigurationTests : IDisposable
{
    private readonly string _root;

    public ChangeLogConfigurationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "changelog-config-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        Git("init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(_root, "readme.txt"), "fixture\n");
        Git("add", "readme.txt");
        Git("commit", "-q", "-m", "feat: first change");
        Git("remote", "add", "origin", "https://github.com/example/changelog-fixture.git");
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Git(params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = _root,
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

    private static string ForgeDll
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var configuration = dir.Parent!.Name;
            var forgeDir = dir.Parent.Parent!.Parent!.Parent!.FullName;
            var dll = Path.Combine(forgeDir, "Forge", "bin", configuration, "Forge.dll");
            Assert.True(File.Exists(dll), $"Build type DLL not found: {dll}");

            return dll;
        }
    }

    private (int ExitCode, string Output) RunForge(params string[] arguments)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { ForgeDll, "--root", _root, "--notifications", "false" }.Concat(arguments))
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment["NUKE_TELEMETRY_OPTOUT"] = "1";

        // An outer build's values must not stand in for the file or the flags under test.
        foreach (var name in new[] { "ChangeLogFile", "ChangeLogSource", "DryRun", "ForcePush", "RepositoryUrl" })
        {
            info.Environment.Remove(name);
        }

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(120_000), "Forge did not exit");

        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private void WriteFile(params string[] parameters) =>
        File.WriteAllLines(
            Path.Combine(_root, "buildagent.yml"),
            new[] { "schemaVersion: 1", "buildType: forge", "parameters:" }.Concat(parameters.Select(p => "  " + p)));

    private string InRoot(string relative) => Path.Combine(new[] { _root }.Concat(relative.Split('/')).ToArray());

    private static void AssertSucceeded((int ExitCode, string Output) result) =>
        Assert.True(result.ExitCode == 0, $"expected exit 0, got {result.ExitCode}:\n{result.Output}");

    private static IEnumerable<string> MarkdownFiles(string root) =>
        Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar));

    // S15.2 — no file and no --change-log-file: the change log is CHANGELOG.md under the root directory.
    [Fact]
    public void S15_2_NoFileNoFlag_WritesChangeLogInTheRoot()
    {
        var result = RunForge("--change-log-source", "all");

        AssertSucceeded(result);
        Assert.True(File.Exists(InRoot("CHANGELOG.md")), "S15.2: CHANGELOG.md was not written");
        Assert.Contains("first change", File.ReadAllText(InRoot("CHANGELOG.md")), StringComparison.Ordinal);
    }

    // S15.2 — --change-log-file keeps its name and behaviour.
    [Fact]
    public void S15_2_FlagSuppliedFile_WritesThere()
    {
        Directory.CreateDirectory(InRoot("docs"));

        var result = RunForge("--change-log-source", "all", "--change-log-file", "docs/CHANGES.md");

        AssertSucceeded(result);
        Assert.True(File.Exists(InRoot("docs/CHANGES.md")), "S15.2: docs/CHANGES.md was not written");
        Assert.False(File.Exists(InRoot("CHANGELOG.md")), "S15.2: CHANGELOG.md was written as well");
    }

    // S15.3 — the project configuration file sets the change log file (and source).
    [Fact]
    public void S15_3_FileSuppliedFile_WritesThere()
    {
        WriteFile("change-log-file: HISTORY.md", "change-log-source: all");

        var result = RunForge();

        AssertSucceeded(result);
        Assert.True(File.Exists(InRoot("HISTORY.md")), "S15.3: HISTORY.md was not written");
        Assert.Contains("first change", File.ReadAllText(InRoot("HISTORY.md")), StringComparison.Ordinal);
        Assert.False(File.Exists(InRoot("CHANGELOG.md")), "S15.3: CHANGELOG.md was written as well");
    }

    // S15.3 with S7 precedence — the argument still beats the file.
    [Fact]
    public void S15_3_FlagBeatsTheFile()
    {
        WriteFile("change-log-file: HISTORY.md", "change-log-source: all");

        var result = RunForge("--change-log-file", "FROM-FLAG.md");

        AssertSucceeded(result);
        Assert.True(File.Exists(InRoot("FROM-FLAG.md")), "the flag value was not used");
        Assert.False(File.Exists(InRoot("HISTORY.md")), "the file value beat the flag");
    }

    // S15.3 — a misspelt key fails with UnknownKey naming the real key, exits 2, and writes no change log.
    [Fact]
    public void S15_3_MisspeltKey_ExitsTwoAndWritesNoChangeLog()
    {
        WriteFile("change-log-files: HISTORY.md", "change-log-source: all");

        var (exitCode, output) = RunForge();

        Assert.True(exitCode == 2, $"expected exit 2, got {exitCode}:\n{output}");
        Assert.Contains("UnknownKey", output, StringComparison.Ordinal);
        Assert.Contains("'change-log-files'", output, StringComparison.Ordinal);
        Assert.Contains("'change-log-file'", output, StringComparison.Ordinal);
        Assert.Empty(MarkdownFiles(_root));
    }
}
