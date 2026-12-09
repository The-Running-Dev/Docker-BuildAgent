using System.IO;
using System.Linq;

using Xunit;
using YamlDotNet.RepresentationModel;

namespace Release.Tests;

/// <summary>
/// One release workflow takes both a manual run and a pushed version tag (2026-12-09 decision), so
/// nuget.org needs a single trusted publishing policy, which names one workflow file. Parses the
/// actual workflow YAML so a trigger moved back into its own file is caught here.
/// </summary>
public sealed class ReleaseWorkflowTriggerTests
{
    private static string WorkflowsDirectory()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, ".github")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, ".github", "workflows");
    }

    private static YamlMappingNode LoadReleaseWorkflow()
    {
        using var reader = new StreamReader(Path.Combine(WorkflowsDirectory(), "release.yml"));
        var stream = new YamlStream();
        stream.Load(reader);
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static YamlNode Child(YamlMappingNode node, string key)
    {
        Assert.True(node.Children.TryGetValue(new YamlScalarNode(key), out var child), $"'{key}' is missing.");
        return child!;
    }

    [Fact]
    public void ReleaseWorkflow_RunsOnDispatchAndOnPushedVersionTags()
    {
        var on = (YamlMappingNode)Child(LoadReleaseWorkflow(), "on");

        Assert.True(on.Children.ContainsKey(new YamlScalarNode("workflow_dispatch")), "release.yml must keep its manual trigger.");

        var push = (YamlMappingNode)Child(on, "push");
        var tags = ((YamlSequenceNode)Child(push, "tags")).Children.Select(t => ((YamlScalarNode)t).Value).ToList();
        Assert.Equal(new[] { "v*" }, tags);
        Assert.False(push.Children.ContainsKey(new YamlScalarNode("branches")), "A branch push must not release.");
    }

    [Fact]
    public void ReleaseWorkflow_PassesThePushedTagOnlyOnATagPush()
    {
        var jobs = (YamlMappingNode)Child(LoadReleaseWorkflow(), "jobs");
        var steps = (YamlSequenceNode)Child((YamlMappingNode)Child(jobs, "Release"), "steps");
        var publish = steps.Children.Cast<YamlMappingNode>()
            .Single(s => s.Children.TryGetValue(new YamlScalarNode("uses"), out var uses)
                && ((YamlScalarNode)uses).Value == "./.github/actions/publish-release");

        var tag = ((YamlScalarNode)Child((YamlMappingNode)Child(publish, "with"), "tag")).Value;
        Assert.Equal("${{ github.event_name == 'push' && github.ref_name || '' }}", tag);
    }

    [Fact]
    public void NoOtherWorkflow_RunsOnPushedVersionTags()
    {
        var others = Directory.GetFiles(WorkflowsDirectory(), "*.yml")
            .Where(f => Path.GetFileName(f) != "release.yml")
            .Where(f => File.ReadAllLines(f).Any(line => line.Trim() is "- 'v*'" or "- \"v*\"" or "- v*"))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(others);
    }
}
