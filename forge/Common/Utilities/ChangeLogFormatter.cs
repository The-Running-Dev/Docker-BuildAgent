using System;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Collections.Generic;

using Entities;

namespace Utilities;

/// <summary>
/// Utility class for formatting change logs from commit data.
/// </summary>
public static class ChangeLogFormatter
{
    /// <summary>
    /// Formats a list of commits into a change log string with default formatting.
    /// </summary>
    /// <param name="commits">The list of commits to format.</param>
    /// <param name="config">The change log configuration.</param>
    /// <returns>A formatted change log string.</returns>
    public static string Format(List<CommitInfo> commits, ChangeLogConfig config)
    {
        return Format(commits, config, new ChangeLogFormatOptions());
    }

    /// <summary>
    /// Formats a list of commits into a change log string with custom formatting options.
    /// </summary>
    /// <param name="commits">The list of commits to format.</param>
    /// <param name="config">The change log configuration.</param>
    /// <param name="options">The formatting options.</param>
    /// <returns>A formatted change log string.</returns>
    public static string Format(List<CommitInfo> commits, ChangeLogConfig config, ChangeLogFormatOptions options)
    {
        if (commits.Count == 0)
        {
            return string.Empty;
        }

        // Group commits by date (descending: latest date first)
        var commitsByDate = commits
            .GroupBy(c => DateTime.Parse(c.Date).ToString(options.DateFormat))
            .OrderByDescending(g => g.Key);

        var today = DateTime.UtcNow.ToString(options.DateFormat);
        var changelogBuilder = new StringBuilder();
        
        // Add header
        var header = config.Tag == null 
            ? $"## History ({today})"
            : $"## Since {config.Tag} ({today})";
        changelogBuilder.AppendLine($"{header}\n");

        // Add commits grouped by date
        foreach (var group in commitsByDate)
        {
            changelogBuilder.AppendLine($"### {group.Key}\n");

            foreach (var commit in group)
            {
                changelogBuilder.AppendLine(FormatCommit(commit, options));
            }

            changelogBuilder.AppendLine();
        }

        return changelogBuilder.ToString();
    }

    /// <summary>
    /// Formats release sections into a change log: <c>## Unreleased</c> for commits after the last tag, then
    /// <c>## {tag} ({date})</c> for each tag, newest first. Sections without commits are left out.
    /// </summary>
    /// <param name="releases">The release sections, newest first.</param>
    /// <param name="options">The formatting options.</param>
    /// <returns>The change log with <c>\n</c> line endings, or an empty string when no section has commits.</returns>
    public static string FormatReleases(IReadOnlyList<ChangeLogRelease> releases, ChangeLogFormatOptions options)
    {
        ArgumentNullException.ThrowIfNull(releases);
        ArgumentNullException.ThrowIfNull(options);

        var builder = new StringBuilder();

        foreach (var release in releases.Where(r => r.Commits.Count > 0))
        {
            if (builder.Length > 0)
            {
                builder.Append('\n');
            }

            var heading = release.Tag == null
                ? "## Unreleased"
                : string.IsNullOrWhiteSpace(release.Date)
                    ? $"## {release.Tag}"
                    : $"## {release.Tag} ({FormatDate(release.Date, options)})";

            builder.Append(heading).Append("\n\n");

            foreach (var commit in release.Commits)
            {
                builder.Append(FormatCommit(commit, options)).Append('\n');
            }
        }

        return builder.ToString();
    }

    private static string FormatCommit(CommitInfo commit, ChangeLogFormatOptions options)
    {
        var line = options.IncludeHash
            ? $"- [{commit.Hash}] {commit.Message}"
            : $"- {commit.Message}";

        return options.IncludeAuthor ? $"{line} ({commit.Author})" : line;
    }

    private static string FormatDate(string date, ChangeLogFormatOptions options) =>
        DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.ToString(options.DateFormat, CultureInfo.InvariantCulture)
            : date;
}

/// <summary>
/// Options for formatting change logs.
/// </summary>
public class ChangeLogFormatOptions
{
    /// <summary>
    /// Gets or sets the date format for the generated timestamp.
    /// </summary>
    public string DateFormat { get; set; } = "yyyy.MM.dd";

    /// <summary>
    /// Gets or sets whether to include commit hashes in the output.
    /// </summary>
    public bool IncludeHash { get; set; } = false;

    /// <summary>
    /// Gets or sets whether to include author names in the output.
    /// </summary>
    public bool IncludeAuthor { get; set; } = false;
}