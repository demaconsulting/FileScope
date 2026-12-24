namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Unit tests of the PathErrors unit: exception types, the message catalog, and decisions.
/// </summary>
public class PathErrorsTests
{
    /// <summary>
    ///     Validates that an input fault is an ArgumentException carrying the fault, input, and hint.
    /// </summary>
    [Fact]
    public void PathErrors_PathException_IsArgumentExceptionWithFacts()
    {
        // Act: create an input fault
        var ex = new PathException(PathFault.DriveRelative, "C:docs");

        // Assert: type and facts
        Assert.IsType<ArgumentException>(ex, exactMatch: false);
        Assert.Equal(PathFault.DriveRelative, ex.Fault);
        Assert.Equal("C:docs", ex.Input);
        Assert.Equal("write 'C:/docs' or a relative path", ex.Hint);
    }

    /// <summary>
    ///     Validates that an access refusal is an UnauthorizedAccessException carrying the fault and input.
    /// </summary>
    [Fact]
    public void PathErrors_PathAccessException_IsUnauthorizedAccessExceptionWithFacts()
    {
        // Act: create an access refusal
        var ex = new PathAccessException(PathFault.OutsideRoots, "../secret.txt");

        // Assert: type and facts
        Assert.IsType<UnauthorizedAccessException>(ex, exactMatch: false);
        Assert.Equal(PathFault.OutsideRoots, ex.Fault);
        Assert.Equal("../secret.txt", ex.Input);
    }

    /// <summary>
    ///     Validates that the message of each fault shown in the command-line contract is exactly what the catalog
    ///     produces, so the documented lines and the implementation cannot drift apart.
    /// </summary>
    [Fact]
    public void PathErrors_Messages_MatchCommandLineContractExamples()
    {
        // Act and assert: the contract prints `Error: ` plus the catalog message
        Assert.Equal(
            "Path 'C:docs/*.md' is drive-relative; write 'C:/docs/*.md' or a relative path.",
            PathDecision.Refuse(PathFault.DriveRelative, "C:docs/*.md").Message);
        Assert.Equal(
            "Path '../secret.txt' is outside the allowed roots; add a folder that contains it to the allowed roots.",
            PathDecision.Refuse(PathFault.OutsideRoots, "../secret.txt").Message);
        Assert.Equal(
            "Path 'docs/shared/a.md' passes through the symbolic link or junction 'docs/shared' that the scope refuses; name the link's target directly or use a link mode that allows links.",
            PathDecision.RefuseLink("docs/shared/a.md", "docs/shared").Message);
        Assert.Equal(
            "Path 'docs/missing.md' does not exist.",
            PathDecision.Refuse(PathFault.NotFound, "docs/missing.md").Message);
        Assert.Equal(
            "Path 'notes.md' names a file with more than one hard link; copy the file instead of hard-linking it.",
            PathDecision.Refuse(PathFault.HardLinkRefused, "notes.md").Message);
    }

    /// <summary>
    ///     Validates that a link refusal with a link path names it in the message (as a component before the end, or as
    ///     the path itself), carries it in the decision and in the exception of the throwing form with the same message,
    ///     round-trips it through the exception, and takes it into the decision's equality.
    /// </summary>
    [Fact]
    public void PathErrors_LinkRefused_LinkPath_NamedInMessageAndException()
    {
        // Act
        var through = PathDecision.RefuseLink("docs/shared/a.md", "docs/shared");
        var itself = PathDecision.RefuseLink("out/link", "out/link", "use Delete to remove the link itself");
        var access = Assert.IsType<PathAccessException>(through.ToException());
        var roundTrip = access.ToDecision();

        // Assert
        Assert.Equal("docs/shared", through.LinkPath);
        Assert.Equal(
            "Path 'docs/shared/a.md' passes through the symbolic link or junction 'docs/shared' that the scope refuses; name the link's target directly or use a link mode that allows links.",
            through.Message);
        Assert.Equal(
            "Path 'out/link' is a symbolic link or junction that the scope refuses; use Delete to remove the link itself.",
            itself.Message);
        Assert.Equal("docs/shared", access.LinkPath);
        Assert.Equal(through.Message, access.Message);
        Assert.Equal(through, roundTrip);
        Assert.NotEqual(through, through with { LinkPath = null });
        Assert.Contains("LinkPath = docs/shared", through.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that a link refusal without a link path keeps the message it had before link paths existed, and that
    ///     every other refusal, an allowed decision, and an exception built with a public constructor have no link path.
    /// </summary>
    [Fact]
    public void PathErrors_LinkRefused_NoLinkPath_MessageUnchanged()
    {
        // Act
        var unnamed = PathDecision.RefuseLink("docs/shared", null);
        var legacy = PathDecision.Refuse(PathFault.LinkRefused, "docs/shared");
        var other = PathDecision.Refuse(PathFault.OutsideRoots, "../x");
        var constructed = new PathAccessException(PathFault.LinkRefused, "docs/shared");

        // Assert
        Assert.Equal(legacy, unnamed);
        Assert.Null(unnamed.LinkPath);
        Assert.Equal(
            "Path 'docs/shared' passes through a symbolic link or junction that the scope refuses; name the link's target directly or use a link mode that allows links.",
            unnamed.Message);
        Assert.Null(other.LinkPath);
        Assert.Null(PathDecision.Allow("x").LinkPath);
        Assert.Null(constructed.LinkPath);
        Assert.Equal(unnamed.Message, constructed.Message);
    }

    /// <summary>
    ///     Validates that a refused decision becomes the exception type of its fault category.
    /// </summary>
    [Fact]
    public void PathErrors_ToException_MapsFaultCategory()
    {
        // Act / Assert: input fault, access refusal, and missing entry
        Assert.IsType<PathException>(PathDecision.Refuse(PathFault.Escapes, "x").ToException());
        Assert.IsType<PathException>(PathDecision.Refuse(PathFault.InvalidPattern, "x").ToException());
        Assert.IsType<PathAccessException>(PathDecision.Refuse(PathFault.LinkRefused, "x").ToException());
        Assert.IsType<FileNotFoundException>(PathDecision.Refuse(PathFault.NotFound, "x").ToException());
    }

    /// <summary>
    ///     Validates that a mount crossing is an access refusal (not an input fault) whose message names the mount and
    ///     whose hint tells the caller to add the mounted folder as a root.
    /// </summary>
    [Fact]
    public void PathErrors_MountCrossing_AccessExceptionWithHint()
    {
        // Act
        var decision = PathDecision.Refuse(PathFault.MountCrossing, "bind/secret.txt");
        var ex = decision.ToException();

        // Assert
        var access = Assert.IsType<PathAccessException>(ex);
        Assert.Equal(PathFault.MountCrossing, access.Fault);
        Assert.Equal("bind/secret.txt", access.Input);
        Assert.Equal("add the mounted folder to the allowed roots", access.Hint);
        Assert.Equal(
            "Path 'bind/secret.txt' is on another mounted file system than the folder that contains it; add the mounted folder to the allowed roots.",
            decision.Message);
        Assert.False(PathMessages.IsInputFault(PathFault.MountCrossing));
    }

    /// <summary>
    ///     Validates that a folder that is not empty is an access refusal (not an input fault) whose message names the
    ///     folder and whose hint tells the caller to delete its entries first or to delete the tree.
    /// </summary>
    [Fact]
    public void PathErrors_NotEmpty_AccessExceptionWithHint()
    {
        // Act
        var decision = PathDecision.Refuse(PathFault.NotEmpty, "out/logs");
        var ex = decision.ToException();

        // Assert
        var access = Assert.IsType<PathAccessException>(ex);
        Assert.Equal(PathFault.NotEmpty, access.Fault);
        Assert.Equal(27, (int)PathFault.NotEmpty);
        Assert.Equal("out/logs", access.Input);
        Assert.Equal("delete its entries first or use DeleteTree", access.Hint);
        Assert.Equal(
            "Path 'out/logs' is a folder that is not empty; delete its entries first or use DeleteTree.",
            decision.Message);
        Assert.Equal(decision.Message, access.Message);
        Assert.False(PathMessages.IsInputFault(PathFault.NotEmpty));
    }

    /// <summary>
    ///     Validates that the message of every fault is one line that quotes the input and ends with a period.
    /// </summary>
    [Fact]
    public void PathErrors_Message_EveryFault_OneLineQuotedWithPeriod()
    {
        // Act / Assert: every catalog entry follows the template
        Assert.Multiple(Enum.GetValues<PathFault>().Select(fault => (Action)(() =>
        {
            var message = new PathException(fault, "in/put").Message;
            Assert.Contains("'in/put'", message, StringComparison.Ordinal);
            Assert.DoesNotContain('\n', message);
            Assert.EndsWith(".", message, StringComparison.Ordinal);
        })).ToArray());
    }

    /// <summary>
    ///     Validates that control characters in the input cannot break the message across lines.
    /// </summary>
    [Fact]
    public void PathErrors_Message_ControlCharacters_Replaced()
    {
        // Act: build a message for an input with a newline
        var message = new PathException(PathFault.InvalidName, "a\nb").Message;

        // Assert: the newline is replaced
        Assert.DoesNotContain('\n', message);
        Assert.Contains("'a?b'", message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates the documented example message for a drive-relative path.
    /// </summary>
    [Fact]
    public void PathErrors_Message_DriveRelative_WhatWhyFix()
    {
        // Act / Assert: what, why, and one fix
        Assert.Equal(
            "Path 'C:docs' is drive-relative; write 'C:/docs' or a relative path.",
            new PathException(PathFault.DriveRelative, "C:docs").Message);
    }

    /// <summary>
    ///     Validates that the decision of an exception has the same fault, input, message, and hint.
    /// </summary>
    [Fact]
    public void PathErrors_ToDecision_MatchesException()
    {
        // Arrange: an exception and the decision built for the same fault and input
        var ex = new PathAccessException(PathFault.HardLinkRefused, "a.txt");
        var refused = PathDecision.Refuse(PathFault.HardLinkRefused, "a.txt");

        // Act
        var decision = ex.ToDecision();

        // Assert: both are refused with identical text
        Assert.False(decision.IsAllowed);
        Assert.Equal(refused, decision);
        Assert.Equal(ex.Message, decision.Message);
    }

    /// <summary>
    ///     Validates that an allowed decision has no fault, message, or hint.
    /// </summary>
    [Fact]
    public void PathErrors_Allow_HasNoFault()
    {
        // Act
        var decision = PathDecision.Allow("a.txt");

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(PathFault.None, decision.Fault);
        Assert.Empty(decision.Message);
        Assert.Null(decision.Hint);
        Assert.False(decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that the reduced marker is set only on an allowed decision, stays set once set, and never marks a
    ///     refusal.
    /// </summary>
    [Fact]
    public void PathErrors_WithReducedGuarantees_MarksOnlyAllowedDecisions()
    {
        // Arrange
        var allowed = PathDecision.Allow("a.txt");
        var refused = PathDecision.Refuse(PathFault.NetworkRefused, "a.txt");

        // Act
        var marked = allowed.WithReducedGuarantees(true);
        var kept = marked.WithReducedGuarantees(false);
        var unmarked = allowed.WithReducedGuarantees(false);
        var refusal = refused.WithReducedGuarantees(true);

        // Assert
        Assert.True(marked.IsAllowed);
        Assert.True(marked.ReducedGuarantees);
        Assert.True(kept.ReducedGuarantees);
        Assert.False(unmarked.ReducedGuarantees);
        Assert.False(refusal.ReducedGuarantees);
        Assert.Equal(refused, refusal);
    }

    /// <summary>
    ///     Validates that the refusal of an unreported reduced operation is an unmarked NetworkRefused access refusal whose
    ///     fix names the Try form.
    /// </summary>
    [Fact]
    public void PathErrors_RefuseUnreported_NetworkRefusedNamingTryForm()
    {
        // Act
        var decision = PathDecision.RefuseUnreported("mnt/f.txt");
        var error = decision.ToException();

        // Assert
        Assert.False(decision.IsAllowed);
        Assert.False(decision.ReducedGuarantees);
        Assert.Equal(PathFault.NetworkRefused, decision.Fault);
        Assert.Contains("Try form", decision.Hint, StringComparison.Ordinal);
        Assert.Contains("'mnt/f.txt'", decision.Message, StringComparison.Ordinal);
        var access = Assert.IsType<PathAccessException>(error);
        Assert.Equal(decision.Message, access.Message);
    }

    /// <summary>
    ///     Validates that the faults added for the resolver have their own one-line message and fix, and map to the
    ///     exception type of their kind: a remote reference is an input fault, a limit is an access refusal, and a hidden
    ///     entry is a missing file.
    /// </summary>
    [Fact]
    public void PathErrors_ResolverFaults_MessageFixAndExceptionType()
    {
        // Arrange
        var remote = PathDecision.Refuse(PathFault.RemoteRefused, "https://x/y");
        var large = PathDecision.Refuse(PathFault.TooLarge, "a.bin", "the resource is 10 bytes and the limit is 5");
        var many = PathDecision.Refuse(PathFault.TooMany, "b.bin");
        var hidden = PathDecision.Refuse(PathFault.Hidden, "c.bin");

        // Act / Assert
        Assert.Equal("Path 'https://x/y' is a remote reference that is never fetched; download the file and reference it by a relative path.", remote.Message);
        Assert.IsType<PathException>(remote.ToException());
        Assert.Equal("Path 'a.bin' is larger than the size limit; the resource is 10 bytes and the limit is 5.", large.Message);
        Assert.IsType<PathAccessException>(large.ToException());
        Assert.Equal("Path 'b.bin' is beyond the limit on the number of distinct resources.", many.Message);
        Assert.IsType<PathAccessException>(many.ToException());
        Assert.Equal("Path 'c.bin' was removed by an overlay layer.", hidden.Message);
        Assert.IsType<FileNotFoundException>(hidden.ToException());
    }
}
