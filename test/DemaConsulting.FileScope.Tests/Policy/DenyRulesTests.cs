namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the DenyRules unit: the compiled patterns, the prefix rule, case and Unicode normalization, the
///     refusal of patterns that could never match below a root, the alias shape, the keys of real paths, and the bounded
///     fail-closed scan of a subtree.
/// </summary>
public class DenyRulesTests
{
    /// <summary>
    ///     Validates the prefix rule: a path is denied when it, or any folder above it, matches a pattern, so a pattern
    ///     that matches a folder withholds everything inside it; a sibling and the root itself (an empty key) are not
    ///     denied.
    /// </summary>
    [Fact]
    public void DenyRules_IsDenied_PrefixRule_AncestorDeniesDescendants()
    {
        // Arrange
        var rules = DenyRules.Create(["secrets", "**/.git"], PathRules.Posix);

        // Act / Assert
        Assert.True(rules.IsDenied(["secrets"]));
        Assert.True(rules.IsDenied(["secrets", "a", "b.txt"]));
        Assert.True(rules.IsDenied(["x", "y", ".git"]));
        Assert.True(rules.IsDenied(["x", ".git", "config"]));
        Assert.False(rules.IsDenied(["pub", "secrets"]));
        Assert.False(rules.IsDenied(["secret"]));
        Assert.False(rules.IsDenied([]));
        Assert.False(DenyRules.None.IsDenied(["secrets"]));
    }

    /// <summary>
    ///     Validates that case and Unicode normalization form cannot avoid a pattern: the match ignores case on every
    ///     rule set and compares names in form C.
    /// </summary>
    [Fact]
    public void DenyRules_IsDenied_CaseAndNormalization_IgnoredOnEveryRuleSet()
    {
        // Arrange
        foreach (var platform in new[] { PathRules.Posix, PathRules.Windows })
        {
            var rules = DenyRules.Create(["Docs/SECRETS/**", "caf\u00e9"], platform);

            // Act / Assert
            Assert.True(rules.IsDenied(["docs", "secrets", "k"]));
            Assert.True(rules.IsDenied(["DOCS", "Secrets"]));
            Assert.True(rules.IsDenied(["CAF\u00c9"]));
            Assert.True(rules.IsDenied([PathKey.PrepareOrRaw("cafe\u0301")]));
            Assert.False(rules.IsDenied(["docs", "public"]));
        }
    }

    /// <summary>
    ///     Validates that '**' may match zero segments, so 'secrets/**' denies the folder 'secrets' itself and not just
    ///     what is below it.
    /// </summary>
    [Fact]
    public void DenyRules_IsDenied_ZeroSegmentDoubleStar_MatchesFolderItself()
    {
        // Arrange
        var rules = DenyRules.Create(["secrets/**"], PathRules.Posix);

        // Act / Assert
        Assert.True(rules.IsDenied(["secrets"]));
        Assert.True(rules.IsDenied(["secrets", "a"]));
        Assert.False(rules.IsDenied(["other", "secrets"]));
    }

    /// <summary>
    ///     Validates that a pattern is anchored to the root while a pattern that starts with '**' matches at any depth.
    /// </summary>
    [Fact]
    public void DenyRules_IsDenied_RootAnchoredVersusNameAnchored_DifferByDepth()
    {
        // Arrange
        var anchored = DenyRules.Create(["secrets"], PathRules.Posix);
        var anywhere = DenyRules.Create(["**/secrets"], PathRules.Posix);

        // Act / Assert
        Assert.True(anchored.IsDenied(["secrets", "x"]));
        Assert.False(anchored.IsDenied(["docs", "secrets", "x"]));
        Assert.True(anywhere.IsDenied(["secrets", "x"]));
        Assert.True(anywhere.IsDenied(["docs", "secrets", "x"]));
    }

    /// <summary>
    ///     Validates that a segment that is not a valid path part on its own (a colon, spaces, a leading dot, brackets,
    ///     braces) is matched as data and never makes the rules fail open, because the key is matched by segments and
    ///     never parsed as text.
    /// </summary>
    [Fact]
    public void DenyRules_IsDenied_OddSegmentText_StillMatchesAsData()
    {
        // Arrange
        var rules = DenyRules.Create(["**/a:b", "**/ spaced ", "**/*.PEM", "**/[x]y"], PathRules.Posix);

        // Act / Assert
        Assert.True(rules.IsDenied(["d", "a:b"]));
        Assert.True(rules.IsDenied(["d", " spaced "]));
        Assert.True(rules.IsDenied(["d", ".hidden.pem"]));
        Assert.True(rules.IsDenied(["d", "xy"]));
        Assert.False(rules.IsDenied(["d", "a", "b"]));
    }

    /// <summary>
    ///     Validates that brace alternatives are expanded, so '{a,b}' denies both names instead of silently matching
    ///     nothing.
    /// </summary>
    [Fact]
    public void DenyRules_IsDenied_Braces_Expanded()
    {
        // Arrange
        var rules = DenyRules.Create(["**/{.git,.ssh}", "keys/*.{pem,key}"], PathRules.Posix);

        // Act / Assert
        Assert.True(rules.IsDenied(["a", ".git"]));
        Assert.True(rules.IsDenied([".ssh", "id"]));
        Assert.True(rules.IsDenied(["keys", "a.PEM"]));
        Assert.True(rules.IsDenied(["keys", "b.key"]));
        Assert.False(rules.IsDenied(["keys", "c.txt"]));
        Assert.False(rules.IsDenied(["a", ".{git,ssh}"]));
    }

    /// <summary>
    ///     Validates that a pattern that could never match a key below a root is refused when the rules are created,
    ///     because it would silently deny nothing: a rooted pattern, a Windows drive pattern, a leading '..', and a
    ///     pattern that names no entry.
    /// </summary>
    [Fact]
    public void DenyRules_Create_RootedDriveDotDotAndEmptyName_InvalidPattern()
    {
        // Act / Assert
        foreach (var pattern in new[] { "/etc/**", "../x", "a/../../x", ".", "./", "**/../x" })
        {
            var error = Assert.Throws<PathException>(() => DenyRules.Create([pattern], PathRules.Posix));
            Assert.True(error.Fault is PathFault.InvalidPattern or PathFault.Escapes, pattern + " " + error.Fault);
        }

        foreach (var pattern in new[] { @"C:\x\**", "C:/x", @"\\server\share\x", "C:x", @"\x" })
        {
            Assert.Throws<PathException>(() => DenyRules.Create([pattern], PathRules.Windows));
        }
    }

    /// <summary>
    ///     Validates that an empty or malformed pattern, and a null pattern or list, are refused when the rules are
    ///     created, and that no patterns is the rules that deny nothing.
    /// </summary>
    [Fact]
    public void DenyRules_Create_EmptyMalformedAndNull_Refused()
    {
        // Act / Assert
        foreach (var pattern in new[] { "", "a[b", "a**b", "a\0b" })
        {
            Assert.Equal(PathFault.InvalidPattern, Assert.Throws<PathException>(() => DenyRules.Create([pattern], PathRules.Posix)).Fault);
        }

        Assert.Throws<ArgumentNullException>(() => DenyRules.Create([null!], PathRules.Posix));
        Assert.Throws<ArgumentNullException>(() => DenyRules.Create(null!, PathRules.Posix));
        Assert.Throws<ArgumentNullException>(() => DenyRules.Create([], null!));
        Assert.True(DenyRules.Create([], PathRules.Posix).IsEmpty);
        Assert.False(DenyRules.Create(["a"], PathRules.Posix).IsEmpty);
    }

    /// <summary>
    ///     Validates that a folder that no pattern could match below is pruned (never scanned) and one that some pattern
    ///     could still match below is not, for literal bases, name-anchored patterns, and the folder itself.
    /// </summary>
    [Fact]
    public void DenyRules_CouldDenyBelow_PrunesLiteralBases()
    {
        // Arrange
        var rules = DenyRules.Create(["docs/secrets/**"], PathRules.Posix);
        var anywhere = DenyRules.Create(["**/.git"], PathRules.Posix);

        // Act / Assert
        Assert.True(rules.CouldDenyBelow([]));
        Assert.True(rules.CouldDenyBelow(["docs"]));
        Assert.True(rules.CouldDenyBelow(["DOCS", "secrets"]));
        Assert.False(rules.CouldDenyBelow(["other"]));
        Assert.False(rules.CouldDenyBelow(["docs", "public"]));
        Assert.True(anywhere.CouldDenyBelow(["any", "where"]));
        Assert.False(DenyRules.None.CouldDenyBelow(["docs"]));
    }

    /// <summary>
    ///     Validates the whole-key match used by a caller that has decided every folder above: only the key itself is
    ///     matched, not its ancestors.
    /// </summary>
    [Fact]
    public void DenyRules_IsEntryDenied_WholeKeyOnly()
    {
        // Arrange
        var rules = DenyRules.Create(["secrets"], PathRules.Posix);

        // Act / Assert
        Assert.True(rules.IsEntryDenied(["secrets"]));
        Assert.False(rules.IsEntryDenied(["secrets", "child"]));
        Assert.True(rules.IsDenied(["secrets", "child"]));
    }

    /// <summary>
    ///     Validates the alias shape rule: a name shaped like a short (8.3) alias is found whatever the operating system,
    ///     and an ordinary name is not.
    /// </summary>
    [Fact]
    public void DenyRules_HasAliasShape_ShortNameShape_FoundOnEveryPlatform()
    {
        // Act / Assert
        Assert.True(DenyRules.HasAliasShape(["a", "PROGRA~1"]));
        Assert.True(DenyRules.HasAliasShape(["LONGKE~1.PEM"]));
        Assert.False(DenyRules.HasAliasShape(["plain", "key.pem", "a~b"]));
        Assert.False(DenyRules.HasAliasShape([]));
    }

    /// <summary>
    ///     Validates the key of a real path: its segments below the root that contains it, in form C, empty for the root
    ///     itself, and unreadable text yields no key.
    /// </summary>
    [Fact]
    public void DenyRules_SegmentsBelow_RealPathBelowRoot_KeyInFormC()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("docs");
        using var scope = tree.Open(LinkMode.Within);
        var root = scope.Roots.Roots[0];

        // Act
        var below = DenyRules.SegmentsBelow(tree.R("docs/cafe\u0301/x"), root, scope.Roots.Rules);
        var itself = DenyRules.SegmentsBelow(tree.Root, root, scope.Roots.Rules);
        var shorter = DenyRules.SegmentsBelow(Path.GetPathRoot(tree.Root)!, root, scope.Roots.Rules);

        // Assert
        Assert.Equal(["docs", "caf\u00e9", "x"], below!);
        Assert.Empty(itself!);
        Assert.Null(shorter);
    }

    /// <summary>Names with a code point that has no normalized form, built in code (an attribute cannot hold an unpaired surrogate).</summary>
    public static readonly TheoryData<string> InvalidNames = ["a\uD800b", "a\uDC00b", "a\uFFFEb"];

    /// <summary>
    ///     Validates that a real path with a segment that has no normalized form (a lone surrogate or U+FFFE, which NTFS can
    ///     store) yields no key, so a caller refuses it (fail closed), and never throws (issue 44).
    /// </summary>
    /// <param name="segment">A segment with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void DenyRules_SegmentsBelow_InvalidCodePointInSegment_NoKey(string segment)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("docs");
        using var scope = tree.Open(LinkMode.Within);
        var root = scope.Roots.Roots[0];

        // Act
        var below = DenyRules.SegmentsBelow(tree.R("docs/" + segment + "/x"), root, scope.Roots.Rules);

        // Assert
        Assert.Null(below);
    }

    /// <summary>
    ///     Validates that a scan refuses a subtree that holds an entry whose name has no normalized form: no pattern can
    ///     be proved not to match it, so it is Denied with the unnormalizable hint (fail closed), never an
    ///     ArgumentException, and every handle is closed (issue 44).
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void DenyRules_ScanSubtree_InvalidCodePointInEntryName_DeniedUnnormalizable(string name)
    {
        // Arrange: top lists one more entry that is named with the invalid code point
        using var tree = new TestTree();
        tree.Write("top/ok.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapEntries = entries => [.. entries, new DirectoryEntry(name, EntryKind.File)],
        };
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var decision = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Equal(DenyRules.UnnormalizableHint, decision.Hint);
        Assert.Empty(primitives.Leaked(folder));
    }

    /// <summary>Deny patterns with a code point that has no normalized form, built in code (an attribute cannot hold an unpaired surrogate).</summary>
    public static readonly TheoryData<string> InvalidPatterns = ["secrets/\uD800", "**/\uDC00", "a\uFFFE"];

    /// <summary>
    ///     Validates that a real path with no key says why: a segment with no normalized form is unnormalizable, a path
    ///     shorter than the root is unreadable, and an ordinary path has a key.
    /// </summary>
    [Fact]
    public void DenyRules_TryGetSegmentsBelow_UnnormalizableUnreadableAndKey_Distinguished()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("docs");
        using var scope = tree.Open(LinkMode.Within);
        var root = scope.Roots.Roots[0];

        // Act
        var unnormalizable = DenyRules.TryGetSegmentsBelow(tree.R("docs/a\uD800b"), root, scope.Roots.Rules, out var none);
        var unreadable = DenyRules.TryGetSegmentsBelow(Path.GetPathRoot(tree.Root)!, root, scope.Roots.Rules, out _);
        var key = DenyRules.TryGetSegmentsBelow(tree.R("docs/x"), root, scope.Roots.Rules, out var below);

        // Assert
        Assert.Equal(BelowStatus.Unnormalizable, unnormalizable);
        Assert.Empty(none);
        Assert.Equal(BelowStatus.Unreadable, unreadable);
        Assert.Equal(BelowStatus.Key, key);
        Assert.Equal(["docs", "x"], below);
    }

    /// <summary>
    ///     Validates that deny patterns that are not valid are refused when the rules are created: a pattern with a lone
    ///     surrogate or U+FFFE is an InvalidPattern, not an ArgumentException (issue 44).
    /// </summary>
    /// <param name="pattern">A pattern with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidPatterns))]
    public void DenyRules_Create_InvalidCodePointInPattern_InvalidPattern(string pattern)
    {
        // Act
        var error = Assert.Throws<PathException>(() => DenyRules.Create([pattern], PathRules.Posix));

        // Assert
        Assert.Equal(PathFault.InvalidPattern, error.Fault);
    }

    /// <summary>
    ///     Validates that a scan finds a denied entry at depth and refuses, prunes folders that cannot hold one (never
    ///     listing them), and allows a clean subtree.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_FindsDeniedAtDepthAndPrunes()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("top/a/b/c/.git/HEAD");
        tree.Write("top/pruned/x.txt");
        tree.Write("clean/a/b/f.txt");
        tree.Write("literal/deep/er/f.txt");
        tree.Write("literal/secrets/k.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives);
        using var folder = primitives.OpenRoot(tree.Root);
        var anywhere = DenyRules.Create(["**/.git"], PathRules.Current);
        var literal = DenyRules.Create(["literal/secrets/**"], PathRules.Current);

        // Act
        var found = anywhere.ScanSubtree(primitives, folder, "top", ["top"], null, "top");
        var clean = anywhere.ScanSubtree(primitives, folder, "clean", ["clean"], null, "clean");
        primitives.ListedRealPaths.Clear();
        var pruned = literal.ScanSubtree(primitives, folder, "literal", ["literal"], null, "literal");

        // Assert
        Assert.Equal(PathFault.Denied, found.Fault);
        Assert.True(clean.IsAllowed);
        Assert.Equal(PathFault.Denied, pruned.Fault);
        Assert.DoesNotContain(primitives.ListedRealPaths, path => path.EndsWith("deep", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots.Select(root => root.Handle).Append(folder).ToArray()));
    }

    /// <summary>
    ///     Validates the destination key of a move: an entry is refused when a pattern matches it where it will be after
    ///     the move, even though it is not denied where it is now.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_DestinationKey_DeniedAfterTheMove()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("tmp/vault/secrets/x.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var folder = primitives.OpenRoot(tree.R("tmp"));
        var rules = DenyRules.Create(["vault/secrets/**"], PathRules.Current);

        // Act
        var staying = rules.ScanSubtree(primitives, folder, "vault", ["tmp", "vault"], ["tmp", "vault"], "tmp/vault");
        var moving = rules.ScanSubtree(primitives, folder, "vault", ["tmp", "vault"], ["vault"], "tmp/vault");
        var notMoving = rules.ScanSubtree(primitives, folder, "vault", ["tmp", "vault"], null, "tmp/vault");

        // Assert
        Assert.True(staying.IsAllowed);
        Assert.Equal(PathFault.Denied, moving.Fault);
        Assert.True(notMoving.IsAllowed);
    }

    /// <summary>
    ///     Validates that a link in the subtree is checked by its own name and never entered: a link to a folder that
    ///     holds a denied name is allowed (and the target is never listed) unless the link's own name is denied.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_Link_CheckedByNameNeverEntered()
    {
        // Arrange: top/lnk links to the outside folder, which holds a .git folder
        using var tree = new TestTree();
        tree.Write("top/f.txt");
        tree.FolderLink("top/lnk", tree.Outside);
        Directory.CreateDirectory(tree.O(".git"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var folder = primitives.OpenRoot(tree.Root);
        var byContent = DenyRules.Create(["**/.git"], PathRules.Current);
        var byName = DenyRules.Create(["**/lnk"], PathRules.Current);

        // Act
        var content = byContent.ScanSubtree(primitives, folder, "top", ["top"], null, "top");
        var name = byName.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.True(content.IsAllowed);
        Assert.Equal(PathFault.Denied, name.Fault);
        Assert.DoesNotContain(primitives.ListedRealPaths, path => path.StartsWith(tree.Outside, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Validates that a folder on another mount cannot be proved free of denied names and fails closed.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_OtherMount_Unprovable()
    {
        // Arrange
        Assert.SkipWhen((FileSystemPrimitives.ForCurrentPlatform().Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");
        using var tree = new TestTree();
        tree.Write("top/inner/f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("top/inner")),
        };
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var decision = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Contains(DenyRules.UnprovableHint, decision.Message, StringComparison.Ordinal);
        Assert.Empty(primitives.Leaked(folder));
    }

    /// <summary>
    ///     Validates that a folder whose mount cannot be told is not proved to be on the mount of its parent and fails
    ///     closed, whichever of the two mounts is unknown (skipped where the platform reports no mounts).
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_UnknownMountId_FailsClosed()
    {
        // Arrange
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen((platform.Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");
        using var tree = new TestTree();
        tree.Write("top/inner/f.txt");
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act: the mount of the folder below the top is unknown, then the mount of the top (the parent of inner is the top)
        var results = new[] { tree.R("top/inner"), tree.R("top") }
            .Select(unknown => new FaultInjectingPrimitives(platform)
            {
                MapMountId = (real, mount) => string.Equals(real, unknown, StringComparison.OrdinalIgnoreCase) ? null : mount,
            })
            .Select(primitives =>
            {
                using var folder = primitives.OpenRoot(tree.Root);
                return (Decision: rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top"), Leaked: primitives.Leaked(folder).Any());
            })
            .ToList();
        using var knownFolder = platform.OpenRoot(tree.Root);
        var known = rules.ScanSubtree(platform, knownFolder, "top", ["top"], null, "top");

        // Assert
        Assert.All(results, result =>
        {
            Assert.Equal(PathFault.Denied, result.Decision.Fault);
            Assert.Contains(DenyRules.UnprovableHint, result.Decision.Message, StringComparison.Ordinal);
            Assert.False(result.Leaked);
        });
        Assert.True(known.IsAllowed);
    }

    /// <summary>
    ///     Validates that an entry listed as another kind (a folder whose metadata the file system denied is listed so) is
    ///     not skipped unproved: when it cannot be opened as a folder because access is denied, the subtree fails closed.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_OtherKindEntryAccessDenied_FailsClosed()
    {
        // Arrange: top/locked is listed as another kind and cannot be opened
        using var tree = new TestTree();
        tree.Write("top/locked/f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapEntries = entries => [.. entries.Select(entry => entry.Name == "locked" ? entry with { Kind = EntryKind.Other } : entry)],
            MapOpenChild = (name, result) => name == "locked" ? new ChildResult(null, ChildStatus.AccessDenied) : result,
        };
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var decision = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Contains(DenyRules.UnprovableHint, decision.Message, StringComparison.Ordinal);
        Assert.Empty(primitives.Leaked(folder));
    }

    /// <summary>
    ///     Validates that an entry listed as another kind that opens as a folder is looked into like one, so a denied
    ///     entry inside it is found.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_OtherKindEntryThatIsFolder_Entered()
    {
        // Arrange: top/odd is listed as another kind but is a folder that holds a .git folder
        using var tree = new TestTree();
        tree.Write("top/odd/deeper/.git/HEAD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapEntries = entries => [.. entries.Select(entry => entry.Name == "odd" ? entry with { Kind = EntryKind.Other } : entry)],
        };
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var decision = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Contains(DenyRules.DeniedHint, decision.Message, StringComparison.Ordinal);
        Assert.Empty(primitives.Leaked(folder));
    }

    /// <summary>
    ///     Validates that an entry of another kind that the open proves is not a folder (a pipe, a socket, a device) does
    ///     not refuse a subtree that holds nothing denied.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_OtherKindEntryNotAFolder_Allowed()
    {
        // Arrange: top/special is listed as another kind and is not a folder
        using var tree = new TestTree();
        tree.Write("top/special");
        tree.Write("top/ok/f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapEntries = entries => [.. entries.Select(entry => entry.Name == "special" ? entry with { Kind = EntryKind.Other } : entry)],
        };
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var decision = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.True(decision.IsAllowed, decision.Message);
        Assert.Empty(primitives.Leaked(folder));
    }
    /// <summary>
    ///     Validates that a folder in the subtree that the process cannot list cannot be proved free of denied names and
    ///     fails closed, while the same scan allows the subtree once it can be listed (skipped where the platform cannot
    ///     make a folder unreadable for this process, for example when running as root).
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_UnreadableFolder_FailsClosed()
    {
        // Arrange: top/locked cannot be listed, so a .git folder in it could not be seen
        using var tree = new TestTree();
        tree.Write("top/open/f.txt");
        tree.Write("top/locked/f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);
        PathDecision refused;
        using (tree.MakeUnreadable("top/locked"))
        {
            Assert.SkipWhen(TestTree.CanList(tree.R("top/locked")), "the process can list a folder it was denied (privileged, or the file system enforces no access control)");

            // Act
            refused = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");
        }

        var readable = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.Equal(PathFault.Denied, refused.Fault);
        Assert.Contains(DenyRules.UnprovableHint, refused.Message, StringComparison.Ordinal);
        Assert.True(readable.IsAllowed);
        Assert.Empty(primitives.Leaked(folder));
    }

    /// <summary>
    ///     Validates that a name that is no longer a folder fails as changed and a missing name inside the subtree is
    ///     skipped, so a scan never throws for a race it can describe.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_NameNotAFolder_Changed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("file.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var file = rules.ScanSubtree(primitives, folder, "file.txt", ["file.txt"], null, "file.txt");
        var missing = rules.ScanSubtree(primitives, folder, "gone", ["gone"], null, "gone");

        // Assert
        Assert.Equal(PathFault.Changed, file.Fault);
        Assert.Equal(PathFault.Changed, missing.Fault);
    }

    /// <summary>
    ///     Validates the entry bound of a scan: a subtree with more entries than the bound cannot be proved free of denied
    ///     names and is refused (fail closed), while a subtree within the bound is scanned.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_EntryLimit_FailsClosed()
    {
        // Arrange: every listing reports one more entry than the bound, none of them denied
        using var tree = new TestTree();
        tree.Folder("top");
        var many = Enumerable.Range(0, DenyRules.MaxScanEntries + 1).Select(index => new DirectoryEntry("f" + index, EntryKind.File)).ToList();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform()) { MapEntries = _ => many };
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var over = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");
        primitives.MapEntries = _ => many.Take(DenyRules.MaxScanEntries).ToList();
        var within = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.Equal(PathFault.Denied, over.Fault);
        Assert.Contains(DenyRules.UnprovableHint, over.Message, StringComparison.Ordinal);
        Assert.True(within.IsAllowed);
    }

    /// <summary>
    ///     Validates the depth bound of a scan: a subtree nested deeper than the bound cannot be proved free of denied
    ///     names and is refused (fail closed), and every handle the scan opened is closed.
    /// </summary>
    [Fact]
    public void DenyRules_ScanSubtree_DepthLimit_FailsClosed()
    {
        // Arrange: every listing reports one folder, and every open of it succeeds with the root folder's handle
        using var tree = new TestTree();
        tree.Folder("top");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapEntries = _ => [new DirectoryEntry("d", EntryKind.Folder)],
            MapOpenChild = (name, result) => name == "d" ? new ChildResult(platform.OpenRoot(tree.Root), ChildStatus.Opened) : result,
        };
        using var folder = primitives.OpenRoot(tree.Root);
        var rules = DenyRules.Create(["**/.git"], PathRules.Current);

        // Act
        var decision = rules.ScanSubtree(primitives, folder, "top", ["top"], null, "top");

        // Assert
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Contains(DenyRules.UnprovableHint, decision.Message, StringComparison.Ordinal);
        Assert.Empty(primitives.Leaked(folder));
    }
}
