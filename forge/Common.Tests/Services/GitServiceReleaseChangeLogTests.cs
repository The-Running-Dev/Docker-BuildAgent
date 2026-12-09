using Moq;
using Xunit;
using Microsoft.Extensions.Logging;

using Entities;
using Services;
using Utilities;

namespace Common.Tests.Services;

/// <summary>
/// Tests for the <c>releases</c> change log source: one section per tag plus an Unreleased section, written
/// between markers so a rerun replaces the generated block and keeps the rest of the file.
/// </summary>
public sealed class GitServiceReleaseChangeLogTests : IDisposable
{
    private const string TagList = "log --simplify-by-decoration --decorate-refs=refs/tags/ --pretty=format:%cs%x09%D HEAD";

    private const string CommitFormat = " --pretty=format:%h%x09%an%x09%ad%x09%s --date=short";

    private readonly Dictionary<string, string[]> _answers = new();

    private readonly List<string> _calls = [];

    private readonly GitService _gitService;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "build-agent-changelog-tests", Guid.NewGuid().ToString("N"));

    public GitServiceReleaseChangeLogTests()
    {
        _gitService = new GitService(new Mock<ILogger<GitService>>().Object, FakeGit);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private IReadOnlyList<string> FakeGit(string arguments)
    {
        _calls.Add(arguments);

        return _answers.TryGetValue(arguments, out var lines)
            ? lines
            : throw new InvalidOperationException($"Unexpected git call: {arguments}");
    }

    private void AnswerTags(params string[] lines) => _answers[TagList] = lines;

    private void AnswerCommits(string range, params string[] lines) => _answers[$"log {range}{CommitFormat}"] = lines;

    private void SeedTwoReleases()
    {
        AnswerTags("2026-02-01\tHEAD -> main", "2026-01-20\ttag: v1.1.0", "2026-01-10\ttag: v1.0.0", "2026-01-01\t");
        AnswerCommits("v1.1.0..HEAD", "c4\tme\t2026-02-01\tfeat: four");
        AnswerCommits("v1.0.0..v1.1.0", "c3\tme\t2026-01-20\tfix: three", "c2\tme\t2026-01-15\tfeat: two");
        AnswerCommits("v1.0.0", "c1\tme\t2026-01-10\tfeat: one");
    }

    [Fact]
    public void GetReleases_SplitsHistoryAtEachTag_NewestFirst()
    {
        SeedTwoReleases();

        var releases = _gitService.GetReleases();

        Assert.Equal([null, "v1.1.0", "v1.0.0"], releases.Select(r => r.Tag));
        Assert.Equal(["2026-01-20", "2026-01-10"], releases.Skip(1).Select(r => r.Date));
        Assert.Equal(["feat: four"], releases[0].Commits.Select(c => c.Message));
        Assert.Equal(["fix: three", "feat: two"], releases[1].Commits.Select(c => c.Message));
        Assert.Equal(["feat: one"], releases[2].Commits.Select(c => c.Message));
    }

    [Fact]
    public void GetReleases_WithAReleaseAndAPreReleaseOnOneCommit_GivesTheCommitsToTheRelease()
    {
        AnswerTags("2026-01-10\ttag: v1.0.0, tag: v1.0.0-rc");
        AnswerCommits("v1.0.0-rc..HEAD");
        AnswerCommits("v1.0.0..v1.0.0-rc");
        AnswerCommits("v1.0.0", "c1\tme\t2026-01-10\tfeat: one");

        var releases = _gitService.GetReleases();

        Assert.Equal([null, "v1.0.0-rc", "v1.0.0"], releases.Select(r => r.Tag));
        Assert.Empty(releases[1].Commits);
        Assert.Equal(["feat: one"], releases[2].Commits.Select(c => c.Message));
    }

    [Fact]
    public void GetReleases_IgnoresTagsThatAreNotVersions()
    {
        AnswerTags("2026-01-20\ttag: untagged-752d8e4f, tag: 0.2.0", "2026-01-10\ttag: nightly", "2026-01-05\ttag: v0.1.0");
        AnswerCommits("0.2.0..HEAD");
        AnswerCommits("v0.1.0..0.2.0", "c2\tme\t2026-01-20\tfeat: two");
        AnswerCommits("v0.1.0", "c1\tme\t2026-01-05\tfeat: one");

        var releases = _gitService.GetReleases();

        Assert.Equal([null, "0.2.0", "v0.1.0"], releases.Select(r => r.Tag));
    }

    [Fact]
    public void GetReleases_WithoutTags_PutsEveryCommitInUnreleased()
    {
        AnswerTags("2026-01-01\t");
        AnswerCommits("HEAD", "c1\tme\t2026-01-01\tfeat: one");

        var releases = _gitService.GetReleases();

        var release = Assert.Single(releases);
        Assert.Null(release.Tag);
        Assert.Equal(["feat: one"], release.Commits.Select(c => c.Message));
    }

    [Fact]
    public void GenerateChangeLog_ReleasesSource_FormatsEveryRelease()
    {
        SeedTwoReleases();

        var result = _gitService.GenerateChangeLog(new ChangeLogConfig(ChangeLogSource.Releases));

        Assert.Equal(
            "## Unreleased\n\n- feat: four\n\n## v1.1.0 (2026.01.20)\n\n- fix: three\n- feat: two\n\n## v1.0.0 (2026.01.10)\n\n- feat: one\n",
            result);
    }

    [Fact]
    public void WriteChangeLog_ReleasesSource_KeepsCuratedTextAndIsIdempotent()
    {
        SeedTwoReleases();
        var path = Path.Combine(_directory, "docs", "CHANGELOG.md");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# Changelog\n\nCurated intro.\n");
        var config = new ChangeLogConfig(ChangeLogSource.Releases);

        _gitService.WriteChangeLog(path, config);
        var first = File.ReadAllText(path);
        _gitService.WriteChangeLog(path, config);
        var second = File.ReadAllText(path);

        Assert.Equal(first, second);
        Assert.StartsWith($"# Changelog\n\n{ChangeLogDocument.StartMarker}\n\n## Unreleased\n", first);
        Assert.EndsWith($"- feat: one\n\n{ChangeLogDocument.EndMarker}\n\nCurated intro.\n", first);
    }

    [Fact]
    public void WriteChangeLog_ReleasesSource_CreatesAMissingFile()
    {
        SeedTwoReleases();
        var path = Path.Combine(_directory, "CHANGELOG.md");

        _gitService.WriteChangeLog(path, new ChangeLogConfig(ChangeLogSource.Releases));

        Assert.StartsWith($"# Changelog\n\n{ChangeLogDocument.StartMarker}\n", File.ReadAllText(path));
    }
}
