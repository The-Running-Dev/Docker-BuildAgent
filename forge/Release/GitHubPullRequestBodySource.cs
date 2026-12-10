#nullable enable

using System.Threading.Tasks;

using Octokit;

namespace Release;

/// <summary>Reads a pull request's description from GitHub. A number that names an issue, or nothing, is null.</summary>
public sealed class GitHubPullRequestBodySource : IPullRequestBodySource
{
    private readonly string _owner;
    private readonly string _repo;
    private readonly IGitHubClient _client;

    public GitHubPullRequestBodySource(string owner, string repo, string token, IGitHubClient? client = null)
    {
        _owner = owner;
        _repo = repo;
        _client = client ?? new GitHubClient(new ProductHeaderValue("NukeBuild")) { Credentials = new Credentials(token) };
    }

    public async Task<string?> GetBodyAsync(int number)
    {
        try
        {
            var pullRequest = await _client.PullRequest.Get(_owner, _repo, number).ConfigureAwait(false);
            return pullRequest.Body ?? string.Empty;
        }
        catch (NotFoundException)
        {
            return null;
        }
    }
}
