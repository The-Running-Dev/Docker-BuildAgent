#nullable enable

using System;

namespace Utilities;

/// <summary>
/// Places a generated change log in a file between markers, so a rerun replaces only what it wrote before and
/// keeps any text written by hand around it.
/// </summary>
public static class ChangeLogDocument
{
    /// <summary>
    /// The line that opens the generated block.
    /// </summary>
    public const string StartMarker = "<!-- forge:changelog:start -->";

    /// <summary>
    /// The line that closes the generated block.
    /// </summary>
    public const string EndMarker = "<!-- forge:changelog:end -->";

    /// <summary>
    /// Returns the file content with <paramref name="generated"/> between the markers.
    /// </summary>
    /// <param name="existing">The current file content, or null when the file does not exist.</param>
    /// <param name="generated">The generated change log.</param>
    /// <returns>
    /// The content to write. A missing file gets a title and the block; a file with both markers has only the
    /// text between them replaced; a file without markers gets the block after its first-line title, or at the
    /// top. The file's existing line endings are kept.
    /// </returns>
    /// <exception cref="InvalidOperationException">Thrown when the file has a start marker without an end marker.</exception>
    public static string Merge(string? existing, string generated)
    {
        ArgumentNullException.ThrowIfNull(generated);

        var newline = existing?.Contains("\r\n", StringComparison.Ordinal) == true ? "\r\n" : "\n";
        var body = generated.Replace("\r\n", "\n").Trim('\n').Replace("\n", newline);
        var block = $"{StartMarker}{newline}{newline}{body}{newline}{newline}{EndMarker}";

        if (string.IsNullOrEmpty(existing))
        {
            return $"# Changelog{newline}{newline}{block}{newline}";
        }

        var start = existing.IndexOf(StartMarker, StringComparison.Ordinal);

        if (start >= 0)
        {
            var end = existing.IndexOf(EndMarker, start, StringComparison.Ordinal);

            if (end < 0)
            {
                throw new InvalidOperationException(
                    $"The Changelog Has '{StartMarker}' but No '{EndMarker}' After It; Add the End Marker or Remove Both.");
            }

            return existing[..start] + block + existing[(end + EndMarker.Length)..];
        }

        if (existing.StartsWith("# ", StringComparison.Ordinal))
        {
            var titleEnd = existing.IndexOf('\n');

            if (titleEnd < 0)
            {
                return $"{existing}{newline}{newline}{block}{newline}";
            }

            var title = existing[..(titleEnd + 1)];
            var rest = existing[(titleEnd + 1)..].TrimStart('\r', '\n');

            return rest.Length == 0
                ? $"{title}{newline}{block}{newline}"
                : $"{title}{newline}{block}{newline}{newline}{rest}";
        }

        return $"{block}{newline}{newline}{existing}";
    }
}
