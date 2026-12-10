#nullable enable

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Octokit;

namespace Release;

/// <summary>
/// Drops from the generated notes every commit whose pull request ticks "Skip release notes" in the
/// pull request template's Release Impact section. A squash-merged commit names its pull request
/// with a trailing <c>(#N)</c>; a commit without one, or whose number names no pull request, stays.
/// A pull request that ticks "Include in release notes" as well stays. A pull request that cannot
/// be read is kept with a warning: the notes then list too much rather than stop the release.
/// </summary>
public static class ReleaseNotesSkipFilter
{
    private static readonly Regex PullRequestNumber = new(@"\(#(\d+)\)\s*$", RegexOptions.Compiled);

    private static readonly Regex SkipTicked = new(
        @"^\s*[-*]\s*\[[xX]\]\s*Skip release notes\b", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static readonly Regex IncludeTicked = new(
        @"^\s*[-*]\s*\[[xX]\]\s*Include in release notes\b", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    public static async Task<IReadOnlyList<string>> FilterAsync(
        IReadOnlyList<string> commitSubjects, IPullRequestBodySource pullRequests, Action<string>? warn = null)
    {
        var kept = new List<string>();
        foreach (var subject in commitSubjects)
        {
            var match = PullRequestNumber.Match(subject);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var number))
            {
                kept.Add(subject);
                continue;
            }

            string? body;
            try
            {
                body = await pullRequests.GetBodyAsync(number).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ApiException or HttpRequestException)
            {
                warn?.Invoke($"Could not read pull request #{number} ({ex.Message}); its commit stays in the release notes.");
                kept.Add(subject);
                continue;
            }

            if (!IsSkipped(body))
            {
                kept.Add(subject);
            }
        }

        return kept;
    }

    /// <summary>True when the description ticks "Skip release notes" and does not tick "Include in release notes".</summary>
    public static bool IsSkipped(string? body) =>
        body != null && SkipTicked.IsMatch(body) && !IncludeTicked.IsMatch(body);
}
