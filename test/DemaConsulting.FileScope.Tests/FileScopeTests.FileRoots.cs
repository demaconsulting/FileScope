namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of FileScope's file roots: a contained scope whose root is one existing regular file, through the
///     public API only, as the user guide shows it.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates that a contained scope over one file root reads exactly that file, in the within and block modes, and
    ///     lists the file's real path as its root.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_ReadsOnlyThatFile()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.Write("other.txt", "CANARY");
            using var scope = Scope.Contained(tree.Root, [tree.R("README.md")], mode);

            // Act
            var text = scope.ReadAllText("README.md");
            using var file = scope.OpenRead("README.md");
            var info = scope.GetInfo("README.md");

            // Assert
            Assert.Equal("ROOT-FILE", text);
            Assert.Equal(9, file.Length);
            Assert.Equal(EntryKind.File, info.Kind);
            Assert.Equal([tree.R("README.md")], scope.Roots);
            Assert.True(scope.FileExists("README.md"));
        }
    }

    /// <summary>
    ///     Validates that a contained scope over one file root refuses a sibling, a name that starts with the file's name,
    ///     the folder that holds the file, the folder above it, and traversal out of it, without reading anything, and that
    ///     the folder cannot be listed or globbed through the file.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_SiblingsParentAndPrefixRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Write("README.md.bak", "CANARY");
        tree.Write("README.mdx", "CANARY");
        tree.Write("other.txt", "CANARY");
        using var scope = Scope.Contained(tree.Root, ["README.md"]);

        // Act
        var refused = new[] { "other.txt", "README.md.bak", "README.mdx", ".", "..", "README.md/..", "../outside/f.txt", "README.md/child" }
            .Select(path => (Path: path, Read: scope.TryReadAllText(path, out _, out var decision), decision.Fault))
            .ToList();
        var listed = scope.TryList(".", out _, out var listDecision);
        var glob = scope.Glob(PatternList.Of("*.md"));

        // Assert
        Assert.All(refused, r => Assert.True(!r.Read && r.Fault == PathFault.OutsideRoots, $"'{r.Path}': {r.Fault}"));
        Assert.False(listed);
        Assert.Equal(PathFault.OutsideRoots, listDecision.Fault);
        Assert.Empty(glob.Matches);
        Assert.Equal(tree.R("README.md"), Assert.Single(scope.Glob(PatternList.Of("README.md")).Matches).FullPath);
    }

    /// <summary>
    ///     Validates that a file root is read-only: every write, creation, and deletion of the file is refused with Denied,
    ///     the no-I/O check agrees, and nothing in the file's folder changes.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_WritesDenied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        using var scope = Scope.Contained(tree.Root, ["README.md"]);
        var before = Directory.GetFileSystemEntries(tree.Root).Order().ToList();

        // Act
        var write = scope.TryWriteAllText("README.md", "X", out var writeDecision);
        var create = scope.TryCreateNew("README.md", out var stream, out var createDecision);
        stream?.Dispose();
        var delete = scope.TryDelete("README.md", out var deleteDecision);
        var sibling = scope.TryWriteAllText("new.txt", "X", out var siblingDecision);

        // Assert
        Assert.False(write || create || delete || sibling);
        Assert.Equal(PathFault.Denied, writeDecision.Fault);
        Assert.Equal(PathFault.Denied, createDecision.Fault);
        Assert.Equal(PathFault.Denied, deleteDecision.Fault);
        Assert.Equal(PathFault.OutsideRoots, siblingDecision.Fault);
        Assert.Equal(PathFault.Denied, scope.Check("README.md", ScopeAccess.Write).Fault);
        Assert.Equal("ROOT-FILE", File.ReadAllText(tree.R("README.md")));
        Assert.Equal(before, Directory.GetFileSystemEntries(tree.Root).Order().ToList());
    }

    /// <summary>
    ///     Validates that a file root whose name is given to another regular file after the scope was created refuses
    ///     what now has the name in both contained modes: the root grants the file it was created with (by identity),
    ///     never whatever has its name, while a folder root that holds the name reads the new file.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_ReplacedAfterCreation_RefusedByIdentity()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.Write("other.txt", "OTHER");
            using var scope = Scope.Contained(tree.Root, ["README.md"], mode);
            using var folder = Scope.Contained(tree.Root, [tree.Root], mode);
            File.Delete(tree.R("README.md"));
            File.WriteAllText(tree.R("README.md"), "NEW-FILE");

            // Act
            var replaced = Outcome(scope, "README.md");
            var info = scope.TryGetInfo("README.md", out _, out var infoDecision);

            // Assert
            Assert.Equal("refused:OutsideRoots", replaced);
            Assert.False(info);
            Assert.Equal(PathFault.OutsideRoots, infoDecision.Fault);
            Assert.Equal("read:NEW-FILE", Outcome(folder, "README.md"));
            Assert.Equal("refused:OutsideRoots", Outcome(scope, "other.txt"));
        }
    }

    /// <summary>
    ///     Validates that a file root refuses, by direct access, a different file whose name differs from the file's only
    ///     by case wherever the file system tells them apart (Linux, a case-sensitive Windows folder), in both contained
    ///     modes, for a read and for the facts; the file itself is still read. Skipped where no folder that tells case
    ///     apart can be made (the default on Windows and macOS when the case-sensitive attribute cannot be set).
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_DistinctFileDifferingByCase_RefusedByDirectAccess()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: holder/secret is the root, holder/SECRET is another file
            using var tree = new TestTree();
            Assert.SkipUnless(tree.MakeCaseSensitive("holder"), "no folder that tells names apart by case can be made here");
            tree.Write("holder/secret", "ROOT-FILE");
            tree.Write("holder/SECRET", "OTHER-FILE");
            using var scope = tree.OpenScopeRoots(mode, ["holder/secret"]);

            // Act
            var file = Outcome(scope, "holder/secret");
            var other = Outcome(scope, "holder/SECRET");
            var info = scope.TryGetInfo("holder/SECRET", out _, out var infoDecision);

            // Assert
            Assert.Equal("read:ROOT-FILE", file);
            Assert.Equal("refused:OutsideRoots", other);
            Assert.False(info);
            Assert.Equal(PathFault.OutsideRoots, infoDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that an absolute link target that lands on a different file whose name differs from a file root's
    ///     only by case, through the root, is refused wherever the file system tells them apart: Within lands on the root
    ///     by the identity of its folder and then refuses the entry because it is not the root's file, and Block refuses
    ///     the link. Skipped where no folder that tells case apart can be made.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_DistinctFileDifferingByCase_AbsoluteTargetRefused()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: holder/secret is the root, holder/SECRET another file; links/l is reported as a link to it
            using var tree = new TestTree();
            Assert.SkipUnless(tree.MakeCaseSensitive("holder"), "no folder that tells names apart by case can be made here");
            tree.Write("holder/secret", "ROOT-FILE");
            tree.Write("holder/SECRET", "OTHER-FILE");
            tree.Folder("links");
            var primitives = ScriptedLink(tree.R("holder/SECRET"));
            using var scope = tree.OpenScopeRoots(mode, ["holder/secret", "links"], primitives, useKernelFastPath: false);
            using var toFile = tree.OpenScopeRoots(
                mode, ["holder/secret", "links"], ScriptedLink(tree.R("holder/secret")), useKernelFastPath: false);

            // Act
            var viaLink = Outcome(scope, "links/l");
            var viaLinkToFile = Outcome(toFile, "links/l");

            // Assert
            Assert.Equal(mode == LinkMode.Block ? "refused:LinkRefused" : "refused:OutsideRoots", viaLink);
            Assert.Equal(mode == LinkMode.Block ? "refused:LinkRefused" : "read:ROOT-FILE", viaLinkToFile);
        }
    }

    /// <summary>
    ///     Validates that the file a file root was created with is still admitted under every spelling a file system
    ///     gives it: a case variant where the folder ignores case, and, for an absolute link target that lands on it
    ///     through the root, the folder spelled through a link to it (an alias) or by its short (8.3) name where that is
    ///     enabled; the target's file is read at Within and the link refused at Block. Each spelling that does not exist
    ///     on the machine is skipped, but at least the alias runs.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_SameFileUnderAnotherSpelling_StillAdmitted()
    {
        // Arrange: long-holder/README.md is the root; an alias of long-holder and its other spellings
        using var tree = new TestTree();
        tree.Write("long-holder/README.md", "ROOT-FILE");
        tree.Folder("links");
        var alias = Path.Join(tree.Base, "alias-of-holder");
        TestTree.CreateFolderLinkToLink(alias, tree.R("long-holder"));
        var spellings = new List<string> { Path.Join(alias, "README.md") };
        if (tree.IgnoresCase())
        {
            spellings.Add(Path.Join(tree.R("long-holder"), "readme.md"));
            spellings.Add(Path.Join(alias, "README.MD"));
        }

        var shortFolder = Path.Join(tree.Root, "LONG-H~1");
        if (OperatingSystem.IsWindows() && Directory.Exists(shortFolder))
        {
            spellings.Add(Path.Join(shortFolder, "README.md"));
        }

        foreach (var spelling in spellings)
        {
            var primitives = ScriptedLink(spelling);
            using var within = tree.OpenScopeRoots(LinkMode.Within, ["long-holder/README.md", "links"], primitives, useKernelFastPath: false);
            using var block = tree.OpenScopeRoots(LinkMode.Block, ["long-holder/README.md", "links"], primitives, useKernelFastPath: false);

            // Act
            var direct = Outcome(within, "long-holder/README.md");
            var viaLink = Outcome(within, "links/l");
            var blocked = Outcome(block, "links/l");

            // Assert
            Assert.Equal("read:ROOT-FILE", direct);
            Assert.True(viaLink == "read:ROOT-FILE", $"'{spelling}': {viaLink}");
            Assert.Equal("refused:LinkRefused", blocked);
        }
    }

    /// <summary>
    ///     Validates that a file root with several hard links is refused with HardLinkRefused unless hard links are
    ///     allowed, in both contained modes, exactly as a file in a folder root, and that another name of the same file
    ///     is outside the roots.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_HardLinkedRoot_RefusedUnlessAllowed()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.HardLink("copy.md", tree.R("README.md"));
            using var refusing = tree.OpenScopeRoots(mode, ["README.md"]);
            using var allowing = tree.OpenScopeRoots(mode, ["README.md"], allowHardLinks: true);

            // Act
            var refused = refusing.TryReadAllText("README.md", out _, out var refusedDecision);
            var info = refusing.TryGetInfo("README.md", out _, out var infoDecision);
            var text = allowing.ReadAllText("README.md");
            var other = allowing.TryReadAllText("copy.md", out _, out var otherDecision);

            // Assert
            Assert.False(refused);
            Assert.Equal(PathFault.HardLinkRefused, refusedDecision.Fault);
            Assert.False(info);
            Assert.Equal(PathFault.HardLinkRefused, infoDecision.Fault);
            Assert.Equal("ROOT-FILE", text);
            Assert.False(other);
            Assert.Equal(PathFault.OutsideRoots, otherDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a file root written as a symbolic link follows the link mode like a link inside a folder root: the
    ///     block mode refuses it, and the within mode reads it only when it resolves to a file inside an allowed root.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_LinkedRoot_FollowsLinkMode()
    {
        // Arrange: alias.txt -> sub/real.txt (inside the folder root 'sub'), outside.txt -> an outside file
        using var tree = new TestTree();
        tree.Write("sub/real.txt", "REAL");
        tree.SymbolicLink("alias.txt", tree.R("sub/real.txt"));
        tree.SymbolicLink("outside.txt", tree.O("secret.txt"));
        using var block = Scope.Contained(tree.Root, ["alias.txt", "sub"], LinkMode.Block);
        using var within = Scope.Contained(tree.Root, ["alias.txt", "outside.txt", "sub"], LinkMode.Within);

        // Act
        var blocked = block.TryReadAllText("alias.txt", out _, out var blockedDecision);
        var inside = within.ReadAllText("alias.txt");
        var outside = within.TryReadAllText("outside.txt", out var outsideText, out var outsideDecision);

        // Assert
        Assert.False(blocked);
        Assert.Equal(PathFault.LinkRefused, blockedDecision.Fault);
        Assert.Equal("REAL", inside);
        Assert.False(outside);
        Assert.Null(outsideText);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
    }

    /// <summary>
    ///     Validates the invariant that a file root behaves exactly like a folder root that contains only that file (as it
    ///     was when the scope was created): for every link mode, with and without hard links allowed, and for every way the
    ///     file can be named or changed (the file, a case variant, a path with a '..' segment, a trailing separator,
    ///     removed, hard-linked, and where links can be created, replaced by a link to an allowed root or to the outside),
    ///     reading it through a file root gives the same outcome as reading it through the folder that holds it. A file
    ///     replaced by another regular file is the one difference: a folder root reads what has the name, a file root
    ///     grants the file itself (see <c>FileScope_Contained_FileRoot_ReplacedAfterCreation_RefusedByIdentity</c>).
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_BehavesLikeFolderRootWithOnlyThatFile()
    {
        var links = Capability.CanCreateLink(LinkKind.SymbolicLinkFile) ||
                    Environment.GetEnvironmentVariable("FILESCOPE_REQUIRE_LINKS") == "1";
        var scenarios = new List<(string Name, Action<TestTree> Change)>
        {
            ("intact", _ => { }),
            ("removed", tree => File.Delete(tree.R("holder/README.md"))),
            ("hard-linked", tree => tree.HardLink("holder/copy.md", tree.R("holder/README.md"))),
        };
        if (links)
        {
            scenarios.Add(("link-to-allowed-root", tree =>
            {
                File.Delete(tree.R("holder/README.md"));
                tree.SymbolicLink("holder/README.md", tree.R("sub/real.txt"));
            }
            ));
            scenarios.Add(("link-to-outside", tree =>
            {
                File.Delete(tree.R("holder/README.md"));
                tree.SymbolicLink("holder/README.md", tree.O("secret.txt"));
            }
            ));
        }

        foreach (var (scenario, change) in scenarios)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var allowHardLinks in new[] { false, true })
                {
                    // Arrange: one file in a folder, granted once as a file root and once as a folder root
                    using var tree = new TestTree();
                    tree.Write("holder/README.md", "ROOT-FILE");
                    tree.Write("sub/real.txt", "REAL");
                    using var fileRoot = tree.OpenScopeRoots(mode, ["holder/README.md", "sub"], allowHardLinks: allowHardLinks);
                    using var folderRoot = tree.OpenScopeRoots(mode, ["holder", "sub"], allowHardLinks: allowHardLinks);
                    var forms = new List<string> { "holder/README.md", "holder/sub/../README.md", "./holder/./README.md", "holder/README.md/" };
                    if (tree.IgnoresCase())
                    {
                        forms.Add("holder/readme.md");
                    }

                    // Act
                    change(tree);

                    // Assert
                    foreach (var form in forms)
                    {
                        Assert.True(
                            Outcome(folderRoot, form) == Outcome(fileRoot, form),
                            $"{scenario}/{mode}/hard links {allowHardLinks} '{form}': file root {Outcome(fileRoot, form)}, folder root {Outcome(folderRoot, form)}");
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Reads a file and describes the outcome: its text, or the fault of the refusal.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path.</param>
    /// <returns>The outcome.</returns>
    private static string Outcome(Scope scope, string path) =>
        scope.TryReadAllText(path, out var text, out var decision) ? $"read:{text}" : $"refused:{decision.Fault}";

    /// <summary>
    ///     Makes primitives that report the name 'l' as a link with an absolute target, whatever the folder holds, so a
    ///     link whose target a test chooses needs no privilege to create.
    /// </summary>
    /// <param name="target">The target text of the link.</param>
    /// <returns>The primitives.</returns>
    private static FaultInjectingPrimitives ScriptedLink(string target) =>
        new(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapOpenChild = (name, result) => name == "l" ? new ChildResult(null, ChildStatus.Link) : result,
            MapReadLink = (name, stored) => name == "l" ? target : stored,
        };
}
