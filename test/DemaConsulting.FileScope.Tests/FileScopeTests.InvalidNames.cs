namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of names and patterns that have no Unicode normalization form (an unpaired surrogate or U+FFFE, issue
///     44): a pattern with one is a documented InvalidPattern, matching never selects a name with one and never throws,
///     a listing returns every entry including such a name, and a written path whose final name is not valid text on
///     Linux and macOS is refused with InvalidName before any change. Through the public API only. The listing tests
///     inject the name through the primitives seam so they run everywhere.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>The invalid names the tests use: a lone high surrogate, a lone low surrogate, and U+FFFE.</summary>
    public static readonly TheoryData<string> InvalidNames = ["a\uD800b", "a\uDC00b", "a\uFFFEb"];

    /// <summary>The names that are not valid text on Linux and macOS (an unpaired surrogate cannot be encoded as UTF-8).</summary>
    public static readonly TheoryData<string> UnpairedSurrogateNames = ["a\uD800b", "a\uDC00b"];

    /// <summary>
    ///     Validates that a pattern with an invalid code point is refused with the documented InvalidPattern fault by every
    ///     entry point that parses one: GlobPattern.Parse and a pattern list used for a glob. None leaks an
    ///     ArgumentException.
    /// </summary>
    /// <param name="name">A name with an invalid code point, used as a pattern.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void FileScope_InvalidCodePointPattern_EveryEntryPoint_InvalidPattern(string name)
    {
        // Arrange
        using var tree = SampleTree();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var parse = Assert.Throws<PathException>(() => GlobPattern.Parse("docs/" + name));
        var glob = Assert.Throws<PathException>(() => scope.Glob(PatternList.Of("**/*", "!" + name)));

        // Assert
        Assert.All([parse, glob], error => Assert.Equal(PathFault.InvalidPattern, error.Fault));
        Assert.Contains("invalid Unicode code point", parse.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates the behavior of plain matching: a name with an invalid code point matches no pattern, never throws,
    ///     and is not selected by a glob walk, which reports no diagnostic for it, while the other names are.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void FileScope_PlainMatching_InvalidCodePointInName_MatchesNothingNeverThrows(string name)
    {
        // Arrange: the listing of docs holds one more entry, with the invalid name, that no file system could hold
        using var tree = SampleTree();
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
    ///     Validates that a listing returns every entry of a folder, including one whose name has no normalized form (here
    ///     injected into the listing, so it runs on every platform), in every link mode, while a glob over the same folder
    ///     matches nothing for that entry and reports no diagnostic.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void FileScope_List_InvalidCodePointInEntryName_ListedWhileGlobMatchesNothing(string name)
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = SampleTree();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                MapEntries = AddingName(name),
            };
            using var scope = tree.OpenScope(mode, primitives);
            var label = mode.ToString();

            // Act
            var listing = scope.List("docs");
            var glob = scope.Glob(PatternList.Of("**/*"));

            // Assert
            var names = listing.Select(entry => entry.Name).ToList();
            var paths = glob.Matches.Select(match => match.RelativePath).ToList();
            Assert.Contains(name, names);
            Assert.Equal(["public.md", "secrets"], names.Where(entry => entry != name).Order(StringComparer.Ordinal));
            Assert.Contains("docs/public.md", paths);
            Assert.DoesNotContain(paths, path => path.Contains(name, StringComparison.Ordinal));
            Assert.Empty(glob.Diagnostics);
            Assert.True(File.Exists(tree.R("docs/public.md")), label);
        }
    }

    /// <summary>
    ///     Validates that a written path whose final name is not valid text on Linux and macOS (an unpaired surrogate) is
    ///     refused with InvalidName for every operation that decides a final name before any change (the name never
    ///     reaches the file system), in every link mode, and that the same operations on an ordinary new name work.
    ///     Skipped on Windows, where NTFS can store such a name and the name satisfies the native name contract.
    /// </summary>
    /// <param name="name">A name with an unpaired surrogate.</param>
    [Theory]
    [MemberData(nameof(UnpairedSurrogateNames))]
    public void FileScope_InvalidCodePointInFinalName_RefusedWithInvalidNameBeforeAnyChange(string name)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "NTFS can store an unpaired surrogate in a name, so the name is legal there");

        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = SampleTree();
            using var scope = tree.OpenScope(mode);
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
                Assert.Equal(PathFault.InvalidName, decision.Fault);
            }

            Assert.True(ordinary, ordinaryDecision.Message);
            Assert.Equal("FRESH", File.ReadAllText(tree.R("docs/fresh.txt")));
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("docs/public.md")));
            Assert.Equal(["fresh.txt", "public.md", "secrets"], Directory.GetFileSystemEntries(tree.R("docs")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///     Creates the tree the tests of this file share: a public file, a secrets folder with nested content and an empty
    ///     folder, a source folder with a .git folder, and another folder.
    /// </summary>
    /// <returns>The tree; dispose it after the scopes opened on it.</returns>
    private static TestTree SampleTree()
    {
        var tree = new TestTree();
        tree.Write("docs/public.md", "PUBLIC");
        tree.Write("docs/secrets/key.txt", "KEY");
        tree.Write("docs/secrets/nested/deep.txt", "DEEP");
        tree.Folder("docs/secrets/empty");
        tree.Write("src/app.cs", "APP");
        tree.Write("src/.git/config", "GIT");
        tree.Write("other/o.txt", "O");
        return tree;
    }

    /// <summary>
    ///     Makes a listing function that adds one entry, named as given, to the listing of the docs folder of the sample
    ///     tree (the listing that holds public.md) and leaves every other listing as it is.
    /// </summary>
    /// <param name="name">The name of the entry to add.</param>
    /// <returns>The function for <see cref="FaultInjectingPrimitives.MapEntries"/>.</returns>
    private static Func<IReadOnlyList<DirectoryEntry>, IReadOnlyList<DirectoryEntry>> AddingName(string name) =>
        entries => entries.Any(entry => entry.Name == "public.md") ? [.. entries, new DirectoryEntry(name, EntryKind.File)] : entries;
}
