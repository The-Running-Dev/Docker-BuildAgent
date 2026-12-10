#nullable enable

using System.Threading.Tasks;

namespace Release;

/// <summary>The description of a pull request, read to honour its "Skip release notes" box.</summary>
public interface IPullRequestBodySource
{
    /// <summary>Returns the pull request's description, or null when no pull request has that number.</summary>
    Task<string?> GetBodyAsync(int number);
}
