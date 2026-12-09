#nullable enable

using System.Collections.Generic;

namespace Entities;

/// <summary>
/// One section of a release change log: the commits a tag added since the tag before it, or the commits since the
/// last tag when <see cref="Tag"/> is null.
/// </summary>
public class ChangeLogRelease
{
    /// <summary>
    /// Gets or sets the tag that closes this section, or null for the unreleased commits after the last tag.
    /// </summary>
    public string? Tag { get; set; }

    /// <summary>
    /// Gets or sets the date of the tagged commit as <c>yyyy-MM-dd</c>, or null for the unreleased section.
    /// </summary>
    public string? Date { get; set; }

    /// <summary>
    /// Gets or sets the commits in this section, newest first.
    /// </summary>
    public List<CommitInfo> Commits { get; set; } = [];
}
