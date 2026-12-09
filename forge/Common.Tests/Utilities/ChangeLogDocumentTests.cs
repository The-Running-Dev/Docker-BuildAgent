using Xunit;

using Utilities;

namespace Common.Tests.Utilities;

public class ChangeLogDocumentTests
{
    private const string Start = ChangeLogDocument.StartMarker;

    private const string End = ChangeLogDocument.EndMarker;

    [Fact]
    public void Merge_WithoutAnExistingFile_WritesATitleAndTheMarkedBlock()
    {
        var result = ChangeLogDocument.Merge(null, "## v1.0.0 (2026.01.01)\n\n- feat: one\n");

        Assert.Equal($"# Changelog\n\n{Start}\n\n## v1.0.0 (2026.01.01)\n\n- feat: one\n\n{End}\n", result);
    }

    [Fact]
    public void Merge_WithMarkers_ReplacesOnlyTheMarkedBlock()
    {
        var existing = $"# Changelog\n\nCurated intro.\n\n{Start}\n\n- old\n\n{End}\n\nFooter kept.\n";

        var result = ChangeLogDocument.Merge(existing, "- new\n");

        Assert.Equal($"# Changelog\n\nCurated intro.\n\n{Start}\n\n- new\n\n{End}\n\nFooter kept.\n", result);
    }

    [Fact]
    public void Merge_RunTwice_IsIdempotent()
    {
        var existing = "# Changelog\n\nCurated intro.\n";

        var once = ChangeLogDocument.Merge(existing, "## Unreleased\n\n- feat: x\n");
        var twice = ChangeLogDocument.Merge(once, "## Unreleased\n\n- feat: x\n");

        Assert.Equal(once, twice);
    }

    [Fact]
    public void Merge_WithoutMarkers_InsertsTheBlockAfterTheTitleAndKeepsTheRest()
    {
        var existing = "# Changelog\n\nCurated intro.\n";

        var result = ChangeLogDocument.Merge(existing, "- new\n");

        Assert.Equal($"# Changelog\n\n{Start}\n\n- new\n\n{End}\n\nCurated intro.\n", result);
    }

    [Fact]
    public void Merge_WithoutMarkersOrTitle_PutsTheBlockFirst()
    {
        var result = ChangeLogDocument.Merge("Some notes.\n", "- new\n");

        Assert.Equal($"{Start}\n\n- new\n\n{End}\n\nSome notes.\n", result);
    }

    [Fact]
    public void Merge_KeepsTheExistingCrLfLineEndings()
    {
        var existing = $"# Changelog\r\n\r\n{Start}\r\n\r\n- old\r\n\r\n{End}\r\n";

        var result = ChangeLogDocument.Merge(existing, "## Unreleased\n\n- new\n");

        Assert.Equal($"# Changelog\r\n\r\n{Start}\r\n\r\n## Unreleased\r\n\r\n- new\r\n\r\n{End}\r\n", result);
    }

    [Fact]
    public void Merge_WithAStartMarkerButNoEndMarker_Throws()
    {
        var existing = $"# Changelog\n\n{Start}\n\n- old\n";

        var ex = Assert.Throws<InvalidOperationException>(() => ChangeLogDocument.Merge(existing, "- new\n"));

        Assert.Contains(End, ex.Message);
    }
}
