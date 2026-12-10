#nullable enable

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

using Moq;

using Octokit;

using Xunit;

namespace Release.Tests;

/// <summary>
/// Generated release notes leave out the commits whose pull request ticks "Skip release notes".
/// </summary>
public sealed class ReleaseNotesSkipFilterTests
{
    private const string Skip = "## Release Impact\n- [ ] Include in release notes\n- [x] Skip release notes (internal/maintenance changes)\n";
    private const string Include = "## Release Impact\n- [x] Include in release notes\n- [ ] Skip release notes (internal/maintenance changes)\n";
    private const string Neither = "## Release Impact\n- [ ] Include in release notes\n- [ ] Skip release notes (internal/maintenance changes)\n";

    private sealed class FakeBodies : IPullRequestBodySource
    {
        private readonly Dictionary<int, string?> _bodies;
        private readonly Exception? _failure;

        public FakeBodies(Dictionary<int, string?> bodies, Exception? failure = null)
        {
            _bodies = bodies;
            _failure = failure;
        }

        public List<int> Asked { get; } = new();

        public Task<string?> GetBodyAsync(int number)
        {
            Asked.Add(number);
            if (_failure != null)
            {
                throw _failure;
            }

            return Task.FromResult(_bodies.TryGetValue(number, out var body) ? body : null);
        }
    }

    [Fact]
    public async Task DropsCommitsWhosePullRequestTicksSkip_AndKeepsTheRestInOrder()
    {
        var bodies = new FakeBodies(new Dictionary<int, string?> { [1] = Skip, [2] = Include, [3] = Neither, [4] = Skip });

        var kept = await ReleaseNotesSkipFilter.FilterAsync(
            new[] { "chore: one (#1)", "feat: two (#2)", "fix: three (#3)", "docs: four (#4)" }, bodies);

        Assert.Equal(new[] { "feat: two (#2)", "fix: three (#3)" }, kept);
    }

    [Fact]
    public async Task KeepsCommitsWithNoPullRequestNumber_WithoutAskingGitHub()
    {
        var bodies = new FakeBodies(new Dictionary<int, string?>());

        var kept = await ReleaseNotesSkipFilter.FilterAsync(new[] { "fix: direct push", "see #5 for details" }, bodies);

        Assert.Equal(new[] { "fix: direct push", "see #5 for details" }, kept);
        Assert.Empty(bodies.Asked);
    }

    [Fact]
    public async Task KeepsCommitsWhoseNumberNamesNoPullRequest()
    {
        var kept = await ReleaseNotesSkipFilter.FilterAsync(new[] { "fix: issue reference (#9)" }, new FakeBodies(new Dictionary<int, string?>()));

        Assert.Equal(new[] { "fix: issue reference (#9)" }, kept);
    }

    public static TheoryData<Exception> ReadFailures() => new()
    {
        new HttpRequestException("boom"),
        new ApiException("boom", System.Net.HttpStatusCode.InternalServerError),
    };

    [Theory]
    [MemberData(nameof(ReadFailures))]
    public async Task KeepsTheCommitWithAWarning_WhenThePullRequestCannotBeRead(Exception failure)
    {
        var warnings = new List<string>();
        var bodies = new FakeBodies(new Dictionary<int, string?>(), failure);

        var kept = await ReleaseNotesSkipFilter.FilterAsync(new[] { "chore: one (#1)" }, bodies, warnings.Add);

        Assert.Equal(new[] { "chore: one (#1)" }, kept);
        Assert.Contains(warnings, w => w.Contains("#1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Skip, true)]
    [InlineData("- [X] Skip release notes", true)]
    [InlineData("* [x] skip release notes", true)]
    [InlineData(Include, false)]
    [InlineData(Neither, false)]
    [InlineData("- [x] Include in release notes\n- [x] Skip release notes", false)]
    [InlineData("Ticking - [x] Skip release notes mid-line does not count", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSkipped_ReadsTheTickedBox(string? body, bool expected)
    {
        Assert.Equal(expected, ReleaseNotesSkipFilter.IsSkipped(body));
    }

    [Fact]
    public async Task GitHubSource_ReturnsNullForANumberThatIsNoPullRequest()
    {
        var pulls = new Mock<IPullRequestsClient>();
        pulls.Setup(p => p.Get("owner", "repo", 7)).ThrowsAsync(new NotFoundException("no", System.Net.HttpStatusCode.NotFound));
        var client = new Mock<IGitHubClient>();
        client.SetupGet(c => c.PullRequest).Returns(pulls.Object);

        Assert.Null(await new GitHubPullRequestBodySource("owner", "repo", "token", client.Object).GetBodyAsync(7));
    }
}
