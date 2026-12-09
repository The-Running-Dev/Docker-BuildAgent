using Xunit;

using Entities;
using Utilities;

namespace Common.Tests.Utilities;

public class ChangeLogFormatterTests
{
    [Fact]
    public void Format_ReturnsEmpty_WhenNoCommits()
    {
        var result = ChangeLogFormatter.Format(new List<CommitInfo>(), new ChangeLogConfig());

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void Format_IncludesTagHeader_WhenTagProvided()
    {
        var commits = new List<CommitInfo>
        {
            new() { Hash = "abc", Author = "me", Date = "2025-01-01", Message = "feat" }
        };
        var config = new ChangeLogConfig { Tag = "v1.0.0" };

        var result = ChangeLogFormatter.Format(commits, config);

        Assert.Contains("## Since v1.0.0", result);
        Assert.Contains("- feat", result);
    }

    [Fact]
    public void Format_IncludesHashAndAuthor_WhenOptionsEnabled()
    {
        var commits = new List<CommitInfo>
        {
            new() { Hash = "abc", Author = "me", Date = "2025-01-01", Message = "feat" }
        };
        var config = new ChangeLogConfig();
        var options = new ChangeLogFormatOptions { IncludeHash = true, IncludeAuthor = true, DateFormat = "yyyy-MM-dd" };

        var result = ChangeLogFormatter.Format(commits, config, options);

        Assert.Contains("- [abc] feat (me)", result);
        Assert.Contains("### 2025-01-01", result);
    }

    [Fact]
    public void FormatReleases_WritesAnUnreleasedSectionAndOneSectionPerTag()
    {
        var releases = new List<ChangeLogRelease>
        {
            new() { Commits = [new() { Hash = "c3", Author = "me", Date = "2026-02-01", Message = "feat: three" }] },
            new()
            {
                Tag = "v1.1.0",
                Date = "2026-01-15",
                Commits =
                [
                    new() { Hash = "c2", Author = "me", Date = "2026-01-15", Message = "fix: two" },
                    new() { Hash = "c1", Author = "me", Date = "2026-01-10", Message = "feat: one" }
                ]
            }
        };

        var result = ChangeLogFormatter.FormatReleases(releases, new ChangeLogFormatOptions());

        Assert.Equal("## Unreleased\n\n- feat: three\n\n## v1.1.0 (2026.01.15)\n\n- fix: two\n- feat: one\n", result);
    }

    [Fact]
    public void FormatReleases_SkipsSectionsWithoutCommits()
    {
        var releases = new List<ChangeLogRelease>
        {
            new() { Commits = [] },
            new() { Tag = "v1.0.0", Date = "2026-01-01", Commits = [new() { Hash = "c1", Author = "me", Date = "2026-01-01", Message = "feat: one" }] },
            new() { Tag = "v1.0.0-rc", Date = "2026-01-01", Commits = [] }
        };

        var result = ChangeLogFormatter.FormatReleases(releases, new ChangeLogFormatOptions());

        Assert.Equal("## v1.0.0 (2026.01.01)\n\n- feat: one\n", result);
    }

    [Fact]
    public void FormatReleases_AppliesHashAndAuthorOptions()
    {
        var releases = new List<ChangeLogRelease>
        {
            new() { Tag = "v1.0.0", Date = "2026-01-01", Commits = [new() { Hash = "abc", Author = "me", Date = "2026-01-01", Message = "feat" }] }
        };
        var options = new ChangeLogFormatOptions { IncludeHash = true, IncludeAuthor = true, DateFormat = "yyyy-MM-dd" };

        var result = ChangeLogFormatter.FormatReleases(releases, options);

        Assert.Equal("## v1.0.0 (2026-01-01)\n\n- [abc] feat (me)\n", result);
    }

    [Fact]
    public void FormatReleases_ReturnsEmpty_WhenNoSectionHasCommits()
    {
        Assert.Equal(string.Empty, ChangeLogFormatter.FormatReleases([], new ChangeLogFormatOptions()));
    }
}
