namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the PathWalker unit: walking written paths from held roots under each link mode, over every
///     primitives implementation (the platform implementation with its kernel fast path, the same implementation forced
///     to walk component by component, and the managed implementation).
/// </summary>
public class PathWalkerTests
{
    /// <summary>
    ///     Validates that a plain file under the root is read in every mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_PlainFile_ReadInEveryMode()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Follow, "sub/f.txt", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Within, "sub/f.txt", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Block, "sub/f.txt", "read:INSIDE");
    }

    /// <summary>
    ///     Validates that a folder link to the outside is refused in block mode (as a link) and in within mode (as
    ///     outside the roots), and followed in the follow mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FolderLinkToOutside_RefusedWhenContained()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Block, "escape/f.txt", "refused:LinkRefused");
        ExpectEveryRow(tree, LinkMode.Within, "escape/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Follow, "escape/f.txt", "read:SECRET");
    }

    /// <summary>
    ///     Validates that a folder link (absolute target) to a folder inside the root is walked in within mode and
    ///     refused in block mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FolderLinkInside_WithinFollowsBlockRefuses()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("alias", tree.R("real"));

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Within, "alias/f.txt", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Block, "alias/f.txt", "refused:LinkRefused");
    }

    /// <summary>
    ///     Validates that relative symbolic link targets are walked from the link's folder, and refused when they climb
    ///     out of the root.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_RelativeSymbolicLinks_InsideReadEscapeRefused()
    {
        // Arrange: in/to-file -> ../real/f.txt (inside), in/up -> ../../outside (escape)
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.SymbolicLink("in/to-file", "../real/f.txt".Replace('/', Path.DirectorySeparatorChar));
        tree.SymbolicLink("in/up", "../../outside".Replace('/', Path.DirectorySeparatorChar), folder: true);

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Within, "in/to-file", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Within, "in/up/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Block, "in/to-file", "refused:LinkRefused");
    }

    /// <summary>
    ///     Validates that '..' segments that climb above the root are refused before any I/O.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_DotDotAboveRoot_RefusedOutsideRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Within, "../outside/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Block, "sub/../../outside/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Block, "sub/../sub/f.txt", "read:INSIDE");
    }

    /// <summary>
    ///     Validates that a link loop is refused with LinkRefused after the link budget, in within mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_LinkLoop_RefusedAfterBudget()
    {
        // Arrange: a -> b and b -> a
        using var tree = new TestTree();
        tree.FolderLink("a", tree.R("b"));
        tree.FolderLink("b", tree.R("a"));

        // Act / Assert: the native rows decide; the managed row may report the loop as not found
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var scope = tree.Open(LinkMode.Within, primitives, fast);
            Assert.True(scope.Outcome("a/f.txt") == "refused:LinkRefused", name);
        }
    }

    /// <summary>
    ///     Validates that missing entries are refused with NotFound and that a folder read as a file is refused with
    ///     NotRegularFile.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_MissingAndWrongKind_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Block, "sub/missing.txt", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Within, "missing/f.txt", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Within, "sub/f.txt/x", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Block, "sub", "refused:NotRegularFile");
        ExpectEveryRow(tree, LinkMode.Follow, "sub", "refused:NotRegularFile");
        ExpectEveryRow(tree, LinkMode.Follow, "missing/f.txt", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Follow, "sub/missing.txt", "refused:NotFound");
    }

    /// <summary>
    ///     Validates that a hard link to an outside file is refused in the contained modes unless explicitly allowed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_HardLinkToOutside_RefusedUnlessAllowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));

        // Act / Assert: link counts come from the native primitives
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var within = tree.Open(LinkMode.Within, primitives, fast);
            using var block = tree.Open(LinkMode.Block, primitives, fast);
            using var allowing = tree.Open(LinkMode.Within, primitives, fast, allowHardLinks: true);
            Assert.True(within.Outcome("hard.txt") == "refused:HardLinkRefused", name);
            Assert.True(block.Outcome("hard.txt") == "refused:HardLinkRefused", name);
            Assert.True(allowing.Outcome("hard.txt") == "read:SECRET", name);
        }
    }

    /// <summary>
    ///     Validates that the root itself opens as a folder and that the returned handle is owned by the caller.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_RootFolder_ReopenedForCaller()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var result = scope.Walker.TryOpen(".", OpenIntent.ReadFolder);

        // Assert: a separate handle, so closing it leaves the held root open
        Assert.True(result.Decision.IsAllowed);
        Assert.NotSame(scope.Roots.Roots[0].Handle, result.Handle);
        result.Handle!.Dispose();
        Assert.False(scope.Roots.Roots[0].Handle.IsDisposed);
        Assert.Equal(EntryKind.Folder, result.Facts!.Kind);
    }

    /// <summary>
    ///     Validates that refused walks close every handle they opened.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_Refusals_LeakNoHandles()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");
        tree.FolderLink("sub/escape", tree.Outside);
        tree.HardLink("sub/hard.txt", tree.O("secret.txt"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var fast in new[] { true, false })
            {
                using var scope = tree.Open(mode, primitives, fast);

                // Act
                var outcomes = new[] { "sub/escape/f.txt", "sub/hard.txt", "sub/missing", "sub" }.Select(scope.Outcome).ToList();

                // Assert
                Assert.All(outcomes, outcome => Assert.StartsWith("refused:", outcome, StringComparison.Ordinal));
                Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that Open throws the refusal's exception and returns the handle when allowed.
    /// </summary>
    [Fact]
    public void PathWalker_Open_RefusalAndSuccess_ThrowOrReturn()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var scope = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal("INSIDE", scope.ReadText("f.txt"));
        Assert.Equal(PathFault.OutsideRoots, Assert.Throws<PathAccessException>(() => scope.Walker.Open("../outside/f.txt", OpenIntent.ReadFile)).Fault);
        Assert.Throws<FileNotFoundException>(() => scope.Walker.Open("missing.txt", OpenIntent.ReadFile));
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => scope.Walker.Open("a\0b", OpenIntent.ReadFile)).Fault);
    }

    /// <summary>
    ///     Validates that a name that keeps flipping between a link and a non-link is refused as changed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_LinkThatKeepsVanishing_RefusedChanged()
    {
        // Arrange: primitives that classify every child as a link whose target cannot be read
        var primitives = new FlappingPrimitives();
        primitives.Inner.Existing.Add("/root");
        using var roots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, false);
        var walker = new PathWalker(roots, new AccessEvaluator(roots), useKernelFastPath: false);

        // Act
        var result = walker.TryOpen("x", OpenIntent.ReadFile);

        // Assert
        Assert.Equal(PathFault.Changed, result.Decision.Fault);
    }

    /// <summary>
    ///     Validates that a contained open reads the handle's facts and real path, synchronizes the folder of the
    ///     opened name where that name can be removed while open and looks the name up again in that folder (opening it
    ///     without following a link and reading its facts), and reads the facts and real path again, so the decision
    ///     uses the last observation, while the follow mode reads them once.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_ContainedMode_ReadsFactsAroundRealPath()
    {
        // Platforms that pin opened names (Windows) need no synchronization and no second lookup of the name
        var settle = FileSystemPrimitives.ForCurrentPlatform().OpenedNamesPinned ? string.Empty : "SynchronizeFolder,OpenChild,GetInfo,";
        foreach (var (mode, expected) in new[]
                 {
                     (LinkMode.Within, $"GetInfo,GetRealPath,{settle}GetInfo,GetRealPath"),
                     (LinkMode.Block, $"GetInfo,GetRealPath,{settle}GetInfo,GetRealPath"),
                     (LinkMode.Follow, "GetInfo,GetRealPath"),
                 })
        {
            // Arrange: record the fact, real-path, synchronization, and open calls of one read from its first fact
            // reading on, after the scope is created
            using var tree = new TestTree();
            tree.Write("f.txt");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives);
            var observed = new List<string>();
            primitives.Before = (operation, _) =>
            {
                if (operation is PrimitiveOperation.GetInfo or PrimitiveOperation.GetRealPath or PrimitiveOperation.SynchronizeFolder ||
                    (operation == PrimitiveOperation.OpenChild && observed.Count > 0))
                {
                    observed.Add(operation.ToString());
                }
            };

            // Act
            var outcome = scope.Outcome("f.txt");

            // Assert
            Assert.Equal("read:INSIDE", outcome);
            Assert.Equal(expected, string.Join(",", observed));
        }
    }

    /// <summary>
    ///     Validates that facts that differ between the observations before and after the real path are refused as
    ///     changed, and that the handle is closed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FactsChangedAcrossRealPath_RefusedChanged()
    {
        // Arrange: primitives whose link count changes on every fact read, as when a link is added concurrently
        var primitives = new ShiftingFactsPrimitives();
        primitives.Inner.Existing.Add("/root");
        using var roots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, false);
        var walker = new PathWalker(roots, new AccessEvaluator(roots), useKernelFastPath: false);

        // Act
        var result = walker.TryOpen(".", OpenIntent.ReadFolder);

        // Assert
        Assert.Equal(PathFault.Changed, result.Decision.Fault);
        Assert.Null(result.Handle);
        Assert.True(primitives.LastDecided?.IsDisposed, "the refused handle was not closed");
    }

    /// <summary>
    ///     Expects the same outcome for a path in a mode over every primitives row.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="path">The path as written, relative to the root.</param>
    /// <param name="expected">The expected outcome.</param>
    private static void ExpectEveryRow(TestTree tree, LinkMode mode, string path, string expected)
    {
        var failures = new List<string>();
        foreach (var (name, primitives, fast) in PrimitiveMatrix.All)
        {
            using var scope = tree.Open(mode, primitives, fast);
            var actual = scope.Outcome(path);
            if (actual != expected)
            {
                failures.Add($"{name}: {actual}");
            }
        }

        Assert.True(failures.Count == 0, $"{mode} '{path}' expected {expected} but: {string.Join("; ", failures)}");
    }

    /// <summary>
    ///     Primitives (POSIX rules) whose children are always links with unreadable targets.
    /// </summary>
    private sealed class FlappingPrimitives : IFileSystemPrimitives
    {
        /// <summary>
        ///     Gets the scripted primitives handling everything else.
        /// </summary>
        public ScriptedPrimitives Inner { get; } = new() { Rules = PathRules.Posix };

        /// <inheritdoc/>
        public PrimitiveCapabilities Capabilities => Inner.Capabilities;

        /// <inheritdoc/>
        public bool HardLinkPathsAmbiguous => false;

        /// <inheritdoc/>
        public PathRules Rules => Inner.Rules;

        /// <inheritdoc/>
        public bool OpenedNamesPinned => false;

        /// <inheritdoc/>
        public FsHandle OpenRoot(string fullyQualifiedPath) => Inner.OpenRoot(fullyQualifiedPath);

        /// <inheritdoc/>
        public FsHandle ReopenDirectory(FsHandle folder) => Inner.ReopenDirectory(folder);

        /// <inheritdoc/>
        public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent) => new(null, ChildStatus.Link);

        /// <inheritdoc/>
        public string? ReadLink(FsHandle folder, string name) => null;

        /// <inheritdoc/>
        public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) => KernelResult.Defer;

        /// <inheritdoc/>
        public EntryFacts GetInfo(FsHandle handle) => Inner.GetInfo(handle);

        /// <inheritdoc/>
        public FileSystemLocality GetLocality(FsHandle handle) => Inner.GetLocality(handle);

        /// <inheritdoc/>
        public string? GetRealPath(FsHandle handle) => Inner.GetRealPath(handle);

        /// <inheritdoc/>
        public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder) => Inner.ListNames(folder);

        /// <inheritdoc/>
        public void SynchronizeFolder(FsHandle folder) => Inner.SynchronizeFolder(folder);
    }

    /// <summary>
    ///     Primitives (POSIX rules) whose facts report a different link count on every read, and which remember the
    ///     last handle whose facts were read.
    /// </summary>
    private sealed class ShiftingFactsPrimitives : IFileSystemPrimitives
    {
        /// <summary>The number of fact reads so far, used as the reported link count.</summary>
        private int _reads;

        /// <summary>
        ///     Gets the scripted primitives handling everything else.
        /// </summary>
        public ScriptedPrimitives Inner { get; } = new() { Rules = PathRules.Posix };

        /// <summary>
        ///     Gets the last handle whose facts were read.
        /// </summary>
        public FsHandle? LastDecided { get; private set; }

        /// <inheritdoc/>
        public PrimitiveCapabilities Capabilities => Inner.Capabilities;

        /// <inheritdoc/>
        public bool HardLinkPathsAmbiguous => false;

        /// <inheritdoc/>
        public PathRules Rules => Inner.Rules;

        /// <inheritdoc/>
        public bool OpenedNamesPinned => false;

        /// <inheritdoc/>
        public FsHandle OpenRoot(string fullyQualifiedPath) => Inner.OpenRoot(fullyQualifiedPath);

        /// <inheritdoc/>
        public FsHandle ReopenDirectory(FsHandle folder) => Inner.ReopenDirectory(folder);

        /// <inheritdoc/>
        public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent) => Inner.OpenChild(folder, name, intent);

        /// <inheritdoc/>
        public string? ReadLink(FsHandle folder, string name) => null;

        /// <inheritdoc/>
        public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) => KernelResult.Defer;

        /// <inheritdoc/>
        public EntryFacts GetInfo(FsHandle handle)
        {
            LastDecided = handle;
            return Inner.GetInfo(handle) with { LinkCount = ++_reads };
        }

        /// <inheritdoc/>
        public FileSystemLocality GetLocality(FsHandle handle) => Inner.GetLocality(handle);

        /// <inheritdoc/>
        public string? GetRealPath(FsHandle handle) => Inner.GetRealPath(handle);

        /// <inheritdoc/>
        public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder) => Inner.ListNames(folder);

        /// <inheritdoc/>
        public void SynchronizeFolder(FsHandle folder) => Inner.SynchronizeFolder(folder);
    }
}
