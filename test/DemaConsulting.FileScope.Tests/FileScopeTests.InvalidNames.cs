namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of names and patterns that have no Unicode normalization form (an unpaired surrogate or U+FFFE, issue
///     44): a pattern with one is a documented InvalidPattern, plain matching never matches a name with one, and a scope
///     with deny patterns refuses such a name instead of matching it (fail closed): a listed or scanned name, a real name
///     on disk, and a final name. Through the public API only. NTFS can store an unpaired surrogate in a name; other file
///     systems cannot, so the on-disk test is skipped there, and the listing and scan tests inject the name through the
///     primitives seam so they run everywhere.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>The invalid names the tests use: a lone high surrogate, a lone low surrogate, and U+FFFE.</summary>
    public static readonly TheoryData<string> InvalidNames = ["a\uD800b", "a\uDC00b", "a\uFFFEb"];

    /// <summary>
    ///     Validates that a pattern with an invalid code point is refused with the documented InvalidPattern fault by every
    ///     entry point that parses one: GlobPattern.Parse, a pattern list used for a glob, and the deny patterns of a
    ///     scope. None leaks an ArgumentException.
    /// </summary>
    /// <param name="name">A name with an invalid code point, used as a pattern.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void FileScope_InvalidCodePointPattern_EveryEntryPoint_InvalidPattern(string name)
    {
        // Arrange
        using var tree = DenyTree();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var parse = Assert.Throws<PathException>(() => GlobPattern.Parse("docs/" + name));
        var glob = Assert.Throws<PathException>(() => scope.Glob(PatternList.Of("**/*", "!" + name)));
        var deny = Assert.Throws<PathException>(
            () => tree.OpenScope(LinkMode.Within, denyPatterns: [name]));

        // Assert
        Assert.All([parse, glob, deny], error => Assert.Equal(PathFault.InvalidPattern, error.Fault));
        Assert.Contains("invalid Unicode code point", parse.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates the behavior of plain matching, without deny patterns: a name with an invalid code point matches no
    ///     pattern, never throws, and is not selected by a glob walk, while the other names are.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void FileScope_PlainMatching_InvalidCodePointInName_MatchesNothingNeverThrows(string name)
    {
        // Arrange: the listing of docs holds one more entry, with the invalid name, that no file system could hold
        using var tree = DenyTree();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapEntries = AddingName(name),
        };
        using var scope = tree.OpenScope(LinkMode.Within, primitives);

        // Act
        var matches = GlobPattern.Parse("**").IsMatch("docs/" + name);
        var glob = scope.Glob(PatternList.Of("**/*"));

        // Assert
        var paths = glob.Matches.Select(match => match.RelativePath).ToList();
        Assert.False(matches);
        Assert.Contains("docs/public.md", paths);
        Assert.Contains("src/app.cs", paths);
        Assert.DoesNotContain(paths, path => path.Contains(name, StringComparison.Ordinal));
        Assert.Empty(glob.Diagnostics);
    }

    /// <summary>
    ///     Validates that a scope with deny patterns fails closed on an entry whose name has no normalized form (here
    ///     injected into a listing, so it runs on every platform): a listing leaves it out and reports it as Denied, a glob
    ///     reports it as refused and never matches it, and a tree deletion or a folder move of a folder that holds it is
    ///     refused with the unnormalizable hint and changes nothing, so no pattern can be avoided by such a name.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void FileScope_DenyPatterns_InvalidCodePointInEntryName_FailsClosedInListGlobScanAndMove(string name)
    {
        foreach (var mode in DenyModes)
        {
            // Arrange: docs lists one more entry, which no pattern can be proved not to match
            using var tree = DenyTree();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                MapEntries = AddingName(name),
            };
            using var scope = tree.OpenScope(mode, primitives, denyPatterns: ["**/.git"]);
            var label = mode.ToString();

            // Act
            var listing = scope.List("docs");
            var glob = scope.Glob(PatternList.Of("**/*"));
            var deleted = scope.TryDeleteTree("docs", out var deleteDecision);
            var moved = scope.TryMove("docs", "moved", overwrite: false, out var moveDecision);

            // Assert
            var paths = glob.Matches.Select(match => match.RelativePath).ToList();
            Assert.Equal(["public.md", "secrets"], listing.Select(entry => entry.Name));
            Assert.Equal(["docs/" + name], listing.Diagnostics.Select(d => d.Path));
            Assert.All(listing.Diagnostics, d => Assert.Equal((PathDiagnosticKind.Refused, PathFault.Denied), (d.Kind, d.Fault)));
            Assert.All(listing.Diagnostics, d => Assert.Contains(DenyRules.UnnormalizableHint, d.Message, StringComparison.Ordinal));
            Assert.Contains("docs/public.md", paths);
            Assert.DoesNotContain(paths, path => path.Contains(name, StringComparison.Ordinal));
            Assert.Contains(
                glob.Diagnostics,
                d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied && d.Path == "docs/" + name &&
                     d.Message.Contains(DenyRules.UnnormalizableHint, StringComparison.Ordinal));
            Assert.False(deleted || moved, label);
            Assert.Equal(PathFault.Denied, deleteDecision.Fault);
            Assert.Equal(PathFault.Denied, moveDecision.Fault);
            Assert.Equal(DenyRules.UnnormalizableHint, deleteDecision.Hint);
            Assert.Equal(DenyRules.UnnormalizableHint, moveDecision.Hint);
            Assert.True(File.Exists(tree.R("docs/public.md")), label);
            Assert.True(File.Exists(tree.R("docs/secrets/key.txt")), label);
            Assert.False(Directory.Exists(tree.R("moved")), label);
        }
    }

    /// <summary>
    ///     Validates that a final name with an invalid code point is refused with Denied where deny patterns are set, for
    ///     every operation that decides a final name before any change (the name never reaches the file system), and that
    ///     the same operations on an ordinary new name work: a write, an exclusive creation, a folder creation, a
    ///     deletion, and both ends of a move.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void FileScope_DenyPatterns_InvalidCodePointInFinalName_DeniedBeforeAnyChange(string name)
    {
        foreach (var mode in DenyModes)
        {
            // Arrange
            using var tree = DenyTree();
            using var scope = tree.OpenScope(mode, denyPatterns: ["**/.git"]);
            var label = mode.ToString();

            // Act
            var write = scope.TryWriteAllText("docs/" + name, "X", out var writeDecision);
            var createNew = scope.TryCreateNew("docs/" + name, out var stream, out var createDecision);
            stream?.Dispose();
            var folder = scope.TryCreateFolder("docs/" + name, out _, out var folderDecision);
            var chain = scope.TryWriteAllText("docs/" + name + "/f.txt", "X", out var chainDecision);
            var delete = scope.TryDelete("docs/" + name, out var deleteDecision);
            var moveTo = scope.TryMove("docs/public.md", "docs/" + name, overwrite: false, out var moveToDecision);
            var ordinary = scope.TryWriteAllText("docs/fresh.txt", "FRESH", out var ordinaryDecision);

            // Assert
            Assert.False(write || createNew || folder || chain || delete || moveTo, label);
            foreach (var decision in new[] { writeDecision, createDecision, folderDecision, chainDecision, deleteDecision, moveToDecision })
            {
                Assert.Equal(PathFault.Denied, decision.Fault);
                Assert.Equal(DenyRules.UnnormalizableHint, decision.Hint);
            }

            Assert.True(ordinary, ordinaryDecision.Message);
            Assert.Equal("FRESH", File.ReadAllText(tree.R("docs/fresh.txt")));
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("docs/public.md")));
            Assert.Equal(["fresh.txt", "public.md", "secrets"], Directory.GetFileSystemEntries(tree.R("docs")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///     Validates the real thing on NTFS, which can store an unpaired surrogate in a name: the real entry is refused with
    ///     Denied and the unnormalizable hint wherever a deny scope meets it (a read by its final name, a read and a listing
    ///     through a folder whose real path has it, a listing, a glob, a tree deletion), the other entries work, and a
    ///     scope without deny patterns reads and globs without an exception. Skipped where the file system cannot hold such
    ///     a name (Linux and macOS encode names as UTF-8, which cannot spell it).
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_InvalidCodePointNameOnDisk_DeniedFailClosed()
    {
        // Arrange: create the entries on disk, or skip where the file system cannot hold them
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only NTFS can store an unpaired surrogate in a name");
        using var tree = DenyTree();
        var lone = "lone\uD800.txt";
        var folderName = "dir\uDC00";
        try
        {
            tree.Write("docs/" + lone, "LONE");
            tree.Write("docs/" + folderName + "/inner.txt", "INNER");
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Assert.Skip("this volume cannot hold a name with an unpaired surrogate: " + ex.Message);
        }

        Assert.SkipUnless(
            Directory.GetFileSystemEntries(tree.R("docs")).Any(path => Path.GetFileName(path) == lone),
            "the volume did not keep the unpaired surrogate in the name");
        using var denying = tree.OpenScope(LinkMode.Within, denyPatterns: ["**/.git"]);
        using var plain = tree.OpenScope(LinkMode.Within);

        // Act
        var read = denying.TryReadAllText("docs/" + lone, out var text, out var readDecision);
        var inner = denying.TryReadAllText("docs/" + folderName + "/inner.txt", out var innerText, out var innerDecision);
        var inside = denying.TryList("docs/" + folderName, out var insideListing, out var insideDecision);
        var ordinary = denying.TryReadAllText("other/o.txt", out var ordinaryText, out _);
        var listing = denying.List("docs");
        var glob = denying.Glob(PatternList.Of("**/*"));
        var deleted = denying.TryDeleteTree("docs", out var deleteDecision);
        var plainGlob = plain.Glob(PatternList.Of("**/*"));
        var plainMatch = GlobPattern.Parse("docs/*").IsMatch("docs/" + lone);

        // Assert: the deny scope refuses the real names and reports them, and nothing was deleted
        Assert.False(read);
        Assert.Null(text);
        Assert.Equal(PathFault.Denied, readDecision.Fault);
        Assert.Equal(DenyRules.UnnormalizableHint, readDecision.Hint);

        // Assert: an entry and a listing whose real path has the name are refused with the same hint (not the unprovable one)
        Assert.False(inner || inside);
        Assert.Null(innerText);
        Assert.Null(insideListing);
        Assert.Equal((PathFault.Denied, DenyRules.UnnormalizableHint), (innerDecision.Fault, innerDecision.Hint));
        Assert.Equal((PathFault.Denied, DenyRules.UnnormalizableHint), (insideDecision.Fault, insideDecision.Hint));
        Assert.True(ordinary);
        Assert.Equal("O", ordinaryText);
        Assert.Equal(["public.md", "secrets"], listing.Select(entry => entry.Name));
        Assert.Equal(["docs/" + folderName, "docs/" + lone], listing.Diagnostics.Select(d => d.Path).Order(StringComparer.Ordinal));
        Assert.All(listing.Diagnostics, d => Assert.Contains(DenyRules.UnnormalizableHint, d.Message, StringComparison.Ordinal));
        Assert.Contains("docs/public.md", glob.Matches.Select(match => match.RelativePath));
        Assert.DoesNotContain(glob.Matches, match => match.RelativePath.Contains("lone", StringComparison.Ordinal) || match.RelativePath.Contains("inner", StringComparison.Ordinal));
        Assert.Contains(
            glob.Diagnostics,
            d => d.Fault == PathFault.Denied && d.Path == "docs/" + lone &&
                 d.Message.Contains(DenyRules.UnnormalizableHint, StringComparison.Ordinal));
        Assert.False(deleted);
        Assert.Equal(PathFault.Denied, deleteDecision.Fault);
        Assert.Equal(DenyRules.UnnormalizableHint, deleteDecision.Hint);
        Assert.True(File.Exists(tree.R("docs/" + lone)));

        // Assert: without deny patterns the names match nothing, and nothing throws
        Assert.False(plainMatch);
        Assert.Contains("docs/public.md", plainGlob.Matches.Select(match => match.RelativePath));
        Assert.DoesNotContain(plainGlob.Matches, match => match.RelativePath.Contains("lone", StringComparison.Ordinal));
        Assert.Empty(plainGlob.Diagnostics);
    }

    /// <summary>
    ///     Makes a listing function that adds one entry, named as given, to the listing of the docs folder of the deny tree
    ///     (the listing that holds public.md) and leaves every other listing as it is.
    /// </summary>
    /// <param name="name">The name of the entry to add.</param>
    /// <returns>The function for <see cref="FaultInjectingPrimitives.MapEntries"/>.</returns>
    private static Func<IReadOnlyList<DirectoryEntry>, IReadOnlyList<DirectoryEntry>> AddingName(string name) =>
        entries => entries.Any(entry => entry.Name == "public.md") ? [.. entries, new DirectoryEntry(name, EntryKind.File)] : entries;
}
