namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of deny patterns (issue 58, decision C17, threat model R21): a pattern narrows every operation alike,
///     is decided on the real path of the opened entry and never on the spelling the caller wrote, is anchored to the root
///     that grants the access, is refused at the follow level, and is re-checked on both ends of a move. Through the
///     public API only. Each test pairs the denied call with a control that is not denied, so a blanket refusal cannot
///     pass, and asserts that nothing was created, changed, moved, or deleted.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>The deny patterns most of these tests use: a root-anchored folder and a name at any depth.</summary>
    private static readonly string[] TreeDenyPatterns = ["docs/secrets/**", "**/.git"];

    /// <summary>The two contained link modes, in which deny patterns apply.</summary>
    private static readonly LinkMode[] DenyModes = [LinkMode.Within, LinkMode.Block];

    /// <summary>
    ///     Creates the tree the deny tests share: a public file, a secrets folder with nested content and an empty folder,
    ///     a source folder with a .git folder, and a folder nothing denies.
    /// </summary>
    /// <returns>The tree; dispose it after the scopes opened on it.</returns>
    private static TestTree DenyTree()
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
    ///     Asserts that a decision is the refusal of a deny pattern.
    /// </summary>
    /// <param name="decision">The decision.</param>
    /// <param name="label">What was decided, for the failure message.</param>
    private static void AssertDenied(PathDecision decision, string label)
    {
        Assert.False(decision.IsAllowed, label);
        Assert.Equal(PathFault.Denied, decision.Fault);
    }

    /// <summary>
    ///     Validates that a scope with deny patterns is refused at the follow level with InvalidOption, as roots are,
    ///     because there is no boundary to anchor patterns to; the trusted scope without patterns is unchanged.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_AtFollow_ThrowsInvalidOption()
    {
        // Arrange
        using var tree = new TestTree();
        var options = new ScopeOptions { BaseDirectory = tree.Root, DenyPatterns = ["**/.git"] };

        // Act
        var error = Assert.Throws<PathException>(() => Scope.Create(options));
        using var trusted = Scope.Trusted(tree.Root);

        // Assert
        Assert.Equal(PathFault.InvalidOption, error.Fault);
        Assert.Equal("**/.git", error.Input);
        Assert.True(trusted.Resolve("a").Length > 0);
    }

    /// <summary>
    ///     Validates that every operation refuses a denied entry with Denied at Within and at Block: the reads and queries,
    ///     the listing of a denied folder, every write and creation (also of a new name below a denied folder), every
    ///     deletion (the predicate of a conditional deletion never runs), and both ends of a move; nothing is created,
    ///     changed, moved, or deleted, and a sibling that is not denied works.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_EveryOperation_DeniedAtWithinAndBlock()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange
            using var tree = DenyTree();
            using var scope = tree.OpenScope(mode, denyPatterns: TreeDenyPatterns);
            var label = mode.ToString();
            var ran = false;

            // Act: every operation on the denied entries
            var read = scope.TryReadAllText("docs/secrets/key.txt", out _, out var readDecision);
            var exists = scope.TryExists("docs/secrets/key.txt", out _, out var existsDecision);
            var info = scope.TryGetInfo("docs/secrets/key.txt", out _, out var infoDecision);
            var real = scope.TryGetRealPath("docs/secrets/key.txt", out _, out var realDecision);
            var list = scope.TryList("docs/secrets", out _, out var listDecision);
            var git = scope.TryReadAllText("src/.git/config", out _, out var gitDecision);
            var write = scope.TryWriteAllText("docs/secrets/key.txt", "X", out var writeDecision);
            var writeNew = scope.TryWriteAllText("docs/secrets/new.txt", "X", out var writeNewDecision);
            var createNew = scope.TryCreateNew("docs/secrets/new2.txt", out var stream, out var createNewDecision);
            stream?.Dispose();
            var folder = scope.TryCreateFolder("docs/secrets/sub", out _, out var folderDecision);
            var existing = scope.TryCreateFolder("docs/secrets/empty", out _, out var existingDecision);
            var delete = scope.TryDelete("docs/secrets/key.txt", out var deleteDecision);
            var deleteIf = scope.TryDeleteIf("docs/secrets/key.txt", _ => ran = true, out _, out var deleteIfDecision);
            var deleteEmpty = scope.TryDeleteEmptyFolder("docs/secrets/empty", out var deleteEmptyDecision);
            var tree1 = scope.TryDeleteTree("docs/secrets", out var tree1Decision);
            var tree2 = scope.TryDeleteTree("docs", out var tree2Decision);
            var moveOut = scope.TryMove("docs/secrets/key.txt", "docs/moved.txt", false, out var moveOutDecision);
            var moveIn = scope.TryMove("docs/public.md", "docs/secrets/public.md", false, out var moveInDecision);

            // Assert: each is refused as Denied
            Assert.False(read || exists || info || real || list || git || write || writeNew || createNew || folder || existing, label);
            Assert.False(delete || deleteIf || deleteEmpty || tree1 || tree2 || moveOut || moveIn, label);
            AssertDenied(readDecision, label + " read");
            AssertDenied(existsDecision, label + " exists");
            AssertDenied(infoDecision, label + " info");
            AssertDenied(realDecision, label + " real path");
            AssertDenied(listDecision, label + " list");
            AssertDenied(gitDecision, label + " .git");
            AssertDenied(writeDecision, label + " write");
            AssertDenied(writeNewDecision, label + " write new");
            AssertDenied(createNewDecision, label + " create new");
            AssertDenied(folderDecision, label + " create folder");
            AssertDenied(existingDecision, label + " create existing folder");
            AssertDenied(deleteDecision, label + " delete");
            AssertDenied(deleteIfDecision, label + " delete if");
            AssertDenied(deleteEmptyDecision, label + " delete empty folder");
            AssertDenied(tree1Decision, label + " delete tree of a denied folder");
            AssertDenied(tree2Decision, label + " delete tree holding a denied entry");
            AssertDenied(moveOutDecision, label + " move out");
            AssertDenied(moveInDecision, label + " move in");
            Assert.False(ran, label);
            Assert.Throws<PathAccessException>(() => scope.ReadAllText("docs/secrets/key.txt"));
            Assert.Throws<PathAccessException>(() => scope.Exists("src/.git/config"));

            // Assert: nothing changed
            Assert.Equal("KEY", File.ReadAllText(tree.R("docs/secrets/key.txt")));
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("docs/public.md")));
            Assert.Equal("DEEP", File.ReadAllText(tree.R("docs/secrets/nested/deep.txt")));
            Assert.Equal("GIT", File.ReadAllText(tree.R("src/.git/config")));
            Assert.True(Directory.Exists(tree.R("docs/secrets/empty")));
            Assert.False(File.Exists(tree.R("docs/secrets/new.txt")));
            Assert.False(File.Exists(tree.R("docs/secrets/new2.txt")));
            Assert.False(Directory.Exists(tree.R("docs/secrets/sub")));
            Assert.False(File.Exists(tree.R("docs/moved.txt")));
            Assert.False(File.Exists(tree.R("docs/secrets/public.md")));

            // Assert: the controls that are not denied work
            Assert.Equal("PUBLIC", scope.ReadAllText("docs/public.md"));
            Assert.Equal("APP", scope.ReadAllText("src/app.cs"));
            Assert.True(scope.Exists("docs/public.md"));
            scope.WriteAllText("docs/ok.txt", "OK");
            Assert.True(scope.CreateFolder("docs/ok-folder"));
            scope.Move("docs/ok.txt", "docs/ok-folder/ok.txt");
            scope.Delete("docs/ok-folder/ok.txt");
            Assert.False(File.Exists(tree.R("docs/ok-folder/ok.txt")));
        }
    }

    /// <summary>
    ///     Validates that case cannot avoid a pattern: every case variant of the folder, the file, and the pattern's own
    ///     spelling is denied at Within and at Block, on every platform (on a case-sensitive file system the variants
    ///     are other, equally denied folders), because the match ignores case on the real path.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_CaseVariants_Denied()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange: where names are told apart by case the variants are real folders of their own
            using var tree = DenyTree();
            tree.Write("docs/SECRETS/upper.txt", "UPPER");
            tree.Write("docs/Secrets/Mixed.TXT", "MIXED");
            using var scope = tree.OpenScope(mode, denyPatterns: TreeDenyPatterns);
            var variants = new List<string> { "docs/secrets/key.txt", "docs/SECRETS/upper.txt", "docs/Secrets/Mixed.TXT", "docs/Secrets/MIXED.txt" };
            if (tree.IgnoresCase())
            {
                variants.AddRange(["DOCS/secrets/KEY.TXT", "Docs/SeCrEtS/key.txt"]);
            }

            // Act / Assert
            foreach (var variant in variants)
            {
                var read = scope.TryReadAllText(variant, out var text, out var decision);
                if (!read && decision.Fault == PathFault.NotFound)
                {
                    // A case-sensitive file system: the variant names nothing, which proves nothing about deny
                    continue;
                }

                Assert.False(read, mode + " " + variant);
                Assert.Null(text);
                AssertDenied(decision, mode + " " + variant);
            }

            Assert.Equal("PUBLIC", scope.ReadAllText("docs/public.md"));
            var listed = scope.TryList("docs/SECRETS", out _, out var listDecision);
            Assert.False(listed);
            AssertDenied(listDecision, mode + " list of a case variant");
        }
    }

    /// <summary>
    ///     Validates that a pattern that matches a folder denies everything below it, including names that do not exist
    ///     yet: a write, a creation, a folder creation, and a move into a missing chain below a denied folder, whether the
    ///     denied folder exists or not, are refused before any folder is created.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_DeniedAncestor_DeniesEverythingBelowIncludingNewNames()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange: 'secrets' is denied as a folder name at any depth and exists under docs; 'vault' is denied and missing
            using var tree = DenyTree();
            using var scope = tree.OpenScope(mode, denyPatterns: ["**/secrets", "vault"]);
            var label = mode.ToString();

            // Act
            var existingChain = scope.TryWriteAllText("docs/secrets/a/b/new.txt", "X", out var existingChainDecision);
            var missingChain = scope.TryWriteAllText("vault/a/b/new.txt", "X", out var missingChainDecision);
            var folderChain = scope.TryCreateFolder("vault/a/b", out _, out var folderChainDecision);
            var createChain = scope.TryCreateNew("vault/a/new.txt", out var stream, out var createChainDecision);
            stream?.Dispose();
            var moveChain = scope.TryMove("docs/public.md", "vault/a/public.md", false, out var moveChainDecision);

            // Assert
            Assert.False(existingChain || missingChain || folderChain || createChain || moveChain, label);
            AssertDenied(existingChainDecision, label + " below an existing denied folder");
            AssertDenied(missingChainDecision, label + " below a missing denied folder");
            AssertDenied(folderChainDecision, label + " folder chain");
            AssertDenied(createChainDecision, label + " create chain");
            AssertDenied(moveChainDecision, label + " move chain");
            Assert.False(Directory.Exists(tree.R("docs/secrets/a")), label);
            Assert.False(Directory.Exists(tree.R("vault")), label);
            Assert.True(File.Exists(tree.R("docs/public.md")), label);
            Assert.True(scope.CreateFolder("docs/newdir/a"), label);
        }
    }

    /// <summary>
    ///     Validates that a link into a denied folder is decided on its target's real path: at Within the read, the
    ///     listing, and the write through the link are refused with Denied and nothing is read or written, and at Block
    ///     the link itself is refused before anything behind it is looked at.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_LinkIntoDeniedFolder_DeniedAtWithin_LinkRefusedAtBlock()
    {
        // Arrange: docs/innocent is a link (a junction on Windows) to the denied docs/secrets
        using var tree = DenyTree();
        tree.FolderLink("docs/innocent", tree.R("docs/secrets"));
        using var within = tree.OpenScope(LinkMode.Within, denyPatterns: TreeDenyPatterns);
        using var block = tree.OpenScope(LinkMode.Block, denyPatterns: TreeDenyPatterns);

        // Act
        var read = within.TryReadAllText("docs/innocent/key.txt", out var text, out var readDecision);
        var list = within.TryList("docs/innocent", out _, out var listDecision);
        var write = within.TryWriteAllText("docs/innocent/new.txt", "X", out var writeDecision);
        var folder = within.TryCreateFolder("docs/innocent/sub", out _, out var folderDecision);
        var blockRead = block.TryReadAllText("docs/innocent/key.txt", out var blockText, out var blockDecision);

        // Assert: the content is never read and nothing is written through the link
        Assert.False(read || list || write || folder || blockRead);
        Assert.Null(text);
        Assert.Null(blockText);
        AssertDenied(readDecision, "read");
        AssertDenied(listDecision, "list");
        AssertDenied(writeDecision, "write");
        AssertDenied(folderDecision, "create folder");
        Assert.Equal(PathFault.LinkRefused, blockDecision.Fault);
        Assert.False(File.Exists(tree.R("docs/secrets/new.txt")));
        Assert.False(Directory.Exists(tree.R("docs/secrets/sub")));
        Assert.Equal("PUBLIC", within.ReadAllText("docs/public.md"));
    }

    /// <summary>
    ///     Validates the deny-first rule of decision C14 (G7) for every operation: a name that the deny patterns refuse
    ///     is Denied before it is refused as a link (a link whose own name is denied, <c>other/.git</c>, to an allowed
    ///     folder), so a read, a listing, a write, a creation, every deletion, a tree deletion and a move are Denied at
    ///     Block, where the walk or the name rule would otherwise refuse the link; at Within a read and a listing follow
    ///     the link and decide on the real path of the target, which is allowed, while every change is Denied by the
    ///     written name. Nothing is read, written, removed, or moved.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_LinkWhoseOwnNameIsDenied_DeniedBeforeLinkRefusedForEveryOperation()
    {
        // Arrange: other/.git is a link (a junction on Windows) to the allowed folder other
        using var tree = DenyTree();
        tree.FolderLink("other/.git", tree.R("other"));
        using var within = tree.OpenScope(LinkMode.Within, denyPatterns: TreeDenyPatterns);
        using var block = tree.OpenScope(LinkMode.Block, denyPatterns: TreeDenyPatterns);

        // Act
        var blockRead = block.TryReadAllText("other/.git/o.txt", out var blockText, out var blockReadDecision);
        var blockList = block.TryList("other/.git", out _, out var blockListDecision);
        var withinRead = within.TryReadAllText("other/.git/o.txt", out var withinText, out var withinReadDecision);
        var withinList = within.TryList("other/.git", out var listing, out var withinListDecision);

        // Assert: the reads
        Assert.False(blockRead || blockList);
        Assert.Null(blockText);
        AssertDenied(blockReadDecision, "block read");
        AssertDenied(blockListDecision, "block list");
        Assert.True(withinRead && withinList, withinReadDecision.Message + withinListDecision.Message);
        Assert.Equal("O", withinText);
        Assert.NotEmpty(listing!.Diagnostics);

        // Act and assert: every change, at both levels, is Denied by the written name and changes nothing
        foreach (var (label, scope) in new[] { ("within", within), ("block", block) })
        {
            AssertDenied(Decide((out PathDecision d) => scope.TryWriteAllText("other/.git", "X", out d)), label + " write");
            AssertDenied(Decide((out PathDecision d) => scope.TryCreateNew("other/.git", out _, out d)), label + " create new");
            AssertDenied(Decide((out PathDecision d) => scope.TryCreateFolder("other/.git", out _, out d)), label + " create folder");
            AssertDenied(Decide((out PathDecision d) => scope.TryDelete("other/.git", out d)), label + " delete");
            AssertDenied(Decide((out PathDecision d) => scope.TryDeleteIf("other/.git", _ => true, out _, out d)), label + " delete if");
            AssertDenied(Decide((out PathDecision d) => scope.TryDeleteEmptyFolder("other/.git", out d)), label + " delete empty folder");
            AssertDenied(Decide((out PathDecision d) => scope.TryDeleteTree("other/.git", out d)), label + " delete tree");
            AssertDenied(Decide((out PathDecision d) => scope.TryMove("other/.git", "other/moved", false, out d)), label + " move source");
            AssertDenied(Decide((out PathDecision d) => scope.TryMove("docs/public.md", "other/.git", true, out d)), label + " move destination");
        }

        Assert.True(Directory.Exists(tree.R("other/.git")));
        Assert.True(File.Exists(tree.R("other/o.txt")));
        Assert.Equal("PUBLIC", within.ReadAllText("docs/public.md"));
    }

    /// <summary>
    ///     Runs an operation of a scope and returns its decision.
    /// </summary>
    /// <param name="operation">The operation, which reports its decision.</param>
    /// <returns>The decision.</returns>
    private static PathDecision Decide(DecisionOperation operation)
    {
        operation(out var decision);
        return decision;
    }

    /// <summary>
    ///     An operation of a scope that reports its decision.
    /// </summary>
    /// <param name="decision">The decision.</param>
    private delegate bool DecisionOperation(out PathDecision decision);

    /// <summary>
    ///     Validates that a write through a link to a denied target is refused at Within: a link to a file in a denied
    ///     folder, and a link to a denied name in an allowed folder, are both Denied and the target keeps its content. A
    ///     symbolic link to a file needs a privilege on Windows, where the test is skipped without it (a run that requires
    ///     links fails instead).
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_WriteThroughLinkToDeniedTarget_DeniedAtWithin()
    {
        // Arrange: pub/a.txt links to the denied docs/secrets/key.txt; pub/b.txt links to docs/ok/cert.pem, a denied name
        using var tree = DenyTree();
        tree.Write("docs/ok/cert.pem", "CERT");
        tree.Write("docs/ok/fine.txt", "FINE");
        tree.SymbolicLink("pub/a.txt", tree.R("docs/secrets/key.txt"));
        tree.SymbolicLink("pub/b.txt", tree.R("docs/ok/cert.pem"));
        tree.SymbolicLink("pub/c.txt", tree.R("docs/ok/fine.txt"));
        using var scope = tree.OpenScope(LinkMode.Within, denyPatterns: ["docs/secrets/**", "**/*.pem"]);

        // Act
        var viaFolder = scope.TryWriteAllText("pub/a.txt", "X", out var folderDecision);
        var viaName = scope.TryWriteAllText("pub/b.txt", "X", out var nameDecision);
        var control = scope.TryWriteAllText("pub/c.txt", "NEW", out var controlDecision);
        var readName = scope.TryReadAllText("pub/b.txt", out _, out var readDecision);

        // Assert: both denied targets are refused and unchanged; the allowed target is written through the link
        Assert.False(viaFolder || viaName || readName);
        AssertDenied(folderDecision, "target in a denied folder");
        AssertDenied(nameDecision, "denied target name");
        AssertDenied(readDecision, "read of the denied target name");
        Assert.True(control, controlDecision.Message);
        Assert.Equal("KEY", File.ReadAllText(tree.R("docs/secrets/key.txt")));
        Assert.Equal("CERT", File.ReadAllText(tree.R("docs/ok/cert.pem")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("docs/ok/fine.txt")));
    }

    /// <summary>
    ///     Validates that a move is refused at both ends: a file moved into a denied area (also one that does not exist
    ///     yet) and a file or a folder moved out of one are Denied, and nothing is created or moved.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_MoveIntoAndOutOfDeniedArea_Denied()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange
            using var tree = DenyTree();
            using var scope = tree.OpenScope(mode, denyPatterns: TreeDenyPatterns);
            var label = mode.ToString();

            // Act
            var into = scope.TryMove("docs/public.md", "docs/secrets/public.md", false, out var intoDecision);
            var intoNew = scope.TryMove("docs/public.md", "docs/secrets/fresh/public.md", false, out var intoNewDecision);
            var outOf = scope.TryMove("docs/secrets/key.txt", "docs/key.txt", false, out var outOfDecision);
            var folderOut = scope.TryMove("docs/secrets/nested", "docs/nested", false, out var folderOutDecision);
            var gitOut = scope.TryMove("src/.git", "src/dot-git", false, out var gitOutDecision);
            var rename = scope.TryMove("src/app.cs", "src/.git/app.cs", false, out var renameDecision);

            // Assert
            Assert.False(into || intoNew || outOf || folderOut || gitOut || rename, label);
            AssertDenied(intoDecision, label + " into");
            AssertDenied(intoNewDecision, label + " into a new folder");
            AssertDenied(outOfDecision, label + " out of");
            AssertDenied(folderOutDecision, label + " folder out of");
            AssertDenied(gitOutDecision, label + " .git renamed");
            AssertDenied(renameDecision, label + " into .git");
            Assert.True(File.Exists(tree.R("docs/public.md")), label);
            Assert.True(File.Exists(tree.R("docs/secrets/key.txt")), label);
            Assert.True(Directory.Exists(tree.R("docs/secrets/nested")), label);
            Assert.True(Directory.Exists(tree.R("src/.git")), label);
            Assert.False(Directory.Exists(tree.R("docs/secrets/fresh")), label);
            Assert.False(File.Exists(tree.R("docs/key.txt")), label);

            // Assert: a move between allowed names is made
            scope.Move("docs/public.md", "docs/renamed.md");
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("docs/renamed.md")));
        }
    }

    /// <summary>
    ///     Validates the anchor shift of a folder move: a root-anchored pattern stops matching when an ancestor moves
    ///     ('docs' to 'pub' would make 'pub/secrets') and starts matching when a folder moves under a name ('tmp/docs' to
    ///     'docs'), so both moves are refused when the subtree holds a denied entry, while a folder that no pattern could
    ///     match below is moved and a name-anchored pattern survives a move.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_FolderMove_AnchorShift_RefusedWhenSubtreeHoldsDenied()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange: docs/secrets exists, and tmp/vault/secrets would become vault/secrets
            using var tree = DenyTree();
            tree.Write("tmp/vault/secrets/x.txt", "X");
            tree.Write("tmp/docs/secrets/x.txt", "X");
            tree.Write("tmp/other/x.txt", "X");
            tree.Write("ok/plain/p.txt", "P");
            tree.Folder("docs-free");
            using var scope = tree.OpenScope(mode, denyPatterns: ["docs/secrets/**", "vault/secrets/**"]);
            var label = mode.ToString();

            // Act
            var away = scope.TryMove("docs", "pub", false, out var awayDecision);
            var under = scope.TryMove("tmp/vault", "vault", false, out var underDecision);
            var shifted = scope.TryMove("tmp/docs", "docs-free/docs", false, out var shiftedDecision);
            var free = scope.TryMove("ok/plain", "ok/plain2", false, out var freeDecision);
            var named = scope.TryMove("tmp/other", "docs/secrets/other", false, out var namedDecision);

            // Assert: moving docs away would un-deny its secrets, moving tmp/vault to vault would make tmp/vault/secrets
            // denied, and a move into a denied folder is refused at its destination
            Assert.False(away || under || named, label);
            AssertDenied(awayDecision, label + " docs to pub");
            AssertDenied(underDecision, label + " tmp/vault to vault");
            AssertDenied(namedDecision, label + " into a denied folder");
            Assert.True(Directory.Exists(tree.R("docs")), label);
            Assert.True(Directory.Exists(tree.R("tmp/vault/secrets")), label);
            Assert.False(Directory.Exists(tree.R("pub")), label);
            Assert.False(Directory.Exists(tree.R("vault")), label);

            // Assert: a folder that no pattern could match below, before or after the move, is moved
            Assert.True(shifted, shiftedDecision.Message);
            Assert.True(free, freeDecision.Message);
            Assert.Equal("P", File.ReadAllText(tree.R("ok/plain2/p.txt")));
        }
    }

    /// <summary>
    ///     Validates that a name-anchored pattern survives a move: a file moves between allowed folders, a folder that
    ///     holds the denied name anywhere below it cannot move, and the denied name cannot be renamed away.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_FolderMove_NameAnchoredPatternSurvivesMove()
    {
        // Arrange
        using var tree = DenyTree();
        tree.Write("lib/inner/.git/HEAD", "HEAD");
        using var scope = tree.OpenScope(LinkMode.Within, denyPatterns: ["**/.git"]);

        // Act
        var file = scope.TryMove("src/app.cs", "lib/app.cs", false, out var fileDecision);
        var holder = scope.TryMove("lib/inner", "inner2", false, out var holderDecision);
        var gitRename = scope.TryMove("src/.git", "src/legit", false, out var gitDecision);

        // Assert
        Assert.True(file, fileDecision.Message);
        Assert.False(holder || gitRename);
        AssertDenied(holderDecision, "folder holding .git");
        AssertDenied(gitDecision, ".git renamed");
        Assert.True(File.Exists(tree.R("lib/app.cs")));
        Assert.True(File.Exists(tree.R("lib/inner/.git/HEAD")));
        Assert.True(File.Exists(tree.R("src/.git/config")));
    }

    /// <summary>
    ///     Validates that a tree deletion is refused up front when the subtree holds a denied entry, at any depth, and
    ///     nothing is deleted (not even the entries that are not denied), while a tree without one is deleted.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_DeleteTree_SubtreeHoldsDenied_RefusedNothingDeleted()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange
            using var tree = DenyTree();
            tree.Write("deep/a/b/c/.git/HEAD", "HEAD");
            tree.Write("deep/a/b/c/ok.txt", "OK");
            tree.Write("deep/a/early.txt", "EARLY");
            using var scope = tree.OpenScope(mode, denyPatterns: TreeDenyPatterns);
            var label = mode.ToString();

            // Act
            var docs = scope.TryDeleteTree("docs", out var docsDecision);
            var deep = scope.TryDeleteTree("deep", out var deepDecision);
            var plain = scope.TryDeleteTree("other", out var plainDecision);

            // Assert
            Assert.False(docs || deep, label);
            AssertDenied(docsDecision, label + " docs");
            AssertDenied(deepDecision, label + " deep");
            Assert.True(File.Exists(tree.R("docs/public.md")), label);
            Assert.True(File.Exists(tree.R("docs/secrets/key.txt")), label);
            Assert.True(File.Exists(tree.R("deep/a/early.txt")), label);
            Assert.True(File.Exists(tree.R("deep/a/b/c/ok.txt")), label);
            Assert.True(File.Exists(tree.R("deep/a/b/c/.git/HEAD")), label);
            Assert.True(plain, plainDecision.Message);
            Assert.False(Directory.Exists(tree.R("other")), label);
        }
    }

    /// <summary>
    ///     Validates that a tree deletion and a move of a folder whose subtree holds a folder the process cannot list are
    ///     refused with Denied and change nothing, because a denied entry in it could not be ruled out (skipped where the
    ///     platform cannot make a folder unreadable for this process, for example when running as root).
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_UnreadableSubfolder_DeleteTreeAndMoveRefusedNothingChanged()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange
            using var tree = DenyTree();
            tree.Write("deep/a/f.txt", "F");
            tree.Write("deep/locked/g.txt", "G");
            using var scope = tree.OpenScope(mode, denyPatterns: TreeDenyPatterns);
            var label = mode.ToString();
            bool deleted;
            bool moved;
            PathDecision deleteDecision;
            PathDecision moveDecision;
            using (tree.MakeUnreadable("deep/locked"))
            {
                Assert.SkipWhen(TestTree.CanList(tree.R("deep/locked")), "the process can list a folder it was denied (privileged, or the file system enforces no access control)");

                // Act
                deleted = scope.TryDeleteTree("deep", out deleteDecision);
                moved = scope.TryMove("deep", "moved", false, out moveDecision);
            }

            // Assert: refused as denied, and nothing was removed or moved
            Assert.False(deleted, label);
            Assert.False(moved, label);
            AssertDenied(deleteDecision, label + " delete");
            AssertDenied(moveDecision, label + " move");
            Assert.True(File.Exists(tree.R("deep/a/f.txt")), label);
            Assert.True(File.Exists(tree.R("deep/locked/g.txt")), label);
            Assert.False(Directory.Exists(tree.R("moved")), label);
            Assert.True(scope.TryDeleteTree("other", out var plain), plain.Message);
        }
    }

    /// <summary>
    ///     Validates that a listing and a glob report a denied entry as a Refused diagnostic with Denied, never silently
    ///     omit it: the listing leaves the entry out and names it in its diagnostics, and a glob neither matches nor
    ///     lists below a denied folder and names the folder or the file.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_ListingAndGlob_DeniedEntriesReportedAsDiagnostics()
    {
        foreach (var mode in DenyModes)
        {
            // Arrange
            using var tree = DenyTree();
            tree.Write("docs/cert.pem", "CERT");
            using var scope = tree.OpenScope(mode, denyPatterns: [.. TreeDenyPatterns, "**/*.pem"]);

            // Act
            var docs = scope.List("docs");
            var src = scope.List("src");
            var glob = scope.Glob(PatternList.Of("**/*"));

            // Assert: the listing leaves denied names out and reports each one
            Assert.Equal(["public.md"], docs.Select(entry => entry.Name));
            Assert.Equal(["app.cs"], src.Select(entry => entry.Name));
            Assert.Equal(["docs/cert.pem", "docs/secrets"], docs.Diagnostics.Select(d => d.Path));
            Assert.All(docs.Diagnostics, d => Assert.Equal((PathDiagnosticKind.Refused, PathFault.Denied), (d.Kind, d.Fault)));
            Assert.Equal(["src/.git"], src.Diagnostics.Select(d => d.Path));
            Assert.Empty(scope.List("other").Diagnostics);

            // Assert: the glob matches only what is not denied and reports what it refused
            var matches = glob.Matches.Select(match => match.RelativePath).ToList();
            Assert.Contains("docs/public.md", matches);
            Assert.Contains("src/app.cs", matches);
            Assert.DoesNotContain(matches, path => path.Contains("secrets", StringComparison.Ordinal) || path.Contains(".git", StringComparison.Ordinal) || path.EndsWith(".pem", StringComparison.Ordinal));
            var refused = glob.Diagnostics.Where(d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied).Select(d => d.Path).ToList();
            Assert.Contains("docs/secrets", refused);
            Assert.Contains("src/.git", refused);
            Assert.Contains("docs/cert.pem", refused);
        }
    }

    /// <summary>
    ///     Validates that patterns are anchored to the deepest root that grants the access: with a nested root, a pattern
    ///     is written for the root that contains the entry, so the outer-anchored spelling does not match below the inner
    ///     root while the inner-anchored one does.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_NestedRoots_AnchoredToDeepestRoot()
    {
        // Arrange: root and root/docs are both roots; docs/secrets/key.txt is under the deeper one
        using var tree = DenyTree();
        var roots = new[] { tree.Root, tree.R("docs") };
        using var outerAnchored = tree.OpenScopeRoots(LinkMode.Within, roots, denyPatterns: ["docs/secrets/**"]);
        using var innerAnchored = tree.OpenScopeRoots(LinkMode.Within, roots, denyPatterns: ["secrets/**"]);

        // Act
        var outer = outerAnchored.TryReadAllText("docs/secrets/key.txt", out var outerText, out var outerDecision);
        var inner = innerAnchored.TryReadAllText("docs/secrets/key.txt", out var innerText, out var innerDecision);
        var top = outerAnchored.TryReadAllText("src/app.cs", out var topText, out _);

        // Assert: the deepest root (docs) anchors the key, which is 'secrets/key.txt'
        Assert.True(outer, outerDecision.Message);
        Assert.Equal("KEY", outerText);
        Assert.False(inner);
        Assert.Null(innerText);
        AssertDenied(innerDecision, "inner anchored");
        Assert.True(top);
        Assert.Equal("APP", topText);
    }

    /// <summary>
    ///     Validates the Windows short-name alias of a denied name (issue 38): a written alias is refused with ShortName
    ///     at the lexical gate, and a junction whose target text is the alias of the denied folder is decided on the long
    ///     real path of the folder and is Denied (LinkRefused at Block). Skipped where 8.3 names are disabled on the
    ///     volume.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_Windows_ShortNameAliasOfDeniedName_Refused()
    {
        // Arrange: 'Secret Folder' has the alias SECRET~1 and 'Long Key File.pem' has LONGKE~1.PEM
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short (8.3) names are a Windows rule");
        using var tree = new TestTree();
        tree.Write("docs/Secret Folder/Long Key File.txt", "KEY");
        tree.Write("docs/pub/Long Key File.pem", "PEM");
        Assert.SkipUnless(Directory.Exists(tree.R("docs/SECRET~1")) && File.Exists(tree.R("docs/pub/LONGKE~1.PEM")), "8.3 short names are disabled");
        TestTree.CreateFolderLinkToLink(tree.R("docs/via"), tree.R("docs/SECRET~1"));
        foreach (var mode in DenyModes)
        {
            using var scope = tree.OpenScope(mode, denyPatterns: ["docs/secret folder/**", "**/*.pem"]);
            var label = mode.ToString();

            // Act
            var written = scope.TryReadAllText("docs/SECRET~1/Long Key File.txt", out var writtenText, out var writtenDecision);
            var longName = scope.TryReadAllText("docs/Secret Folder/Long Key File.txt", out _, out var longDecision);
            var viaJunction = scope.TryReadAllText("docs/via/Long Key File.txt", out var viaText, out var viaDecision);

            // Assert
            Assert.False(written || longName || viaJunction, label);
            Assert.Null(writtenText);
            Assert.Null(viaText);
            Assert.Equal(PathFault.ShortName, writtenDecision.Fault);
            AssertDenied(longDecision, label + " long name");
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.Denied, viaDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a link whose target's final name is the Windows short (8.3) alias of a denied name is refused
    ///     with ShortName at Within (the name is text and is never resolved to a real path, so only its shape can be
    ///     judged), LinkRefused at Block, and the target keeps its content. A symbolic link to a file needs a privilege
    ///     on Windows, where the test is skipped without it (a run that requires links fails instead); skipped where 8.3
    ///     names are disabled.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_Windows_ShortNameAliasInLinkTarget_Refused()
    {
        // Arrange: docs/link.dat is a symbolic link to docs/pub/LONGKE~1.PEM, the alias of a denied name
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short (8.3) names are a Windows rule");
        using var tree = new TestTree();
        tree.Write("docs/pub/Long Key File.pem", "PEM");
        Assert.SkipUnless(File.Exists(tree.R("docs/pub/LONGKE~1.PEM")), "8.3 short names are disabled");
        tree.SymbolicLink("docs/link.dat", tree.R("docs/pub/LONGKE~1.PEM"));
        foreach (var mode in DenyModes)
        {
            using var scope = tree.OpenScope(mode, denyPatterns: ["docs/pub/long key file.pem"]);

            // Act
            var viaFile = scope.TryWriteAllText("docs/link.dat", "X", out var viaFileDecision);

            // Assert
            Assert.False(viaFile, mode.ToString());
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.ShortName, viaFileDecision.Fault);
            Assert.Equal("PEM", File.ReadAllText(tree.R("docs/pub/Long Key File.pem")));
        }
    }

    /// <summary>
    ///     Validates that the Windows name forms cannot avoid a pattern: the extended prefix of a denied path is
    ///     Denied (the same entry, decided on its real path), a trailing dot or space is InvalidName, and an alternate
    ///     data stream is AlternateStream, and the content is never read through any of them.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_Windows_ExtendedPrefixTrailingDotSpaceAndStream_CannotAvoidDeny()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "extended-length prefixes, trailing dots, and streams are Windows forms");
        foreach (var mode in DenyModes)
        {
            // Arrange
            using var tree = DenyTree();
            using var scope = tree.OpenScope(mode, denyPatterns: TreeDenyPatterns);
            var label = mode.ToString();
            var cases = new (string Path, PathFault Fault)[]
            {
                (@"\\?\" + tree.R("docs/secrets/key.txt"), PathFault.Denied),
                (@"\\?\" + tree.R("docs/SECRETS/KEY.TXT"), PathFault.Denied),
                ("docs/secrets./key.txt", PathFault.InvalidName),
                ("docs/secrets/key.txt ", PathFault.InvalidName),
                ("docs/secrets/key.txt.", PathFault.InvalidName),
                ("docs/secrets/key.txt::$DATA", PathFault.AlternateStream),
                ("docs/secrets/key.txt:stream", PathFault.AlternateStream),
                ("src/.git:stream", PathFault.AlternateStream),
            };

            // Act / Assert
            foreach (var (path, fault) in cases)
            {
                var read = scope.TryReadAllText(path, out var text, out var decision);
                Assert.False(read, label + " " + path);
                Assert.Null(text);
                Assert.Equal(fault, decision.Fault);
            }

            Assert.Equal("KEY", File.ReadAllText(tree.R("docs/secrets/key.txt")));
        }
    }

    /// <summary>
    ///     Validates the alias rule on a file system that is not local (a scope accepts one only with reduced
    ///     guarantees): a name shaped like a short (8.3) alias is refused with ShortName where an alias could name a
    ///     denied entry, while the same name on a local file system is an ordinary name. Skipped on Windows, where the
    ///     lexical gate refuses every written alias shape first (the Windows rule has its own test).
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_NonLocalFileSystem_AliasShapedName_RefusedAsShortName()
    {
        // Arrange: every folder and file reports a file system that is not local
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows refuses a written alias shape at the lexical gate");
        using var tree = DenyTree();
        tree.Write("docs/ABCDEF~1.TXT", "ALIAS");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapLocality = (_, _) => FileSystemLocality.Network,
        };
        using var nonLocal = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true, denyPatterns: TreeDenyPatterns);
        using var local = tree.OpenScope(LinkMode.Within, denyPatterns: TreeDenyPatterns);

        // Act
        var refused = nonLocal.TryReadAllText("docs/ABCDEF~1.TXT", out var text, out var refusedDecision);
        var written = nonLocal.TryWriteAllText("docs/NEWFIL~1.TXT", "X", out var writtenDecision);
        var plain = nonLocal.TryReadAllText("docs/public.md", out var plainText, out _);
        var ordinary = local.TryReadAllText("docs/ABCDEF~1.TXT", out var ordinaryText, out _);

        // Assert
        Assert.False(refused || written);
        Assert.Null(text);
        Assert.Equal(PathFault.ShortName, refusedDecision.Fault);
        Assert.Equal(PathFault.ShortName, writtenDecision.Fault);
        Assert.False(File.Exists(tree.R("docs/NEWFIL~1.TXT")));
        Assert.True(plain);
        Assert.Equal("PUBLIC", plainText);
        Assert.True(ordinary);
        Assert.Equal("ALIAS", ordinaryText);
    }

    /// <summary>
    ///     Validates the alias rule on a FAT volume mounted under Linux or macOS (issue 38): FAT finds an entry by its short
    ///     (8.3) alias as well as by its long name, and the primitives classify it from its detected type (vfat or msdos
    ///     on Linux, msdos on macOS) as a file system that is not local, never from the path text, so with deny patterns
    ///     an alias such as LONGFI~1.TXT of a denied long name is refused with ShortName where it could reach the denied
    ///     entry (the rule that Windows has), by a read and by every write form, while the denied long name stays Denied
    ///     and the same alias-shaped name on a local file system is an ordinary name. The volume is reported through the
    ///     primitives' locality seam, since a FAT volume cannot be assumed to be mounted. Skipped on Windows, where the
    ///     lexical gate refuses every written alias shape first.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_FatFileSystem_AliasOfDeniedName_RefusedAsShortNameLikeWindows()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows refuses a written alias shape at the lexical gate");
        var fat = new[]
        {
            ("vfat/msdos on Linux", LinuxPrimitives.ClassifyFileSystemType(0x4D44UL)),
            ("msdos on macOS", MacPrimitives.ClassifyFileSystem("msdos", 0x00001000, 0)),
        };
        Assert.All(fat, volume => Assert.NotEqual(FileSystemLocality.Local, volume.Item2));
        foreach (var (label, locality) in fat)
        {
            // Arrange: docs/LongFileName.txt is denied; LONGFI~1.TXT is the alias a FAT volume would also resolve
            using var tree = new TestTree();
            tree.Write("docs/LongFileName.txt", "SECRET");
            tree.Write("docs/public.md", "PUBLIC");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                MapLocality = (_, _) => locality,
            };
            using var fatScope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true, denyPatterns: ["docs/LongFileName.txt"]);
            using var localScope = tree.OpenScope(LinkMode.Within, denyPatterns: ["docs/LongFileName.txt"]);

            // Act
            var alias = fatScope.TryWriteAllText("docs/LONGFI~1.TXT", "X", out var aliasWrite);
            var aliasCreate = fatScope.TryCreateNew("docs/LONGFI~1.TXT", out var stream, out var aliasCreateDecision);
            stream?.Dispose();
            var aliasDelete = fatScope.TryDelete("docs/LONGFI~1.TXT", out var aliasDeleteDecision);
            var aliasMove = fatScope.TryMove("docs/public.md", "docs/LONGFI~1.TXT", overwrite: false, out var aliasMoveDecision);
            var longName = fatScope.TryWriteAllText("docs/LongFileName.txt", "X", out var longDecision);
            var ordinary = fatScope.TryWriteAllText("docs/other.txt", "OTHER", out _);
            var local = localScope.TryWriteAllText("docs/ABCDEF~1.TXT", "LOCAL", out _);

            // Assert
            Assert.False(alias || aliasCreate || aliasDelete || aliasMove, label);
            Assert.Equal(PathFault.ShortName, aliasWrite.Fault);
            Assert.Equal(PathFault.ShortName, aliasCreateDecision.Fault);
            Assert.Equal(PathFault.ShortName, aliasDeleteDecision.Fault);
            Assert.Equal(PathFault.ShortName, aliasMoveDecision.Fault);
            Assert.False(longName, label);
            Assert.Equal(PathFault.Denied, longDecision.Fault);
            Assert.True(ordinary, label);
            Assert.True(local, label);
            Assert.False(File.Exists(tree.R("docs/LONGFI~1.TXT")), label);
            Assert.Equal("SECRET", File.ReadAllText(tree.R("docs/LongFileName.txt")));
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("docs/public.md")));
        }
    }

    /// <summary>
    ///     Validates the name-integrity contract at the system level (the name decided is the name acted on): a name of
    ///     32,779 code units that starts with the name of an existing, denied file is refused with TooLong by every
    ///     operation, never decided on as written and never acted on as the 22-unit name a 16-bit native length would
    ///     wrap it to (which on Windows is the denied file itself: the move, delete, replace, and create all reached it).
    ///     The denied file keeps its content and nothing else is created. The same names are refused by a scope without
    ///     deny patterns, in every link mode, because the truncation does not depend on a deny pattern.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_OverlongNameWithDeniedPrefix_TooLongAndDeniedFileUntouched()
    {
        // Arrange: root/secrets.txt is denied (and, in the scopes without patterns, simply existing)
        var overlong = "secrets.txt" + new string('x', 32768);
        var scopes = new (LinkMode Mode, string[]? Deny)[]
        {
            (LinkMode.Within, ["secrets.txt"]),
            (LinkMode.Block, ["secrets.txt"]),
            (LinkMode.Follow, null),
            (LinkMode.Within, null),
            (LinkMode.Block, null),
        };
        foreach (var (mode, deny) in scopes)
        {
            using var tree = new TestTree();
            tree.Write("secrets.txt", "SECRET");
            tree.Write("public.md", "PUBLIC");
            using var scope = tree.OpenScope(mode, denyPatterns: deny);
            var label = $"{mode} deny={deny is not null}";
            var ran = false;

            // Act
            var decisions = new List<(string Operation, bool Succeeded, PathDecision Decision)>();
            decisions.Add(("write", scope.TryWriteAllText(overlong, "X", out var write), write));
            decisions.Add(("create new", scope.TryCreateNew(overlong, out var created, out var createNew), createNew));
            created?.Dispose();
            decisions.Add(("create or replace", scope.TryCreateOrReplace(overlong, out var replaced, out var replace), replace));
            replaced?.Dispose();
            decisions.Add(("create folder", scope.TryCreateFolder(overlong, out _, out var folder), folder));
            decisions.Add(("delete", scope.TryDelete(overlong, out var delete), delete));
            decisions.Add(("delete if", scope.TryDeleteIf(overlong, _ => ran = true, out _, out var deleteIf), deleteIf));
            decisions.Add(("delete empty folder", scope.TryDeleteEmptyFolder(overlong, out var deleteEmpty), deleteEmpty));
            decisions.Add(("delete tree", scope.TryDeleteTree(overlong, out var deleteTree), deleteTree));
            decisions.Add(("move source", scope.TryMove(overlong, "moved.txt", false, out var moveSource), moveSource));
            decisions.Add(("move destination", scope.TryMove("public.md", overlong, true, out var moveDestination), moveDestination));
            decisions.Add(("move destination replacing the denied name", scope.TryMove("public.md", overlong, false, out var moveNew), moveNew));
            decisions.Add(("open read", scope.TryOpenRead(overlong, out var opened, out var openRead), openRead));
            opened?.Dispose();
            decisions.Add(("read", scope.TryReadAllText(overlong, out _, out var read), read));
            decisions.Add(("exists", scope.TryExists(overlong, out _, out var exists), exists));

            // Assert: each is refused as TooLong, the predicate never ran, and the files are as they were
            Assert.All(decisions, d => Assert.False(d.Succeeded, $"{label} {d.Operation}"));
            Assert.All(decisions, d => Assert.True(d.Decision.Fault == PathFault.TooLong, $"{label} {d.Operation}: {d.Decision.Fault}"));
            Assert.False(ran, label);
            Assert.Equal("SECRET", File.ReadAllText(tree.R("secrets.txt")));
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("public.md")));
            Assert.Equal(["public.md", "secrets.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>
    ///     Validates the documented residual of hard links: they are refused by default (so a hard link into a denied file
    ///     cannot be read under another name), and with AllowHardLinks the caller accepts that another name of a denied
    ///     file is read by that name, because deny decides by name; the denied name itself stays denied. Where the real
    ///     path of a hard-linked file may name any of its links (macOS), the name cannot be told, so the deny step fails
    ///     closed first: the allowed name is then refused with Denied, also under AllowHardLinks (both are refusals; the
    ///     order is the same everywhere, deny before the hard-link rule, G7).
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_HardLinkIntoDeniedFile_RefusedByDefault()
    {
        // Arrange: docs/alias.txt is a second name of the denied docs/secrets/key.txt
        using var tree = DenyTree();
        tree.HardLink("docs/alias.txt", tree.R("docs/secrets/key.txt"));
        using var plain = tree.OpenScope(LinkMode.Within, denyPatterns: TreeDenyPatterns);
        using var allowing = tree.OpenScope(LinkMode.Within, allowHardLinks: true, denyPatterns: TreeDenyPatterns);

        // Act
        var byDefault = plain.TryReadAllText("docs/alias.txt", out var defaultText, out var defaultDecision);
        var allowedRead = allowing.TryReadAllText("docs/alias.txt", out var allowedText, out _);
        var denied = allowing.TryReadAllText("docs/secrets/key.txt", out _, out var deniedDecision);

        // Assert: the real path of a hard-linked file is unambiguous on Windows and Linux (the name that opened it), so
        // the allowed name is judged by itself; on macOS it may name any link, so deny fails closed before the hard-link rule
        var ambiguous = FileSystemPrimitives.ForCurrentPlatform().HardLinkPathsAmbiguous;
        Assert.False(byDefault);
        Assert.Null(defaultText);
        Assert.Equal(ambiguous ? PathFault.Denied : PathFault.HardLinkRefused, defaultDecision.Fault);
        Assert.Equal(!ambiguous, allowedRead);
        Assert.Equal(ambiguous ? null : "KEY", allowedText);
        Assert.False(denied);
        AssertDenied(deniedDecision, "denied name");
    }

    /// <summary>
    ///     Validates that a scope without deny patterns behaves as before: the same operations that a pattern refuses
    ///     are allowed, in every link mode, so the default path is untouched.
    /// </summary>
    [Fact]
    public void FileScope_DenyPatterns_NoPatterns_BehaviorUnchanged()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = DenyTree();
            using var scope = tree.OpenScope(mode);
            var label = mode.ToString();

            // Act
            var read = scope.ReadAllText("docs/secrets/key.txt");
            var listing = scope.List("docs");
            scope.WriteAllText("docs/secrets/new.txt", "NEW");
            scope.Move("docs/secrets/new.txt", "docs/moved.txt");
            scope.DeleteTree("docs/secrets");

            // Assert
            Assert.Equal("KEY", read);
            Assert.Equal(["public.md", "secrets"], listing.Select(entry => entry.Name));
            Assert.Empty(listing.Diagnostics);
            Assert.Equal("NEW", File.ReadAllText(tree.R("docs/moved.txt")));
            Assert.False(Directory.Exists(tree.R("docs/secrets")), label);
        }
    }
}
