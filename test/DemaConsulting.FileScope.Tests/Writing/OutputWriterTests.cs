using System.Runtime.Versioning;

namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Unit tests of the OutputWriter unit: atomic replacement, exclusive creation, and single deletion relative to the
///     verified folder, over real folders in every link mode, with deterministic race injection.
/// </summary>
public class OutputWriterTests
{
    /// <summary>
    ///     Validates that an output is written new, then replaced whole, in every link mode, and that no temporary file is
    ///     left behind.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_NewThenExisting_ReplacedWholeWithoutTemporaries()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            using var scope = tree.Open(mode);

            // Act
            var first = scope.Writer.WriteFile("out/report.txt", "FIRST-LONGER-CONTENT"u8, refuseReduced: false);
            var second = scope.Writer.WriteFile("out/report.txt", "SECOND"u8, refuseReduced: false);

            // Assert
            Assert.True(first.IsAllowed, mode.ToString());
            Assert.True(second.IsAllowed, mode.ToString());
            Assert.False(second.ReducedGuarantees);
            Assert.Equal("SECOND", File.ReadAllText(tree.R("out/report.txt")));
            Assert.Equal(["report.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
        }
    }

    /// <summary>
    ///     Validates that a hard-linked destination is decided per level and never written through: the follow mode
    ///     replaces the name; the within and block modes refuse it with HardLinkRefused unless the scope allows hard
    ///     links, in which case (in every mode) the name is replaced, so the outside file, the other name, keeps its
    ///     content and stays a regular file with its own name.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_HardLinkAtDestination_PerModeAndAllowHardLinks()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: root/hl.txt is a second name of outside/secret.txt
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                using var scope = tree.Open(mode, allowHardLinks: allow);

                // Act
                var decision = scope.Writer.WriteFile("hl.txt", "NEW"u8, refuseReduced: false);

                // Assert
                var label = $"{mode}/allow={allow}";
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
                if (mode == LinkMode.Follow || allow)
                {
                    Assert.True(decision.IsAllowed, label);
                    Assert.Equal("NEW", File.ReadAllText(tree.R("hl.txt")));
                }
                else
                {
                    Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
                    Assert.Equal(TestTree.Secret, File.ReadAllText(tree.R("hl.txt")));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a symbolic link to an outside file at the destination is decided per level: the follow mode
    ///     replaces the name by a regular file (the outside file is never written); the block mode refuses it naming the
    ///     link as written; the within mode refuses it because its target is under no root. In every case the outside
    ///     files keep their content.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_SymbolicLinkToOutsideAtDestination_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/sl.txt is a symbolic link to outside/secret.txt
            using var tree = new TestTree();
            tree.SymbolicLink("sl.txt", tree.O("secret.txt"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var decision = scope.Writer.WriteFile("sl.txt", "NEW"u8, refuseReduced: false);

            // Assert
            Assert.Equal(before, tree.OutsideSnapshot());
            if (mode == LinkMode.Follow)
            {
                Assert.True(decision.IsAllowed);
                Assert.Null(new FileInfo(tree.R("sl.txt")).LinkTarget);
                Assert.Equal("NEW", File.ReadAllText(tree.R("sl.txt")));
            }
            else
            {
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, decision.Fault);
                Assert.Equal(mode == LinkMode.Block ? "sl.txt" : null, decision.LinkPath);
                Assert.NotNull(new FileInfo(tree.R("sl.txt")).LinkTarget);
            }

            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
        }
    }

    /// <summary>
    ///     Validates that a symbolic link to a file inside the root at the destination is decided per level: the follow
    ///     mode replaces the link name (the target keeps its content); the block mode refuses it; the within mode
    ///     replaces the target atomically and the link stays.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_SymbolicLinkToInsideAtDestination_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/latest.txt is a symbolic link to root/real/v1.txt
            using var tree = new TestTree();
            tree.Write("real/v1.txt", "V1");
            tree.SymbolicLink("latest.txt", tree.R("real/v1.txt"));
            using var scope = tree.Open(mode);

            // Act
            var decision = scope.Writer.WriteFile("latest.txt", "V2"u8, refuseReduced: false);

            // Assert
            switch (mode)
            {
                case LinkMode.Follow:
                    Assert.True(decision.IsAllowed);
                    Assert.Null(new FileInfo(tree.R("latest.txt")).LinkTarget);
                    Assert.Equal("V2", File.ReadAllText(tree.R("latest.txt")));
                    Assert.Equal("V1", File.ReadAllText(tree.R("real/v1.txt")));
                    break;
                case LinkMode.Within:
                    Assert.True(decision.IsAllowed);
                    Assert.NotNull(new FileInfo(tree.R("latest.txt")).LinkTarget);
                    Assert.Equal("V2", File.ReadAllText(tree.R("real/v1.txt")));
                    Assert.Equal("V2", File.ReadAllText(tree.R("latest.txt")));
                    break;
                default:
                    Assert.Equal(PathFault.LinkRefused, decision.Fault);
                    Assert.Equal("latest.txt", decision.LinkPath);
                    Assert.Equal("V1", File.ReadAllText(tree.R("real/v1.txt")));
                    Assert.NotNull(new FileInfo(tree.R("latest.txt")).LinkTarget);
                    break;
            }

            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that a link to a folder (a junction on Windows, a symbolic link elsewhere; no privilege needed) at
    ///     the destination is decided per level: the follow mode replaces the link name; the block mode refuses it naming
    ///     the link; the within mode refuses it as not a regular file when it names a folder under the root and as
    ///     outside the roots when it names the outside folder; the folders and their files keep their content.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_FolderLinkAtDestination_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/in is a link to root/real, root/out a link to the outside folder
            using var tree = new TestTree();
            tree.Write("real/keep.txt", "KEEP");
            tree.FolderLink("in", tree.R("real"));
            tree.FolderLink("out", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var inside = scope.Writer.WriteFile("in", "NEW"u8, refuseReduced: false);
            var outside = scope.Writer.WriteFile("out", "NEW"u8, refuseReduced: false);

            // Assert
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
            switch (mode)
            {
                case LinkMode.Follow:
                    Assert.True(inside.IsAllowed);
                    Assert.True(outside.IsAllowed);
                    Assert.Equal("NEW", File.ReadAllText(tree.R("in")));
                    break;
                case LinkMode.Within:
                    Assert.Equal(PathFault.NotRegularFile, inside.Fault);
                    Assert.Equal(PathFault.OutsideRoots, outside.Fault);
                    Assert.True(Directory.Exists(tree.R("in")));
                    break;
                default:
                    Assert.Equal(PathFault.LinkRefused, inside.Fault);
                    Assert.Equal("in", inside.LinkPath);
                    Assert.Equal(PathFault.LinkRefused, outside.Fault);
                    Assert.True(Directory.Exists(tree.R("in")));
                    break;
            }

            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that a link whose target the walk reaches only through a chain of links, a relative link with '..',
    ///     and an absolute link is resolved from held handles at Within (the target is replaced and every link stays),
    ///     and that a chain that loops is refused with LinkRefused and changes nothing.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_LinkChainRelativeAndLoop_ResolvedFromHeldHandlesOrRefused()
    {
        // Arrange: a -> b -> c -> real/t.txt (absolute), sub/up -> ../real/t.txt (relative with ..), x <-> y loop
        using var tree = new TestTree();
        tree.Write("real/t.txt", "OLD");
        tree.Folder("sub");
        tree.SymbolicLink("c", tree.R("real/t.txt"));
        tree.SymbolicLink("b", tree.R("c"));
        tree.SymbolicLink("a", tree.R("b"));
        tree.SymbolicLink("sub/up", "../real/t.txt");
        tree.SymbolicLink("x", tree.R("y"));
        tree.SymbolicLink("y", tree.R("x"));
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var chain = scope.Writer.WriteFile("a", "VIA-CHAIN"u8, refuseReduced: false);
        var chainRead = File.ReadAllText(tree.R("real/t.txt"));
        var relative = scope.Writer.WriteFile("sub/up", "VIA-RELATIVE"u8, refuseReduced: false);
        var loop = scope.Writer.WriteFile("x", "LOOP"u8, refuseReduced: false);

        // Assert
        Assert.True(chain.IsAllowed);
        Assert.Equal("VIA-CHAIN", chainRead);
        Assert.True(relative.IsAllowed);
        Assert.Equal("VIA-RELATIVE", File.ReadAllText(tree.R("real/t.txt")));
        Assert.All(new[] { "a", "b", "c", "sub/up", "x", "y" }, name => Assert.NotNull(new FileInfo(tree.R(name)).LinkTarget));
        Assert.Equal(PathFault.LinkRefused, loop.Fault);
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    ///     Validates that a dangling link at Within creates its target when the target's folder exists (the link stays),
    ///     and that a dangling link whose folder is missing is refused with NotFound and creates no folder from the
    ///     link's text.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_DanglingLink_TargetCreatedOrRefusedWithoutFolders()
    {
        // Arrange: ok -> real/new.txt (real exists), gone -> missing/deeper/new.txt (missing does not)
        using var tree = new TestTree();
        tree.Folder("real");
        tree.SymbolicLink("ok", tree.R("real/new.txt"));
        tree.SymbolicLink("gone", tree.R("missing/deeper/new.txt"));
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var created = scope.Writer.WriteFile("ok", "CREATED"u8, refuseReduced: false);
        var refused = scope.Writer.WriteFile("gone", "NOPE"u8, refuseReduced: false);

        // Assert
        Assert.True(created.IsAllowed);
        Assert.Equal("CREATED", File.ReadAllText(tree.R("real/new.txt")));
        Assert.NotNull(new FileInfo(tree.R("ok")).LinkTarget);
        Assert.Equal(PathFault.NotFound, refused.Fault);
        Assert.False(Directory.Exists(tree.R("missing")));
    }

    /// <summary>
    ///     Validates that a link at Within whose target is the file of a file root is refused with Denied (a file root
    ///     is read-only), and that a link to a file under a folder root of the same scope is written.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_LinkToFileRoot_DeniedNothingChanged()
    {
        // Arrange: roots are the tree's root folder and the outside file; root/via -> that outside file
        using var tree = new TestTree();
        tree.SymbolicLink("via", tree.O("secret.txt"));
        var before = tree.OutsideSnapshot();
        using var scope = tree.OpenRoots(LinkMode.Within, [tree.Root, tree.O("secret.txt")]);

        // Act
        var decision = scope.Writer.WriteFile("via", "NEW"u8, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.NotNull(new FileInfo(tree.R("via")).LinkTarget);
    }

    /// <summary>
    ///     Validates that a write through a link at Within keeps the permission bits of the target, not of the link, and
    ///     leaves the link as it was, and that the temporary file is created in the target's folder (Linux and macOS).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OutputWriter_WriteFile_ThroughLink_TargetPermissionsKeptTemporaryInTargetFolder()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange: root/links/latest -> root/real/v1.txt with mode 0640
        using var tree = new TestTree();
        tree.Write("real/v1.txt", "V1");
        tree.SymbolicLink("links/latest", tree.R("real/v1.txt"));
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(tree.R("real/v1.txt"), mode);
        var temporaries = new List<string>();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, name) =>
            {
                if (operation == PrimitiveOperation.FlushFile && name is not null)
                {
                    temporaries.Add(name);
                }
            },
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var decision = scope.Writer.WriteFile("links/latest", "V2"u8, refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal("V2", File.ReadAllText(tree.R("real/v1.txt")));
        Assert.Equal(mode, File.GetUnixFileMode(tree.R("real/v1.txt")));
        Assert.NotNull(new FileInfo(tree.R("links/latest")).LinkTarget);
        Assert.Equal([tree.R("real")], temporaries.Select(Path.GetDirectoryName));
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    ///     Validates that a link at Within to a hard-linked target is refused unless the scope allows hard links, and
    ///     with it the target's name is replaced (copy on write) while the other name keeps the old content and the link
    ///     stays.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_LinkToHardLinkedTarget_RefusedUnlessAllowedThenNameReplaced()
    {
        foreach (var allow in new[] { false, true })
        {
            // Arrange: root/via -> root/real.txt, which has a second name root/other.txt
            using var tree = new TestTree();
            tree.Write("real.txt", "OLD");
            tree.HardLink("other.txt", tree.R("real.txt"));
            tree.SymbolicLink("via", tree.R("real.txt"));
            using var scope = tree.Open(LinkMode.Within, allowHardLinks: allow);

            // Act
            var decision = scope.Writer.WriteFile("via", "NEW"u8, refuseReduced: false);

            // Assert
            Assert.Equal(allow, decision.IsAllowed);
            Assert.Equal(allow ? "NEW" : "OLD", File.ReadAllText(tree.R("real.txt")));
            Assert.Equal("OLD", File.ReadAllText(tree.R("other.txt")));
            Assert.NotNull(new FileInfo(tree.R("via")).LinkTarget);
            if (!allow)
            {
                Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
            }
        }
    }

    /// <summary>
    ///     Validates that an exclusive creation never follows a link: any entry at the name, a link included (dangling
    ///     or not), is refused with Exists in every mode, and nothing is created or changed.
    /// </summary>
    [Fact]
    public void OutputWriter_CreateNew_LinkAtName_ExistsInEveryMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/link is a link to a folder inside, root/dangling a link to a missing file
            using var tree = new TestTree();
            tree.Folder("real");
            tree.FolderLink("link", tree.R("real"));
            tree.SymbolicLink("dangling", tree.R("real/new.txt"));
            using var scope = tree.Open(mode);

            // Act
            var (stream, decision) = scope.Writer.CreateNew("link", refuseReduced: false);
            var (danglingStream, danglingDecision) = scope.Writer.CreateNew("dangling", refuseReduced: false);

            // Assert
            Assert.Null(stream);
            Assert.Null(danglingStream);
            Assert.Equal(PathFault.Exists, decision.Fault);
            Assert.Equal(PathFault.Exists, danglingDecision.Fault);
            Assert.False(File.Exists(tree.R("real/new.txt")));
        }
    }

    /// <summary>
    ///     Validates that an exclusive creation never follows anything and refuses every kind of existing entry with
    ///     Exists in every mode: a link to a folder, a dangling link to a folder, and a hard-linked file, whatever the
    ///     option that allows hard links says. Needs no privilege on Windows (junctions and hard links).
    /// </summary>
    [Fact]
    public void OutputWriter_CreateNew_FolderLinkDanglingFolderLinkAndHardLink_ExistsInEveryMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: root/link and root/dangling are folder links (the second after its folder was removed)
                using var tree = new TestTree();
                tree.Folder("real");
                tree.FolderLink("link", tree.R("real"));
                Directory.CreateDirectory(tree.R("gone"));
                tree.FolderLink("dangling", tree.R("gone"));
                Directory.Delete(tree.R("gone"));
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                using var scope = tree.Open(mode, allowHardLinks: allow);

                // Act
                var decisions = new[] { "link", "dangling", "hl.txt" }
                    .Select(name => scope.Writer.CreateNew(name, refuseReduced: false))
                    .ToList();

                // Assert
                Assert.All(decisions, result =>
                {
                    Assert.Null(result.Stream);
                    Assert.Equal(PathFault.Exists, result.Decision.Fault);
                });
                Assert.False(Directory.Exists(tree.R("gone")));
                Assert.Empty(Directory.GetFileSystemEntries(tree.R("real")));
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates the order in which a write and an exclusive creation report several faults: the first fault met on
    ///     the walk, then the final-name rule (a hard-linked name), then the operation's own check (Exists); a folder link
    ///     on the way is reported before a hard-linked or existing name beyond it, and the follow mode, which has no such
    ///     rules, writes through the folder link on the way.
    /// </summary>
    [Fact]
    public void OutputWriter_Write_SeveralFaults_WalkThenFinalNameThenOperation()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/esc is a link to the outside folder, whose secret.txt is also the hard-linked root/hl.txt
            using var tree = new TestTree();
            tree.FolderLink("esc", tree.Outside);
            tree.HardLink("hl.txt", tree.O("secret.txt"));
            tree.Write("existing.txt");
            using var scope = tree.Open(mode);

            // Act
            var overHardLink = scope.Writer.WriteFile("esc/secret.txt", "X"u8, refuseReduced: false);
            var hardLinked = scope.Writer.WriteFile("hl.txt", "X"u8, refuseReduced: false);
            var (createdThroughWalk, createThroughWalk) = scope.Writer.CreateNew("esc/secret.txt", refuseReduced: false);
            var (createdExisting, createExisting) = scope.Writer.CreateNew("existing.txt", refuseReduced: false);

            // Assert
            var (walk, name) = mode switch
            {
                LinkMode.Within => (PathFault.OutsideRoots, PathFault.HardLinkRefused),
                LinkMode.Block => (PathFault.LinkRefused, PathFault.HardLinkRefused),
                _ => (PathFault.None, PathFault.None),
            };
            Assert.Equal(walk, overHardLink.Fault);
            Assert.Equal(name, hardLinked.Fault);
            Assert.Equal(mode == LinkMode.Follow ? PathFault.Exists : walk, createThroughWalk.Fault);
            Assert.Equal(PathFault.Exists, createExisting.Fault);
            Assert.Null(createdExisting);
            Assert.Null(createdThroughWalk);
        }
    }

    /// <summary>
    ///     Validates that a folder at the destination is refused as not a regular file and kept.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_FolderAtDestination_RefusedNotRegularFile()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("d/inner.txt");
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var decision = scope.Writer.WriteFile("d", "NEW"u8, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.NotRegularFile, decision.Fault);
        Assert.True(File.Exists(tree.R("d/inner.txt")));
    }

    /// <summary>
    ///     Validates that replacing a file keeps its permissions on Linux and macOS.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_ExistingFile_PermissionsKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange: an existing file with mode 0640
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var scope = tree.Open(LinkMode.Block);
        var primitives = scope.Roots.Primitives;
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        using (var root = primitives.OpenRoot(tree.Root))
        using (var file = primitives.OpenChild(root, "f.txt", OpenIntent.Facts).Handle!)
        {
            primitives.SetPermissions(file, mode);
        }

        // Act
        var decision = scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false);
        UnixFileMode? after;
        using (var root = primitives.OpenRoot(tree.Root))
        using (var file = primitives.OpenChild(root, "f.txt", OpenIntent.Facts).Handle!)
        {
            after = primitives.GetPermissions(file);
        }

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(mode, after);
    }

    /// <summary>
    ///     Validates that replacing a file the process cannot read (mode 0200 or 0000) keeps its permissions and is
    ///     confirmed as written, instead of being treated as a new name and given default permissions (Linux and macOS,
    ///     as a user without the capability to bypass permissions).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OutputWriter_WriteFile_UnreadableDestination_PermissionsKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        foreach (var mode in new[] { UnixFileMode.UserWrite, UnixFileMode.None })
        {
            // Arrange: an existing file that its owner may not read
            using var tree = new TestTree();
            tree.Write("f.txt", "OLD");
            File.SetUnixFileMode(tree.R("f.txt"), mode);
            using var scope = tree.Open(LinkMode.Block);

            // Act
            var decision = scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false);
            var after = File.GetUnixFileMode(tree.R("f.txt"));
            File.SetUnixFileMode(tree.R("f.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite);

            // Assert: allowed and confirmed (not Changed), the mode kept, and the new content written
            Assert.True(decision.IsAllowed, $"{mode}: {decision.Fault}");
            Assert.Equal(mode, after);
            Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
            Assert.Equal(["f.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
        }
    }

    /// <summary>
    ///     Validates that a destination whose open for reading the operating system denies (as an access-control list or
    ///     a mandatory access policy may, even to its owner) keeps its permissions, because the destination is inspected
    ///     from its name's metadata, never by opening it (Linux and macOS).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OutputWriter_WriteFile_DestinationOpenDenied_PermissionsStillKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange: an existing file with mode 0604, which no umask gives a new file; opening it is denied
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead;
        File.SetUnixFileMode(tree.R("f.txt"), mode);
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapOpenChild = DenyOpen("f.txt"),
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var decision = scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.Equal(mode, File.GetUnixFileMode(tree.R("f.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
    }

    /// <summary>
    ///     Validates that the setuid, setgid, and sticky bits of a replaced file are cleared before its permission bits
    ///     are applied to the new file, whatever the platform lets a test set, by reporting mode 07755 for the
    ///     destination and recording the bits applied (every operating system; Windows applies none).
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_SpecialBitsReported_ClearedBeforeApplied()
    {
        // Arrange: an existing file whose metadata reports mode 07755
        const UnixFileMode kept =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        const UnixFileMode reported = kept | UnixFileMode.SetUser | UnixFileMode.SetGroup | UnixFileMode.StickyBit;
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapStatChild = (name, metadata) =>
                name == "f.txt" && metadata is { Kind: EntryKind.File } ? metadata with { Permissions = reported } : metadata,
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var decision = scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false);

        // Assert: only the ordinary bits (0755) are applied to the new file
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.Equal([kept], primitives.PermissionsSet);
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
        Assert.Equal(["f.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that replacing a real setuid (04755) or setgid (02755) file gives the new file mode 0755, so new
    ///     content never runs with the replaced file's owner or group (Linux and macOS; a case is skipped where the
    ///     platform does not let a non-root user set the bit on its own file, detected by reading the mode back).
    /// </summary>
    /// <param name="octal">The destination's mode in octal.</param>
    [Theory]
    [InlineData("4755")]
    [InlineData("2755")]
    [UnsupportedOSPlatform("windows")]
    public void OutputWriter_WriteFile_SetIdDestination_SpecialBitsCleared(string octal)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange: an existing file with the set-ID mode, read back to prove the platform kept the bit
        var mode = (UnixFileMode)Convert.ToInt32(octal, 8);
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        UnixFileMode? applied;
        try
        {
            File.SetUnixFileMode(tree.R("f.txt"), mode);
            applied = File.GetUnixFileMode(tree.R("f.txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            applied = null;
        }

        Assert.SkipWhen(applied != mode, $"this platform does not let a non-root user set mode {octal} on its own file");
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var decision = scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false);

        // Assert: the ordinary bits are kept and the set-ID bit is cleared
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute,
            File.GetUnixFileMode(tree.R("f.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
    }

    /// <summary>
    ///     Validates that when the operating system denies reading the metadata of the destination (and opening it), the
    ///     write fails with an access denial naming the path as written, and nothing is created or replaced: an existing
    ///     file is never treated as a new name that would receive default permissions.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_DestinationMetadataDenied_ThrowsNothingReplaced()
    {
        // Arrange: an existing file whose open and metadata are both denied
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapOpenChild = DenyOpen("f.txt"),
            Before = (operation, name) =>
            {
                if (operation == PrimitiveOperation.StatChild && name == "f.txt")
                {
                    throw new UnauthorizedAccessException("metadata denied");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var error = Assert.Throws<UnauthorizedAccessException>(() => scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false));

        // Assert
        Assert.Contains("'f.txt'", error.Message, StringComparison.Ordinal);
        Assert.Equal("OLD", File.ReadAllText(tree.R("f.txt")));
        Assert.Equal(["f.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Builds an open-child mapping that reports a name as denied by the operating system, closing any handle the
    ///     real primitives opened for it.
    /// </summary>
    /// <param name="denied">The name to deny.</param>
    /// <returns>The mapping.</returns>
    private static Func<string, ChildResult, ChildResult> DenyOpen(string denied) => (name, result) =>
    {
        if (name != denied)
        {
            return result;
        }

        result.Handle?.Dispose();
        return new ChildResult(null, ChildStatus.AccessDenied);
    };

    /// <summary>
    ///     Validates that a failure after the temporary file was created (here at the replacement) removes the temporary
    ///     file, keeps the destination unchanged, and lets the failure propagate.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_ReplaceFails_TemporaryRemovedDestinationKept()
    {
        // Arrange: the replacement fails
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, _) =>
            {
                if (operation == PrimitiveOperation.ReplaceName)
                {
                    throw new IOException("injected failure");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var error = Assert.Throws<IOException>(() => scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false));

        // Assert
        Assert.Equal("injected failure", error.Message);
        Assert.Equal("OLD", File.ReadAllText(tree.R("f.txt")));
        Assert.Equal(["f.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a temporary name replaced by another entry before the rename (a writer of the same folder) leaves
    ///     a destination that is not the written file, which is refused as changed where names are renamed by name, and that
    ///     Windows, which renames the open handle and pins the temporary name, writes the file (deterministic race
    ///     injection).
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_TemporarySwappedBeforeReplace_RefusedChangedOrPinned()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: just before the replacement, the temporary name is removed and re-created as another file
            using var tree = new TestTree();
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(
                platform is ManagedPrimitives,
                "the name-based fallback cannot confirm a replacement (OutputWriter_WriteFile_NameBasedFallback_WrittenAndReducedWhenContained)");
            var primitives = new FaultInjectingPrimitives(platform);
            var swapped = false;
            primitives.Before = (operation, _) =>
            {
                if (operation != PrimitiveOperation.ReplaceName)
                {
                    return;
                }

                var temporary = Directory.GetFiles(tree.Root, ".fs-*.tmp").Single();
                try
                {
                    File.Delete(temporary);
                    File.WriteAllText(temporary, "PLANTED");
                    swapped = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Windows pins the open temporary file: the swap cannot happen
                }
            };
            using var scope = tree.Open(mode, primitives);

            // Act
            var decision = scope.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false);

            // Assert
            Assert.Equal(!platform.OpenedNamesPinned, swapped);
            if (swapped)
            {
                Assert.Equal(PathFault.Changed, decision.Fault);
            }
            else
            {
                Assert.True(decision.IsAllowed, mode.ToString());
                Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
            }
        }
    }

    /// <summary>
    ///     Validates that the name-based fallback, injected on every operating system, writes a new output with missing
    ///     folders and replaces an existing one without a post-rename confirmation, reports each write as allowed
    ///     (reduced in the contained modes, whose folders it reaches by name), and leaves no temporary file behind.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_NameBasedFallback_WrittenAndReducedWhenContained()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("x.txt", "OLD");
            using var scope = tree.Open(mode, ManagedPrimitives.Instance);

            // Act
            var created = scope.Writer.WriteFile("out/a/report.txt", "NEW"u8, refuseReduced: false);
            var replaced = scope.Writer.WriteFile("x.txt", "SHORT"u8, refuseReduced: false);

            // Assert
            var contained = mode != LinkMode.Follow;
            Assert.True(created.IsAllowed, mode.ToString());
            Assert.True(replaced.IsAllowed, mode.ToString());
            Assert.Equal(contained, created.ReducedGuarantees);
            Assert.Equal(contained, replaced.ReducedGuarantees);
            Assert.Equal("NEW", File.ReadAllText(tree.R("out/a/report.txt")));
            Assert.Equal("SHORT", File.ReadAllText(tree.R("x.txt")));
            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that the name-based fallback, injected on every operating system, creates a file exclusively with its
    ///     missing folder and deletes it, reporting both as allowed (reduced in the contained modes).
    /// </summary>
    [Fact]
    public void OutputWriter_CreateNewAndDelete_NameBasedFallback_AllowedAndReducedWhenContained()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            using var scope = tree.Open(mode, ManagedPrimitives.Instance);

            // Act
            var (stream, created) = scope.Writer.CreateNew("c/n.txt", refuseReduced: false);
            using (stream)
            {
                stream?.Write("C"u8);
            }

            var content = File.ReadAllText(tree.R("c/n.txt"));
            var deleted = scope.Writer.Delete("c/n.txt", refuseReduced: false);

            // Assert
            var contained = mode != LinkMode.Follow;
            Assert.True(created.IsAllowed, mode.ToString());
            Assert.True(deleted.IsAllowed, mode.ToString());
            Assert.Equal(contained, created.ReducedGuarantees);
            Assert.Equal(contained, deleted.ReducedGuarantees);
            Assert.Equal("C", content);
            Assert.False(File.Exists(tree.R("c/n.txt")));
        }
    }

    /// <summary>
    ///     Validates that the destination folder replaced by a link to the outside after it was reached never redirects the
    ///     write: the temporary file is created in the folder that was verified, and nothing is written outside
    ///     (deterministic race injection).
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_FolderSwappedAfterReach_NeverWritesOutside()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: just before the temporary file is created, root/a is moved away and replaced by a link
            using var tree = new TestTree();
            tree.Write("a/keep.txt");
            var before = tree.OutsideSnapshot();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var fired = false;
            primitives.Before = (operation, _) =>
            {
                if (operation != PrimitiveOperation.CreateFile || fired)
                {
                    return;
                }

                fired = true;
                try
                {
                    Directory.Move(tree.R("a"), tree.R("moved"));
                    tree.FolderLink("a", tree.Outside);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Windows pins the held folder: the swap cannot happen
                }
            };
            using var scope = tree.Open(mode, primitives);

            // Act
            var decision = scope.Writer.WriteFile("a/f.txt", "NEW"u8, refuseReduced: false);

            // Assert: the write lands in the verified folder, wherever it now is, and never outside
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.True(File.Exists(tree.R("a/f.txt")) || File.Exists(tree.R("moved/f.txt")), mode.ToString());
            Assert.False(File.Exists(tree.O("f.txt")) && File.ReadAllText(tree.O("f.txt")) == "NEW");
        }
    }

    /// <summary>
    ///     Validates exclusive creation: a new name is created and written through the returned stream; an existing file or
    ///     a link at the name is refused with Exists and never followed.
    /// </summary>
    [Fact]
    public void OutputWriter_CreateNew_NewExistingAndLink_CreatedOrExists()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var (stream, created) = scope.Writer.CreateNew("sub/new.txt", refuseReduced: false);
            using (stream)
            {
                stream?.Write("NEW"u8);
            }

            var (existingStream, existing) = scope.Writer.CreateNew("f.txt", refuseReduced: false);
            var (linkStream, link) = scope.Writer.CreateNew("link", refuseReduced: false);

            // Assert
            Assert.True(created.IsAllowed, mode.ToString());
            Assert.Equal("NEW", File.ReadAllText(tree.R("sub/new.txt")));
            Assert.Null(existingStream);
            Assert.Equal(PathFault.Exists, existing.Fault);
            Assert.Null(linkStream);
            Assert.Equal(PathFault.Exists, link.Fault);
            Assert.Equal(TestTree.Inside, File.ReadAllText(tree.R("f.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates deletion of one entry: a file is removed in every link mode; a link to the outside is removed as the
    ///     link with its target kept in the within and follow modes, and refused with LinkRefused, naming it, with the link
    ///     and its target kept, in the block mode; a folder is refused as not a regular file, and a missing entry is
    ///     NotFound.
    /// </summary>
    [Fact]
    public void OutputWriter_Delete_FileLinkFolderMissing_LinkRemovedOnlyWhereTheModeAllowsLinks()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.Write("d/inner.txt");
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var file = scope.Writer.Delete("f.txt", refuseReduced: false);
            var link = scope.Writer.Delete("link", refuseReduced: false);
            var folder = scope.Writer.Delete("d", refuseReduced: false);
            var missing = scope.Writer.Delete("missing/f.txt", refuseReduced: false);

            // Assert
            Assert.True(file.IsAllowed, mode.ToString());
            Assert.Equal(mode != LinkMode.Block, link.IsAllowed);
            Assert.Equal(mode == LinkMode.Block, Directory.Exists(tree.R("link")));
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.None, link.Fault);
            Assert.Equal(mode == LinkMode.Block ? "link" : null, link.LinkPath);
            Assert.Equal(PathFault.NotRegularFile, folder.Fault);
            Assert.Equal(PathFault.NotFound, missing.Fault);
            Assert.False(File.Exists(tree.R("f.txt")));
            Assert.True(File.Exists(tree.R("d/inner.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the hard-link rule of a deletion (G2): a hard-linked name is refused with HardLinkRefused, keeping
    ///     both names, in the contained modes unless hard links are allowed, and then only that name is removed while the
    ///     other name keeps the content; the follow mode makes no such decision.
    /// </summary>
    [Fact]
    public void OutputWriter_Delete_HardLinkedName_RefusedUnlessAllowedOrFollow()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: root/hl.txt is a second name of an outside file
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                using var scope = tree.Open(mode, allowHardLinks: allow);

                // Act
                var deleted = scope.Writer.Delete("hl.txt", refuseReduced: false);

                // Assert
                var label = $"{mode}/allow={allow}";
                if (mode == LinkMode.Follow || allow)
                {
                    Assert.True(deleted.IsAllowed, label);
                    Assert.False(File.Exists(tree.R("hl.txt")), label);
                }
                else
                {
                    Assert.Equal(PathFault.HardLinkRefused, deleted.Fault);
                    Assert.True(File.Exists(tree.R("hl.txt")), label);
                }

                Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
            }
        }
    }

    /// <summary>
    ///     Validates the order of the faults of a deletion (decision C14, G7): the walk first (a link on the way is the
    ///     fault, whatever the name is), then a missing name and a folder, then the name rules; and that no decision on the
    ///     name removes anything.
    /// </summary>
    [Fact]
    public void OutputWriter_Delete_FaultOrder_WalkThenMissingAndFolderThenNameRules()
    {
        // Arrange: a link on the way holding a hard-linked name, a folder link, a folder, and a hard-linked name
        using var tree = new TestTree();
        tree.Write("real/hl.txt");
        tree.HardLink("real/second.txt", tree.R("real/hl.txt"));
        tree.FolderLink("way", tree.R("real"));
        tree.FolderLink("folder-link", tree.Outside);
        tree.Folder("d");
        using var block = tree.Open(LinkMode.Block);

        // Act
        var onTheWay = block.Writer.Delete("way/hl.txt", refuseReduced: false);
        var missing = block.Writer.Delete("real/missing.txt", refuseReduced: false);
        var folder = block.Writer.Delete("d", refuseReduced: false);
        var linkAtName = block.Writer.Delete("folder-link", refuseReduced: false);
        var hardLinked = block.Writer.Delete("real/hl.txt", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.LinkRefused, onTheWay.Fault);
        Assert.Equal("way", onTheWay.LinkPath);
        Assert.Equal(PathFault.NotFound, missing.Fault);
        Assert.Equal(PathFault.NotRegularFile, folder.Fault);
        Assert.Equal(PathFault.LinkRefused, linkAtName.Fault);
        Assert.Equal("folder-link", linkAtName.LinkPath);
        Assert.Equal(PathFault.HardLinkRefused, hardLinked.Fault);
        Assert.True(File.Exists(tree.R("real/hl.txt")));
        Assert.True(File.Exists(tree.R("real/second.txt")));
        Assert.True(Directory.Exists(tree.R("folder-link")));
    }

    /// <summary>
    ///     Validates creating one folder in every link mode: missing folders are created with the missing parents (the
    ///     result says created), a folder that exists is a success that creates nothing, a file at the name is Exists, a
    ///     file on the way is NotFound, and a root spelled directly is a success that creates nothing.
    /// </summary>
    [Fact]
    public void OutputWriter_CreateFolder_MissingExistingFileAndRoot_CreatedOrNothingToDo()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.Folder("have");
            using var scope = tree.Open(mode);

            // Act
            var nested = scope.Writer.CreateFolder("a/b/c", refuseReduced: false);
            var again = scope.Writer.CreateFolder("a/b/c", refuseReduced: false);
            var existing = scope.Writer.CreateFolder("have", refuseReduced: false);
            var file = scope.Writer.CreateFolder("f.txt", refuseReduced: false);
            var onTheWay = scope.Writer.CreateFolder("f.txt/sub", refuseReduced: false);
            var root = scope.Writer.CreateFolder(".", refuseReduced: false);
            var absoluteRoot = scope.Writer.CreateFolder(tree.Root, refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.True(nested.Created, label);
            Assert.True(nested.Decision.IsAllowed, label);
            Assert.True(Directory.Exists(tree.R("a/b/c")), label);
            Assert.False(again.Created);
            Assert.True(again.Decision.IsAllowed);
            Assert.False(existing.Created);
            Assert.True(existing.Decision.IsAllowed);
            Assert.False(file.Created);
            Assert.Equal(PathFault.Exists, file.Decision.Fault);
            Assert.Equal(PathFault.NotFound, onTheWay.Decision.Fault);
            Assert.False(root.Created);
            Assert.True(root.Decision.IsAllowed);
            Assert.False(absoluteRoot.Created);
            Assert.True(absoluteRoot.Decision.IsAllowed);
            Assert.Equal(TestTree.Inside, File.ReadAllText(tree.R("f.txt")));
        }
    }

    /// <summary>
    ///     Validates that, when durable, each folder a creation makes is followed by a flush of the folder it was created
    ///     in (the parents on the way and the final folder's parent), a folder that exists is not flushed, and that, when
    ///     relaxed, nothing is flushed.
    /// </summary>
    [Fact]
    public void OutputWriter_CreateFolder_DurableAndRelaxed_FlushesParentOfEachCreatedFolder()
    {
        foreach (var durability in Enum.GetValues<Durability>())
        {
            // Arrange: root/a exists; a/x and a/x/y are created
            using var tree = new TestTree();
            tree.Folder("a");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var steps = new List<string>();
            primitives.Before = (operation, argument) =>
            {
                if (operation is PrimitiveOperation.CreateFolder or PrimitiveOperation.FlushFolder)
                {
                    steps.Add($"{operation}:{argument}");
                }
            };
            using var scope = tree.Open(LinkMode.Block, primitives, durability: durability);

            // Act
            var created = scope.Writer.CreateFolder("a/x/y", refuseReduced: false);
            var creations = steps.Count;
            var again = scope.Writer.CreateFolder("a/x/y", refuseReduced: false);

            // Assert
            Assert.True(created.Created, durability.ToString());
            Assert.False(again.Created);
            Assert.Equal(creations, steps.Count);
            Assert.Equal(
                durability == Durability.Durable
                    ? ["CreateFolder:x", "FlushFolder:" + tree.R("a"), "CreateFolder:y", "FlushFolder:" + tree.R("a/x")]
                    : ["CreateFolder:x", "CreateFolder:y"],
                steps);
        }
    }

    /// <summary>
    ///     Validates the race of a creation: another creator that wins the name between the read and the creation leaves
    ///     a folder (a success that created nothing) or a file (Exists), and nothing is ever replaced.
    /// </summary>
    [Fact]
    public void OutputWriter_CreateFolder_NameTakenBetweenReadAndCreation_JudgedByWhatIsThere()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: the name is taken by a folder, then by a file, just before the creation
            using var tree = new TestTree();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            primitives.Before = (operation, name) =>
            {
                if (operation == PrimitiveOperation.CreateFolder && name == "as-folder")
                {
                    Directory.CreateDirectory(tree.R("as-folder"));
                }
                else if (operation == PrimitiveOperation.CreateFolder && name == "as-file")
                {
                    File.WriteAllText(tree.R("as-file"), "KEEP");
                }
            };
            using var scope = tree.Open(mode, primitives);

            // Act
            var folder = scope.Writer.CreateFolder("as-folder", refuseReduced: false);
            var file = scope.Writer.CreateFolder("as-file", refuseReduced: false);

            // Assert
            Assert.False(folder.Created, mode.ToString());
            Assert.True(folder.Decision.IsAllowed, mode.ToString());
            Assert.False(file.Created);
            Assert.Equal(PathFault.Exists, file.Decision.Fault);
            Assert.Equal("KEEP", File.ReadAllText(tree.R("as-file")));
        }
    }

    /// <summary>
    ///     Validates that a folder swapped for a link right after it was created is never entered: the creation is
    ///     judged by opening the new name from its held parent without following, so the contained modes refuse the link
    ///     with LinkRefused and the follow mode reports a change, and nothing is created outside.
    /// </summary>
    [Fact]
    public void OutputWriter_CreateFolder_SwappedForLinkAfterCreation_RefusedNothingEntered()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: right after root/race is created it is replaced by a link to the outside folder
            using var tree = new TestTree();
            var before = tree.OutsideSnapshot();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            primitives.After = (operation, name) =>
            {
                if (operation == PrimitiveOperation.CreateFolder && name == "race")
                {
                    Directory.Delete(tree.R("race"));
                    TestTree.CreateFolderLink(tree.R("race"), tree.Outside);
                }
            };
            using var scope = tree.Open(mode, primitives);

            // Act
            var created = scope.Writer.CreateFolder("race", refuseReduced: false);

            // Assert
            Assert.False(created.Decision.IsAllowed, mode.ToString());
            Assert.Equal(mode == LinkMode.Follow ? PathFault.Changed : PathFault.LinkRefused, created.Decision.Fault);
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.DoesNotContain(Directory.GetFileSystemEntries(tree.Outside), entry => Path.GetFileName(entry) is not ("f.txt" or "secret.txt"));
        }
    }

    /// <summary>
    ///     Validates the empty-folder deletion of each kind of entry in every link mode: an empty folder is removed; a
    ///     folder with an entry is refused as not empty; a link to an empty folder is refused as a link (with the hint to
    ///     use Delete) and neither removed nor followed; a file and a missing name are not found.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteEmptyFolder_EachKindOfEntry_OnlyEmptyFolderRemoved()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/link is a link to an empty outside folder
            using var tree = new TestTree();
            tree.Folder("empty");
            tree.Write("full/inner.txt");
            tree.Write("f.txt");
            Directory.CreateDirectory(tree.O("empty"));
            tree.FolderLink("link", tree.O("empty"));
            using var scope = tree.Open(mode);

            // Act
            var empty = scope.Writer.DeleteEmptyFolder("empty", refuseReduced: false);
            var full = scope.Writer.DeleteEmptyFolder("full", refuseReduced: false);
            var link = scope.Writer.DeleteEmptyFolder("link", refuseReduced: false);
            var file = scope.Writer.DeleteEmptyFolder("f.txt", refuseReduced: false);
            var missing = scope.Writer.DeleteEmptyFolder("missing/x", refuseReduced: false);

            // Assert
            Assert.True(empty.IsAllowed, mode.ToString());
            Assert.False(empty.ReducedGuarantees);
            Assert.Equal(PathFault.NotEmpty, full.Fault);
            Assert.Equal(PathFault.LinkRefused, link.Fault);
            Assert.Equal(
                mode == LinkMode.Block
                    ? "the block mode never touches a link; in the within or follow link mode, use Delete to remove the link itself"
                    : "use Delete to remove the link itself",
                link.Hint);
            Assert.Equal(PathFault.NotFound, file.Fault);
            Assert.Equal(PathFault.NotFound, missing.Fault);
            Assert.False(Directory.Exists(tree.R("empty")), mode.ToString());
            Assert.True(File.Exists(tree.R("full/inner.txt")));
            Assert.True(Directory.Exists(tree.R("link")), mode.ToString());
            Assert.True(Directory.Exists(tree.O("empty")), mode.ToString());
            Assert.True(File.Exists(tree.R("f.txt")));
        }
    }

    /// <summary>
    ///     Validates that the name-based fallback, injected on every operating system, deletes an empty folder and refuses
    ///     a folder with entries, reporting the deletion as allowed (reduced in the contained modes).
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteEmptyFolder_NameBasedFallback_AllowedAndReducedWhenContained()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Folder("a/empty");
            tree.Write("a/full/inner.txt");
            using var scope = tree.Open(mode, ManagedPrimitives.Instance);

            // Act
            var deleted = scope.Writer.DeleteEmptyFolder("a/empty", refuseReduced: false);
            var full = scope.Writer.DeleteEmptyFolder("a/full", refuseReduced: false);

            // Assert
            Assert.True(deleted.IsAllowed, mode.ToString());
            Assert.Equal(mode != LinkMode.Follow, deleted.ReducedGuarantees);
            Assert.Equal(PathFault.NotEmpty, full.Fault);
            Assert.False(Directory.Exists(tree.R("a/empty")));
            Assert.True(File.Exists(tree.R("a/full/inner.txt")));
        }
    }

    /// <summary>
    ///     Validates that a folder that is itself a held root is never deleted when it is named through another spelling
    ///     (a link to its parent, followed in the within mode): it is refused as not a regular file, as a root is, and
    ///     kept.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteEmptyFolder_NestedRoot_RefusedNotRegularFile()
    {
        // Arrange: root/sub/inner is a second, empty root; root/l links to root/sub
        using var tree = new TestTree();
        tree.Folder("sub/inner");
        tree.FolderLink("l", tree.R("sub"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var roots = RootSet.Open(primitives, tree.Root, [tree.Root, tree.R("sub/inner")], LinkMode.Within, primitives is ManagedPrimitives);
        var walker = new PathWalker(roots, new AccessEvaluator(roots, allowHardLinks: false), useKernelFastPath: true);
        var writer = new OutputWriter(new ParentWalker(walker));

        // Act
        var decision = writer.DeleteEmptyFolder("l/inner", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.NotRegularFile, decision.Fault);
        Assert.True(Directory.Exists(tree.R("sub/inner")));
    }

    /// <summary>
    ///     Validates the conditional deletion in every link mode: a file the predicate accepts is deleted, a file it
    ///     declines is kept with an allowed decision, a predicate that throws propagates its exception and keeps the file,
    ///     and the predicate reads the content of the file it decides on.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteIf_AcceptedDeclinedAndThrowing_DeletedOnlyWhenAccepted()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/yes.txt", "DELETE-ME");
            tree.Write("a/no.txt", "KEEP-ME");
            tree.Write("a/boom.txt", "KEEP-ME");
            using var scope = tree.Open(mode);
            static bool ReadsDeleteMe(Stream stream)
            {
                // Disposing the reader disposes the inspection stream, which is harmless
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd() == "DELETE-ME";
            }

            // Act
            var (yes, yesDecision) = scope.Writer.DeleteIf("a/yes.txt", ReadsDeleteMe, refuseReduced: false);
            var (no, noDecision) = scope.Writer.DeleteIf("a/no.txt", ReadsDeleteMe, refuseReduced: false);
            var boom = Assert.Throws<InvalidOperationException>(
                () => scope.Writer.DeleteIf("a/boom.txt", _ => throw new InvalidOperationException("inspection failed"), refuseReduced: false));

            // Assert
            Assert.True(yes, mode.ToString());
            Assert.True(yesDecision.IsAllowed);
            Assert.False(yesDecision.ReducedGuarantees);
            Assert.False(no, mode.ToString());
            Assert.True(noDecision.IsAllowed);
            Assert.Equal("inspection failed", boom.Message);
            Assert.False(File.Exists(tree.R("a/yes.txt")), mode.ToString());
            Assert.Equal("KEEP-ME", File.ReadAllText(tree.R("a/no.txt")));
            Assert.Equal("KEEP-ME", File.ReadAllText(tree.R("a/boom.txt")));
        }
    }

    /// <summary>
    ///     Validates the stream a predicate receives: it is read-only and seekable, starts at position zero, reports the
    ///     file's length, refuses writing, and is closed when the predicate returns, so a stream kept beyond the call
    ///     cannot read the file.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteIf_InspectionStream_ReadOnlyFromStartAndClosedAfter()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "0123456789");
        using var scope = tree.Open(LinkMode.Block);
        Stream? kept = null;
        var observations = new List<string>();

        // Act
        var (deleted, decision) = scope.Writer.DeleteIf(
            "f.txt",
            stream =>
            {
                kept = stream;
                observations.Add($"{stream.CanRead} {stream.CanSeek} {stream.CanWrite} {stream.Position} {stream.Length}");
                stream.Seek(-3, SeekOrigin.End);
                var tail = new byte[3];
                stream.ReadExactly(tail);
                observations.Add(System.Text.Encoding.ASCII.GetString(tail));
                stream.Position = 0;
                observations.Add(((char)stream.ReadByte()).ToString());
                observations.Add(Record.Exception(() => stream.WriteByte(1))?.GetType().Name ?? "written");
                return false;
            },
            refuseReduced: false);

        // Assert
        Assert.False(deleted);
        Assert.True(decision.IsAllowed);
        Assert.Equal(["True True False 0 10", "789", "0", nameof(NotSupportedException)], observations);
        Assert.NotNull(kept);
        Assert.False(kept.CanRead);
        Assert.Throws<ObjectDisposedException>(() => kept.ReadByte());
        Assert.Equal("0123456789", File.ReadAllText(tree.R("f.txt")));
    }

    /// <summary>
    ///     Validates that a file replaced at its name after the inspection, just before the deletion, is never deleted in
    ///     its stead: on Linux and macOS the name no longer holds the inspected file and the deletion is refused as
    ///     changed, keeping the replacement; on Windows the inspected file pins its name, the replacement fails, and the
    ///     inspected file is deleted (deterministic race injection).
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteIf_NameReplacedBeforeDelete_ChangedOrPinnedNeverDeletesReplacement()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: just before the deletion, a new file is renamed over root/f.txt
            using var tree = new TestTree();
            tree.Write("f.txt", "INSPECTED");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var replaced = false;
            primitives.Before = (operation, _) =>
            {
                if (operation != PrimitiveOperation.DeleteOpened || replaced)
                {
                    return;
                }

                replaced = true;
                try
                {
                    File.WriteAllText(tree.R("new.tmp"), "REPLACEMENT");
                    File.Move(tree.R("new.tmp"), tree.R("f.txt"), overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Windows pins the inspected file's name: the replacement cannot happen
                }
            };
            using var scope = tree.Open(mode, primitives);

            // Act
            var (deleted, decision) = scope.Writer.DeleteIf("f.txt", _ => true, refuseReduced: false);

            // Assert
            Assert.True(replaced, mode.ToString());
            if (primitives.OpenedNamesPinned)
            {
                Assert.True(deleted, mode.ToString());
                Assert.False(File.Exists(tree.R("f.txt")));
            }
            else
            {
                Assert.False(deleted, mode.ToString());
                Assert.Equal(PathFault.Changed, decision.Fault);
                Assert.Equal("REPLACEMENT", File.ReadAllText(tree.R("f.txt")));
            }

            Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
        }
    }

    /// <summary>
    ///     Validates that the name-based fallback, injected on every operating system, deletes an accepted file and keeps
    ///     a declined one, reporting both as allowed (reduced in the contained modes).
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteIf_NameBasedFallback_DeletedAndReducedWhenContained()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/yes.txt");
            tree.Write("a/no.txt");
            using var scope = tree.Open(mode, ManagedPrimitives.Instance);

            // Act
            var (yes, yesDecision) = scope.Writer.DeleteIf("a/yes.txt", _ => true, refuseReduced: false);
            var (no, noDecision) = scope.Writer.DeleteIf("a/no.txt", _ => false, refuseReduced: false);

            // Assert
            var contained = mode != LinkMode.Follow;
            Assert.True(yes, mode.ToString());
            Assert.False(no, mode.ToString());
            Assert.True(yesDecision.IsAllowed);
            Assert.True(noDecision.IsAllowed);
            Assert.Equal(contained, yesDecision.ReducedGuarantees);
            Assert.Equal(contained, noDecision.ReducedGuarantees);
            Assert.False(File.Exists(tree.R("a/yes.txt")));
            Assert.True(File.Exists(tree.R("a/no.txt")));
        }
    }

    /// <summary>
    ///     Validates that, on the name-based fallback, a file whose folder is removed after the inspection, just before
    ///     the deletion, is reported as not deleted and refused as changed rather than deleted or an exception
    ///     (deterministic race injection).
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteIf_NameBasedFallbackFolderRemovedBeforeDelete_RefusedChanged()
    {
        // Arrange: just before the deletion, the folder root/a holding the inspected file is removed
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        var primitives = new FaultInjectingPrimitives(ManagedPrimitives.Instance);
        var removed = false;
        primitives.Before = (operation, _) =>
        {
            if (operation == PrimitiveOperation.DeleteOpened && !removed)
            {
                removed = true;
                Directory.Delete(tree.R("a"), recursive: true);
            }
        };
        using var scope = tree.Open(LinkMode.Follow, primitives);

        // Act
        var (deleted, decision) = scope.Writer.DeleteIf("a/f.txt", _ => true, refuseReduced: false);

        // Assert
        Assert.True(removed);
        Assert.False(deleted);
        Assert.Equal(PathFault.Changed, decision.Fault);
        Assert.False(Directory.Exists(tree.R("a")));
    }

    /// <summary>
    ///     Validates that a final name written as a short-name alias is refused with ShortName and its normal hint in the
    ///     block mode, never Changed, before the predicate runs, keeping both files, with no handle leaked, on every
    ///     operating system: under the Windows rules the written path is refused lexically, and elsewhere the alias is
    ///     simulated by reporting the real path of the long-named file, so the spelling check classifies the name the
    ///     caller wrote as a path walk does.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteIf_AliasShapedFinalName_RefusedShortNameFileKept()
    {
        // Arrange: report the file literally named 'ALIAS~1.TXT' at the real path of 'LongFileName.txt'; the name is
        // treated as pinned so the decision reaches the spelling check rather than the settled-name confirmation
        using var tree = new TestTree();
        tree.Write("ALIAS~1.TXT", "ALIAS");
        tree.Write("LongFileName.txt", "LONG");
        var shaped = tree.R("ALIAS~1.TXT");
        var longName = tree.R("LongFileName.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapRealPath = real => real is not null && PathIdentity.Comparer.Equals(real, shaped) ? longName : real,
            OverrideOpenedNamesPinned = true,
        };
        using var scope = tree.Open(LinkMode.Block, primitives);
        var inspected = false;

        // Act
        var (deleted, decision) = scope.Writer.DeleteIf(
            "ALIAS~1.TXT",
            _ =>
            {
                inspected = true;
                return true;
            },
            refuseReduced: false);

        // Assert
        Assert.False(deleted);
        Assert.Equal(PathFault.ShortName, decision.Fault);
        Assert.Equal("write the full long name", decision.Hint);
        Assert.False(inspected);
        Assert.Equal("ALIAS", File.ReadAllText(shaped));
        Assert.Equal("LONG", File.ReadAllText(longName));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a conditional deletion naming a folder that is itself a held root, through another spelling (a
    ///     link to its parent, followed in the within mode), is refused as not a regular file before the predicate runs,
    ///     and the folder is kept; on Windows the root set holds that folder without sharing deletion, so this also proves
    ///     the folder is never opened with delete access.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteIf_NestedRoot_RefusedNotRegularFile()
    {
        // Arrange: root/sub/inner is a second, empty root; root/l links to root/sub
        using var tree = new TestTree();
        tree.Folder("sub/inner");
        tree.FolderLink("l", tree.R("sub"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var roots = RootSet.Open(primitives, tree.Root, [tree.Root, tree.R("sub/inner")], LinkMode.Within, primitives is ManagedPrimitives);
        var walker = new PathWalker(roots, new AccessEvaluator(roots, allowHardLinks: false), useKernelFastPath: true);
        var writer = new OutputWriter(new ParentWalker(walker));
        var ran = false;

        // Act
        var (deleted, decision) = writer.DeleteIf(
            "l/inner",
            _ =>
            {
                ran = true;
                return true;
            },
            refuseReduced: false);

        // Assert
        Assert.False(deleted);
        Assert.Equal(PathFault.NotRegularFile, decision.Fault);
        Assert.False(ran);
        Assert.True(Directory.Exists(tree.R("sub/inner")));
    }

    /// <summary>
    ///     Validates that opening a replacement shows an empty file at the destination at once (the previous content is
    ///     gone, a new name and its missing folders are created) and leaves no temporary file behind.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_NewAndExisting_EmptyFileVisibleAtOpenNoTemporaries()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt", "OLD-CONTENT");
            using var scope = tree.Open(mode);

            // Act
            var (existing, replaced) = scope.Writer.OpenReplace("f.txt", refuseReduced: false);
            var existingLength = new FileInfo(tree.R("f.txt")).Length;
            existing?.Dispose();
            var (created, made) = scope.Writer.OpenReplace("out/a/new.log", refuseReduced: false);
            created?.Dispose();

            // Assert
            Assert.True(replaced.IsAllowed, mode.ToString());
            Assert.True(made.IsAllowed, mode.ToString());
            Assert.Equal(0, existingLength);
            Assert.True(File.Exists(tree.R("out/a/new.log")));
            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that what is written and flushed to a replacement stream is in the destination without a commit or
    ///     a dispose, so it survives a crash (simulated by not disposing before reading).
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_WrittenNotDisposed_ContentVisibleAfterFlush()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.log", "OLD");
        using var scope = tree.Open(LinkMode.Block);
        var (stream, decision) = scope.Writer.OpenReplace("f.log", refuseReduced: false);
        Assert.True(decision.IsAllowed);

        try
        {
            // Act: the destination is read by a reader that shares deletion while the stream is still open
            stream!.Write("ENTRY-1"u8);
            stream.Flush();
            var visible = ScopeTestExtensions.ReadShared(tree.R("f.log"));

            // Assert
            Assert.Equal("ENTRY-1", visible);
        }
        finally
        {
            stream?.Dispose();
        }
    }

    /// <summary>
    ///     Validates that a failure at the replacement removes the temporary file, keeps the previous file, and lets the
    ///     failure propagate.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_ReplaceFails_TemporaryRemovedDestinationKept()
    {
        // Arrange: the replacement fails
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, _) =>
            {
                if (operation == PrimitiveOperation.ReplaceName)
                {
                    throw new IOException("injected failure");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var error = Assert.Throws<IOException>(() => scope.Writer.OpenReplace("f.txt", refuseReduced: false));

        // Assert
        Assert.Equal("injected failure", error.Message);
        Assert.Equal("OLD", File.ReadAllText(tree.R("f.txt")));
        Assert.Equal(["f.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a failure to create the temporary file (before anything is renamed) keeps the previous log, the
    ///     regression of an open that truncated the previous file before it knew it could write.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_TemporaryCreateFails_DestinationKept()
    {
        // Arrange: creating the temporary file fails
        using var tree = new TestTree();
        tree.Write("f.log", "PREVIOUS-LOG");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, _) =>
            {
                if (operation == PrimitiveOperation.CreateFile)
                {
                    throw new IOException("disk full");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var error = Assert.Throws<IOException>(() => scope.Writer.OpenReplace("f.log", refuseReduced: false));

        // Assert
        Assert.Equal("disk full", error.Message);
        Assert.Equal("PREVIOUS-LOG", File.ReadAllText(tree.R("f.log")));
        Assert.Equal(["f.log"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that replace-at-open decides a hard-linked destination as a write does: the follow mode replaces the
    ///     name; the within and block modes refuse it unless the scope allows hard links, in which case the name is
    ///     replaced and the outside file, the other name, keeps its content.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_HardLinkAtDestination_PerModeAndAllowHardLinks()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: root/hl.txt is a second name of outside/secret.txt
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                using var scope = tree.Open(mode, allowHardLinks: allow);

                // Act
                var (stream, decision) = scope.Writer.OpenReplace("hl.txt", refuseReduced: false);
                using (stream)
                {
                    stream?.Write("NEW"u8);
                }

                // Assert
                var label = $"{mode}/allow={allow}";
                Assert.Equal(before, tree.OutsideSnapshot());
                if (mode == LinkMode.Follow || allow)
                {
                    Assert.True(decision.IsAllowed, label);
                    Assert.Equal("NEW", File.ReadAllText(tree.R("hl.txt")));
                }
                else
                {
                    Assert.Null(stream);
                    Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
                    Assert.Equal(TestTree.Secret, File.ReadAllText(tree.R("hl.txt")));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that replace-at-open decides a symbolic link at the destination per level: the follow mode replaces
    ///     the link name (the target keeps its content); the block mode refuses it; the within mode replaces the
    ///     target of a link under the root at open and the link stays, and refuses a link to the outside.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_SymbolicLinkAtDestination_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/latest.log is a symbolic link to root/real/v1.log, root/out.log one to outside/secret.txt
            using var tree = new TestTree();
            tree.Write("real/v1.log", "V1");
            tree.SymbolicLink("latest.log", tree.R("real/v1.log"));
            tree.SymbolicLink("out.log", tree.O("secret.txt"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var (inside, insideDecision) = scope.Writer.OpenReplace("latest.log", refuseReduced: false);
            using (inside)
            {
                inside?.Write("V2"u8);
            }

            var (outside, outsideDecision) = scope.Writer.OpenReplace("out.log", refuseReduced: false);
            using (outside)
            {
                outside?.Write("NEW"u8);
            }

            // Assert
            Assert.Equal(before, tree.OutsideSnapshot());
            switch (mode)
            {
                case LinkMode.Follow:
                    Assert.True(insideDecision.IsAllowed);
                    Assert.True(outsideDecision.IsAllowed);
                    Assert.Null(new FileInfo(tree.R("latest.log")).LinkTarget);
                    Assert.Null(new FileInfo(tree.R("out.log")).LinkTarget);
                    Assert.Equal("V1", File.ReadAllText(tree.R("real/v1.log")));
                    break;
                case LinkMode.Within:
                    Assert.True(insideDecision.IsAllowed);
                    Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
                    Assert.NotNull(new FileInfo(tree.R("latest.log")).LinkTarget);
                    Assert.Equal("V2", File.ReadAllText(tree.R("real/v1.log")));
                    break;
                default:
                    Assert.Equal(PathFault.LinkRefused, insideDecision.Fault);
                    Assert.Equal(PathFault.LinkRefused, outsideDecision.Fault);
                    Assert.Equal("V1", File.ReadAllText(tree.R("real/v1.log")));
                    break;
            }

            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that a folder at the destination is refused as not a regular file, kept, and leaves no temporary
    ///     file.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_FolderAtDestination_RefusedNotRegularFile()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("d/inner.txt");
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var (stream, decision) = scope.Writer.OpenReplace("d", refuseReduced: false);

        // Assert
        Assert.Null(stream);
        Assert.Equal(PathFault.NotRegularFile, decision.Fault);
        Assert.True(File.Exists(tree.R("d/inner.txt")));
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    ///     Validates that replacing a file at open keeps its permissions on Linux and macOS.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OutputWriter_OpenReplace_ExistingFile_PermissionsKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange: an existing file with mode 0640
        using var tree = new TestTree();
        tree.Write("f.log");
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(tree.R("f.log"), mode);
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var (stream, decision) = scope.Writer.OpenReplace("f.log", refuseReduced: false);
        using (stream)
        {
            stream?.Write("NEW"u8);
        }

        // Assert
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.Equal(mode, File.GetUnixFileMode(tree.R("f.log")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.log")));
    }

    /// <summary>
    ///     Validates that a temporary name replaced by another entry before the rename leaves a destination that is not
    ///     the new file, which is refused as changed where names are renamed by name, and that Windows, which renames the
    ///     open handle and pins the temporary name, opens the file (deterministic race injection).
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_TemporarySwappedBeforeReplace_RefusedChangedOrPinned()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: just before the replacement, the temporary name is removed and re-created as another file
            using var tree = new TestTree();
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(
                platform is ManagedPrimitives,
                "the name-based fallback cannot confirm a replacement (OutputWriter_OpenReplace_NameBasedFallback_OpenedAndReducedWhenContained)");
            var primitives = new FaultInjectingPrimitives(platform);
            var swapped = false;
            primitives.Before = (operation, _) =>
            {
                if (operation != PrimitiveOperation.ReplaceName)
                {
                    return;
                }

                var temporary = Directory.GetFiles(tree.Root, ".fs-*.tmp").Single();
                try
                {
                    File.Delete(temporary);
                    File.WriteAllText(temporary, "PLANTED");
                    swapped = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Windows pins the open temporary file: the swap cannot happen
                }
            };
            using var scope = tree.Open(mode, primitives);

            // Act
            var (stream, decision) = scope.Writer.OpenReplace("f.log", refuseReduced: false);
            stream?.Dispose();

            // Assert
            Assert.Equal(!platform.OpenedNamesPinned, swapped);
            if (swapped)
            {
                Assert.Null(stream);
                Assert.Equal(PathFault.Changed, decision.Fault);
            }
            else
            {
                Assert.True(decision.IsAllowed, mode.ToString());
                Assert.NotNull(stream);
            }
        }
    }

    /// <summary>
    ///     Validates that the destination folder replaced by a link to the outside after it was reached never redirects
    ///     the replacement: the temporary file is created in the folder that was verified, and nothing is written outside
    ///     (deterministic race injection).
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_FolderSwappedAfterReach_NeverWritesOutside()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: just before the temporary file is created, root/a is moved away and replaced by a link
            using var tree = new TestTree();
            tree.Write("a/keep.txt");
            var before = tree.OutsideSnapshot();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var fired = false;
            primitives.Before = (operation, _) =>
            {
                if (operation != PrimitiveOperation.CreateFile || fired)
                {
                    return;
                }

                fired = true;
                try
                {
                    Directory.Move(tree.R("a"), tree.R("moved"));
                    tree.FolderLink("a", tree.Outside);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Windows pins the held folder: the swap cannot happen
                }
            };
            using var scope = tree.Open(mode, primitives);

            // Act
            var (stream, decision) = scope.Writer.OpenReplace("a/f.log", refuseReduced: false);
            using (stream)
            {
                stream?.Write("NEW"u8);
            }

            // Assert: the file lands in the verified folder, wherever it now is, and never outside
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.True(File.Exists(tree.R("a/f.log")) || File.Exists(tree.R("moved/f.log")), mode.ToString());
            Assert.False(File.Exists(tree.O("f.log")));
        }
    }

    /// <summary>
    ///     Validates that the name-based fallback, injected on every operating system, opens a replacement with missing
    ///     folders without a post-rename confirmation, reports it as allowed (reduced in the contained modes), and leaves
    ///     no temporary file behind.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplace_NameBasedFallback_OpenedAndReducedWhenContained()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("x.log", "OLD");
            using var scope = tree.Open(mode, ManagedPrimitives.Instance);

            // Act
            var (created, createdDecision) = scope.Writer.OpenReplace("out/a/new.log", refuseReduced: false);
            using (created)
            {
                created?.Write("NEW"u8);
            }

            var (replaced, replacedDecision) = scope.Writer.OpenReplace("x.log", refuseReduced: false);
            using (replaced)
            {
                replaced?.Write("SHORT"u8);
            }

            // Assert
            var contained = mode != LinkMode.Follow;
            Assert.True(createdDecision.IsAllowed, mode.ToString());
            Assert.True(replacedDecision.IsAllowed, mode.ToString());
            Assert.Equal(contained, createdDecision.ReducedGuarantees);
            Assert.Equal(contained, replacedDecision.ReducedGuarantees);
            Assert.Equal("NEW", File.ReadAllText(tree.R("out/a/new.log")));
            Assert.Equal("SHORT", File.ReadAllText(tree.R("x.log")));
            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that, when asked, a write, a creation, a deletion, an empty-folder deletion, and a conditional
    ///     deletion whose folder was reached with reduced guarantees are refused with NetworkRefused without creating a
    ///     temporary file or a folder, replacing, creating, or removing any name, and without running the predicate.
    /// </summary>
    [Fact]
    public void OutputWriter_RefuseReduced_NothingCreatedReplacedOrRemoved()
    {
        // Arrange: root/mnt and everything below it is reported on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "OLD");
        tree.Write("mnt/del.txt", "DEL");
        tree.Folder("mnt/empty");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        using var scope = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        var before = Snapshot(mnt);

        // Act
        var write = scope.Writer.WriteFile("mnt/f.txt", "NEW"u8, refuseReduced: true);
        var (stream, create) = scope.Writer.CreateNew("mnt/n.txt", refuseReduced: true);
        var delete = scope.Writer.Delete("mnt/del.txt", refuseReduced: true);
        var nested = scope.Writer.WriteFile("mnt/new/x.txt", "NEW"u8, refuseReduced: true);
        var (replaceStream, replace) = scope.Writer.OpenReplace("mnt/f.txt", refuseReduced: true);
        var (nestedReplaceStream, nestedReplace) = scope.Writer.OpenReplace("mnt/new2/x.txt", refuseReduced: true);
        var emptyFolder = scope.Writer.DeleteEmptyFolder("mnt/empty", refuseReduced: true);
        var inspected = false;
        var (conditional, deleteIf) = scope.Writer.DeleteIf("mnt/del.txt", _ => inspected = true, refuseReduced: true);
        var after = Snapshot(mnt);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, write.Fault);
        Assert.Null(stream);
        Assert.Equal(PathFault.NetworkRefused, create.Fault);
        Assert.Equal(PathFault.NetworkRefused, delete.Fault);
        Assert.Equal(PathFault.NetworkRefused, nested.Fault);
        Assert.Null(replaceStream);
        Assert.Equal(PathFault.NetworkRefused, replace.Fault);
        Assert.Null(nestedReplaceStream);
        Assert.Equal(PathFault.NetworkRefused, nestedReplace.Fault);
        Assert.Equal(PathFault.NetworkRefused, emptyFolder.Fault);
        Assert.False(conditional);
        Assert.Equal(PathFault.NetworkRefused, deleteIf.Fault);
        Assert.False(inspected);
        Assert.Equal(before, after);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that an empty-folder deletion and a conditional deletion that find a link at the name refuse it in
    ///     every link mode naming the path itself as the link, with the hint to use Delete.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteEmptyFolderAndDeleteIf_LinkAtName_LinkPathIsPath()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/a/link is a link to an empty outside folder
            using var tree = new TestTree();
            tree.Folder("a");
            Directory.CreateDirectory(tree.O("empty"));
            tree.FolderLink("a/link", tree.O("empty"));
            using var scope = tree.Open(mode);

            // Act
            var folder = scope.Writer.DeleteEmptyFolder("a/link", refuseReduced: false);
            var (deleted, conditional) = scope.Writer.DeleteIf("a/link", _ => true, refuseReduced: false);

            // Assert
            Assert.Equal(PathFault.LinkRefused, folder.Fault);
            Assert.Equal("a/link", folder.LinkPath);
            Assert.Equal(
                mode == LinkMode.Block
                    ? "Path 'a/link' is a symbolic link or junction that the scope refuses; the block mode never touches a link; in the within or follow link mode, use Delete to remove the link itself."
                    : "Path 'a/link' is a symbolic link or junction that the scope refuses; use Delete to remove the link itself.",
                folder.Message);
            Assert.False(deleted);
            Assert.Equal(PathFault.LinkRefused, conditional.Fault);
            Assert.Equal("a/link", conditional.LinkPath);
            Assert.Equal(folder.Message, conditional.Message);
            Assert.True(Directory.Exists(tree.R("a/link")), mode.ToString());
        }
    }

    /// <summary>
    ///     Validates the stable temporary-name pattern: exactly '.fs-', twelve lowercase hexadecimal digits, and '.tmp',
    ///     on a single name, and nothing else.
    /// </summary>
    /// <param name="name">The name to classify.</param>
    /// <param name="expected">Whether it is a temporary name.</param>
    [Theory]
    [InlineData(".fs-0123456789ab.tmp", true)]
    [InlineData(".fs-ffffffffffff.tmp", true)]
    [InlineData(".fs-0123456789AB.tmp", false)]
    [InlineData(".fs-0123456789a.tmp", false)]
    [InlineData(".fs-0123456789abc.tmp", false)]
    [InlineData(".fs-0123456789ag.tmp", false)]
    [InlineData(".fs-0123456789ab.TMP", false)]
    [InlineData(".FS-0123456789ab.tmp", false)]
    [InlineData(".fs-0123456789ab.tmp ", false)]
    [InlineData("out/.fs-0123456789ab.tmp", false)]
    [InlineData("fs-0123456789ab.tmp", false)]
    [InlineData("", false)]
    public void OutputWriter_IsTemporaryName_PatternCases_MatchesOnlyExactPattern(string name, bool expected)
    {
        // Act
        var actual = OutputWriter.IsTemporaryName(name);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    ///     Validates that every write that creates a temporary file (an atomic write, a streaming atomic write, and a
    ///     replacement at open time) names it by the stable pattern.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_TemporaryName_MatchesStablePattern()
    {
        // Arrange: record the name of every file created
        using var tree = new TestTree();
        var created = new List<string>();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        primitives.Before = (operation, name) =>
        {
            if (operation == PrimitiveOperation.CreateFile)
            {
                created.Add(name!);
            }
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        scope.Writer.WriteFile("a.txt", "A"u8, refuseReduced: false);
        var (atomic, _) = scope.Writer.OpenWriteAtomic("b.txt", refuseReduced: false);
        using (atomic)
        {
            atomic!.Commit();
        }

        var (replaced, _) = scope.Writer.OpenReplace("c.txt", refuseReduced: false);
        replaced!.Dispose();

        // Assert
        Assert.Equal(3, created.Count);
        Assert.All(created, name => Assert.Matches("^\\.fs-[0-9a-f]{12}\\.tmp$", name));
        Assert.All(created, name => Assert.True(OutputWriter.IsTemporaryName(name), name));
    }

    /// <summary>
    ///     Validates in every link mode that a stale-temporary cleanup removes only the temporary files that are old
    ///     enough, keeping a young temporary file, a file dated in the future, and files whose names only resemble the
    ///     pattern, and reports how many it removed.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_OldYoungAndOtherNames_OnlyOldTemporariesRemoved()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            WriteAged(tree, "out/.fs-000000000001.tmp", TimeSpan.FromHours(2));
            WriteAged(tree, "out/.fs-000000000002.tmp", TimeSpan.FromHours(3));
            WriteAged(tree, "out/.fs-000000000003.tmp", TimeSpan.FromSeconds(1));
            WriteAged(tree, "out/.fs-000000000004.tmp", -TimeSpan.FromHours(2));
            WriteAged(tree, "out/.fs-00000000000A.tmp", TimeSpan.FromHours(2));
            WriteAged(tree, "out/.fs-0000000000001.tmp", TimeSpan.FromHours(2));
            WriteAged(tree, "out/report.txt", TimeSpan.FromHours(2));
            using var scope = tree.Open(mode);

            // Act
            var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("out", TimeSpan.FromHours(1), refuseReduced: false);

            // Assert
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.False(decision.ReducedGuarantees);
            Assert.Equal(2, deleted);
            Assert.Equal(
                [".fs-0000000000001.tmp", ".fs-000000000003.tmp", ".fs-000000000004.tmp", ".fs-00000000000A.tmp", "report.txt"],
                Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///     Validates in every link mode that a folder and a link (to an outside folder holding an old temporary file) whose
    ///     names match the pattern are never removed or followed by a stale-temporary cleanup.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_LinkAndFolderWithTemporaryName_Kept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/.fs-..1.tmp is a folder, root/.fs-..2.tmp a link to outside/t, which holds an old temporary
            using var tree = new TestTree();
            tree.Folder(".fs-000000000001.tmp");
            Directory.CreateDirectory(tree.O("t"));
            File.WriteAllText(tree.O("t/.fs-000000000003.tmp"), TestTree.Secret);
            File.SetLastWriteTimeUtc(tree.O("t/.fs-000000000003.tmp"), DateTime.UtcNow.AddHours(-2));
            tree.FolderLink(".fs-000000000002.tmp", tree.O("t"));
            using var scope = tree.Open(mode);

            // Act
            var (deleted, decision) = scope.Writer.DeleteStaleTemporaries(".", TimeSpan.Zero, refuseReduced: false);

            // Assert
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.Equal(0, deleted);
            Assert.True(Directory.Exists(tree.R(".fs-000000000001.tmp")), mode.ToString());
            Assert.NotNull(new DirectoryInfo(tree.R(".fs-000000000002.tmp")).LinkTarget);
            Assert.True(File.Exists(tree.O("t/.fs-000000000003.tmp")), mode.ToString());
        }
    }

    /// <summary>
    ///     Validates that a stale-temporary cleanup considers the direct entries of the folder only: an old temporary file
    ///     in a subfolder is kept.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_NestedTemporary_KeptNotRecursive()
    {
        // Arrange
        using var tree = new TestTree();
        WriteAged(tree, "a/.fs-000000000001.tmp", TimeSpan.FromHours(2));
        WriteAged(tree, "a/sub/.fs-000000000002.tmp", TimeSpan.FromHours(2));
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("a", TimeSpan.FromHours(1), refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.False(File.Exists(tree.R("a/.fs-000000000001.tmp")));
        Assert.True(File.Exists(tree.R("a/sub/.fs-000000000002.tmp")));
    }

    /// <summary>
    ///     Validates that an old temporary name that is a hard link to an outside file is kept in the contained modes
    ///     unless hard links are allowed, and that removing it (in the follow mode, or with hard links allowed) removes
    ///     only that name and keeps the outside file.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_HardLinkedTemporary_KeptUnlessHardLinksAllowed()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allowHardLinks in new[] { false, true })
            {
                // Arrange: root/.fs-..1.tmp is a second name of outside/secret.txt, dated two hours ago
                using var tree = new TestTree();
                tree.HardLink(".fs-000000000001.tmp", tree.O("secret.txt"));
                File.SetLastWriteTimeUtc(tree.R(".fs-000000000001.tmp"), DateTime.UtcNow.AddHours(-2));
                var before = tree.OutsideSnapshot();
                using var scope = tree.Open(mode, allowHardLinks: allowHardLinks);

                // Act
                var (deleted, decision) = scope.Writer.DeleteStaleTemporaries(".", TimeSpan.FromHours(1), refuseReduced: false);

                // Assert
                var label = $"{mode}/allowHardLinks={allowHardLinks}";
                var removed = mode == LinkMode.Follow || allowHardLinks;
                Assert.True(decision.IsAllowed, label);
                Assert.Equal(removed ? 1 : 0, deleted);
                Assert.Equal(!removed, File.Exists(tree.R(".fs-000000000001.tmp")));
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates that an old temporary file replaced by another file between the decision and the removal is never
    ///     removed in its stead: the name no longer holds the decided file, so the replacement is kept (deterministic race
    ///     injection).
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_ReplacedBeforeRemoval_ReplacementKept()
    {
        // Arrange: just before the removal step reads the name, a new file is renamed over it
        using var tree = new TestTree();
        WriteAged(tree, ".fs-000000000001.tmp", TimeSpan.FromHours(2));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var replaced = false;
        primitives.Before = (operation, name) =>
        {
            if (operation != PrimitiveOperation.StatChild || name != ".fs-000000000001.tmp" || replaced)
            {
                return;
            }

            replaced = true;
            File.WriteAllText(tree.R("new.txt"), "REPLACEMENT");
            File.Move(tree.R("new.txt"), tree.R(".fs-000000000001.tmp"), overwrite: true);
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries(".", TimeSpan.FromHours(1), refuseReduced: false);

        // Assert
        Assert.True(replaced);
        Assert.True(decision.IsAllowed);
        Assert.Equal(0, deleted);
        Assert.Equal("REPLACEMENT", File.ReadAllText(tree.R(".fs-000000000001.tmp")));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that, when asked, a cleanup whose folder or a removable file was reached with reduced guarantees is
    ///     refused with NetworkRefused before anything is removed, and that without the request it removes the files and
    ///     reports the reduction.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_ReducedWithRefuseReduced_RefusedNothingRemoved()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        foreach (var reducedFolder in new[] { true, false })
        {
            // Arrange: either the folder runs on the name-based fallback, or only the temporary file is reported on an
            // unknown file system (with the opt-in)
            using var tree = new TestTree();
            WriteAged(tree, "a/.fs-000000000001.tmp", TimeSpan.FromHours(2));
            var file = tree.R("a/.fs-000000000001.tmp");
            IFileSystemPrimitives primitives = reducedFolder
                ? ManagedPrimitives.Instance
                : new FaultInjectingPrimitives(platform)
                {
                    MapLocality = (real, locality) =>
                        real is not null && PathIdentity.Comparer.Equals(real, file) ? FileSystemLocality.Unknown : locality,
                };
            using var scope = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);

            // Act
            var (refusedCount, refused) = scope.Writer.DeleteStaleTemporaries("a", TimeSpan.FromHours(1), refuseReduced: true);
            var existsAfterRefusal = File.Exists(file);
            var (deleted, allowed) = scope.Writer.DeleteStaleTemporaries("a", TimeSpan.FromHours(1), refuseReduced: false);

            // Assert
            var label = $"reducedFolder={reducedFolder}";
            Assert.Equal(PathFault.NetworkRefused, refused.Fault);
            Assert.Equal(0, refusedCount);
            Assert.True(existsAfterRefusal, label);
            Assert.True(allowed.IsAllowed, label);
            Assert.True(allowed.ReducedGuarantees, label);
            Assert.Equal(1, deleted);
            Assert.False(File.Exists(file), label);
        }
    }

    /// <summary>
    ///     Validates that a refusal concerning one entry skips that entry and the cleanup continues: a temporary file whose
    ///     open is denied, one whose metadata read is denied, one whose removal is denied (as in a sticky folder), and one
    ///     that vanished before its removal are not counted, while the others are removed (deterministic fault injection).
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_EntryRefusedOrVanished_SkippedOthersRemoved()
    {
        // Arrange: five old temporaries; 1 cannot be opened, 2 cannot be read again, 3 cannot be removed, 4 vanishes
        using var tree = new TestTree();
        for (var i = 1; i <= 5; i++)
        {
            WriteAged(tree, $"out/.fs-00000000000{i}.tmp", TimeSpan.FromHours(2));
        }

        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapOpenChild = (name, result) =>
            {
                if (name != ".fs-000000000001.tmp")
                {
                    return result;
                }

                result.Handle?.Dispose();
                return new ChildResult(null, ChildStatus.AccessDenied);
            },
            DenyDeleteChild = name => name == ".fs-000000000003.tmp",
            Before = (operation, name) =>
            {
                if (operation == PrimitiveOperation.StatChild && name == ".fs-000000000002.tmp")
                {
                    throw new UnauthorizedAccessException("injected denial");
                }

                if (operation == PrimitiveOperation.DeleteChild && name == ".fs-000000000004.tmp")
                {
                    File.Delete(tree.R("out/.fs-000000000004.tmp"));
                }
            },
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("out", TimeSpan.FromHours(1), refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.Equal(
            [".fs-000000000001.tmp", ".fs-000000000002.tmp", ".fs-000000000003.tmp"],
            Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates on Windows that the in-flight temporary file of a concurrent atomic write, which its writer holds
    ///     open without delete sharing, is skipped by a cleanup with a zero age while an old leftover is removed, and that
    ///     the writer's commit then succeeds.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_TemporaryHeldByWriter_KeptOthersRemovedCommitSucceeds()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only: Linux and macOS remove a held file");

        // Arrange: an old leftover, and an atomic write in progress
        using var tree = new TestTree();
        WriteAged(tree, "out/.fs-000000000001.tmp", TimeSpan.FromHours(2));
        using var scope = tree.Open(LinkMode.Block);
        var (atomic, opened) = scope.Writer.OpenWriteAtomic("out/a.txt", refuseReduced: false);
        using var stream = atomic!;
        stream.Write("NEW"u8);
        stream.Flush();
        var held = Directory.GetFiles(tree.R("out")).Select(Path.GetFileName).Single(name => name != ".fs-000000000001.tmp");

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("out", TimeSpan.Zero, refuseReduced: false);
        var keptWhileHeld = File.Exists(tree.R("out/" + held));
        stream.Commit();

        // Assert
        Assert.True(opened.IsAllowed);
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.True(keptWhileHeld);
        Assert.Equal("NEW", File.ReadAllText(tree.R("out/a.txt")));
        Assert.Equal(["a.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates on Linux and macOS, which have no share modes, that the in-flight temporary file of a concurrent
    ///     atomic write is removed by a cleanup with a zero age, and that the writer's commit then fails with an
    ///     IOException while its destination is kept.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_TemporaryHeldByWriter_RemovedCommitFailsDestinationKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only: Windows keeps a held file");

        // Arrange: an existing destination, and an atomic write of it in progress
        using var tree = new TestTree();
        tree.Write("out/a.txt", "OLD");
        using var scope = tree.Open(LinkMode.Block);
        var (atomic, opened) = scope.Writer.OpenWriteAtomic("out/a.txt", refuseReduced: false);
        using var stream = atomic!;
        stream.Write("NEW"u8);
        stream.Flush();

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("out", TimeSpan.Zero, refuseReduced: false);
        Assert.ThrowsAny<IOException>(stream.Commit);

        // Assert
        Assert.True(opened.IsAllowed);
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.Equal("OLD", File.ReadAllText(tree.R("out/a.txt")));
        Assert.Equal(["a.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates on Linux and macOS that an old temporary file the process may not read (mode 0000) is skipped by a
    ///     cleanup, which still removes the other old temporary files (skipped when the process may read it anyway, for
    ///     example when running as root).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OutputWriter_DeleteStaleTemporaries_UnreadableTemporary_SkippedOthersRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: .fs-..1.tmp may not be read, .fs-..2.tmp may
        using var tree = new TestTree();
        WriteAged(tree, "out/.fs-000000000001.tmp", TimeSpan.FromHours(2));
        WriteAged(tree, "out/.fs-000000000002.tmp", TimeSpan.FromHours(2));
        var locked = tree.R("out/.fs-000000000001.tmp");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        Assert.SkipWhen(CanOpen(locked), "the process may read a file of mode 0000 (privileged)");
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("out", TimeSpan.FromHours(1), refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.Equal([".fs-000000000001.tmp"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that a durable atomic write (the default) flushes the temporary file before the replacement and the
    ///     destination folder after it, in every link mode.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_Durable_FlushesFileThenReplacesThenFlushesFolder()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: an existing folder, so only the write's own steps are recorded
            using var tree = new TestTree();
            tree.Folder("out");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var steps = RecordWriteSteps(primitives);
            using var scope = tree.Open(mode, primitives);

            // Act
            var decision = scope.Writer.WriteFile("out/report.txt", "NEW"u8, refuseReduced: false);

            // Assert
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.Equal(["FlushFile", "ReplaceName", "FlushFolder:" + tree.R("out")], steps);
            Assert.Equal("NEW", File.ReadAllText(tree.R("out/report.txt")));
        }
    }

    /// <summary>
    ///     Validates that a relaxed atomic write flushes neither the file nor the folder and still replaces the
    ///     destination whole, in every link mode.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_Relaxed_ReplacedWithoutFlushes()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("out/report.txt", "OLD-LONGER-CONTENT");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var steps = RecordWriteSteps(primitives);
            using var scope = tree.Open(mode, primitives, durability: Durability.Relaxed);

            // Act
            var decision = scope.Writer.WriteFile("out/report.txt", "NEW"u8, refuseReduced: false);

            // Assert
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.Equal(["ReplaceName"], steps);
            Assert.Equal("NEW", File.ReadAllText(tree.R("out/report.txt")));
            Assert.Equal(["report.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
        }
    }

    /// <summary>
    ///     Validates that, when durable (the default), a replacement at open flushes the destination's folder after the
    ///     replacement and an exclusive creation flushes it after the creation, and that a missing folder of either is
    ///     created with its parent flushed, in every link mode; the content is never flushed, as it is the caller's.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplaceAndCreateNew_Durable_FolderFlushedAfterChange()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: out/x.log exists; out/new/ is missing
            using var tree = new TestTree();
            tree.Write("out/x.log", "OLD");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var steps = RecordChangeSteps(primitives);
            using var scope = tree.Open(mode, primitives);

            // Act
            var (replaced, replacedDecision) = scope.Writer.OpenReplace("out/x.log", refuseReduced: false);
            replaced!.Dispose();
            var replaceSteps = steps.ToList();
            steps.Clear();
            var (created, createdDecision) = scope.Writer.CreateNew("out/n.txt", refuseReduced: false);
            created!.Dispose();
            var createSteps = steps.ToList();
            steps.Clear();
            var (nested, nestedDecision) = scope.Writer.CreateNew("out/new/n.txt", refuseReduced: false);
            nested!.Dispose();

            // Assert
            var label = mode.ToString();
            Assert.True(replacedDecision.IsAllowed, label);
            Assert.True(createdDecision.IsAllowed, label);
            Assert.True(nestedDecision.IsAllowed, label);
            Assert.Equal(["CreateFile", "ReplaceName", "FlushFolder:" + tree.R("out")], replaceSteps);
            Assert.Equal(["CreateFile", "FlushFolder:" + tree.R("out")], createSteps);
            Assert.Equal(
                ["CreateFolder", "FlushFolder:" + tree.R("out"), "CreateFile", "FlushFolder:" + tree.R("out/new")],
                steps);
            Assert.True(File.Exists(tree.R("out/new/n.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that, when relaxed, a replacement at open and an exclusive creation flush nothing, also when a missing
    ///     folder is created on the way.
    /// </summary>
    [Fact]
    public void OutputWriter_OpenReplaceAndCreateNew_Relaxed_NothingFlushed()
    {
        // Arrange: out/x.log exists; a/b/ is missing
        using var tree = new TestTree();
        tree.Write("out/x.log", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var steps = RecordChangeSteps(primitives);
        using var scope = tree.Open(LinkMode.Block, primitives, durability: Durability.Relaxed);

        // Act
        var (replaced, replacedDecision) = scope.Writer.OpenReplace("out/x.log", refuseReduced: false);
        replaced!.Dispose();
        var (created, createdDecision) = scope.Writer.CreateNew("out/n.txt", refuseReduced: false);
        created!.Dispose();
        var (missing, missingDecision) = scope.Writer.OpenReplace("a/b/x.log", refuseReduced: false);
        missing!.Dispose();

        // Assert
        Assert.True(replacedDecision.IsAllowed);
        Assert.True(createdDecision.IsAllowed);
        Assert.True(missingDecision.IsAllowed);
        Assert.Equal(
            ["CreateFile", "ReplaceName", "CreateFile", "CreateFolder", "CreateFolder", "CreateFile", "ReplaceName"],
            steps);
        Assert.True(File.Exists(tree.R("a/b/x.log")));
    }

    /// <summary>
    ///     Validates that a durable exclusive creation whose folder flush fails reports the failure, keeps the new file,
    ///     and closes its handle.
    /// </summary>
    [Fact]
    public void OutputWriter_CreateNew_DurableFolderFlushFails_ThrowsFileKeptHandleClosed()
    {
        // Arrange: every folder flush fails
        using var tree = new TestTree();
        tree.Folder("out");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, _) =>
            {
                if (operation == PrimitiveOperation.FlushFolder)
                {
                    throw new IOException("flush failed");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var created = Assert.Throws<IOException>(() => scope.Writer.CreateNew("out/n.txt", refuseReduced: false));
        var replaced = Assert.Throws<IOException>(() => scope.Writer.OpenReplace("out/n.txt", refuseReduced: false));

        // Assert: both changes happened before the flush; no handle leaks
        Assert.Equal("flush failed", created.Message);
        Assert.Equal("flush failed", replaced.Message);
        Assert.Equal(["n.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a durable atomic write whose folder flush fails after the replacement reports the failure, with
    ///     the destination already holding the new content, no temporary file left, and no handle leaked.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_DurableFolderFlushFails_ThrowsDestinationReplacedNoLeak()
    {
        // Arrange: an existing destination; every folder flush fails
        using var tree = new TestTree();
        tree.Write("out/f.txt", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, _) =>
            {
                if (operation == PrimitiveOperation.FlushFolder)
                {
                    throw new IOException("flush failed");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var failure = Assert.Throws<IOException>(() => scope.Writer.WriteFile("out/f.txt", "NEW"u8, refuseReduced: false));

        // Assert: the replacement ran before the flush; nothing else is left behind and no handle leaks
        Assert.Equal("flush failed", failure.Message);
        Assert.Equal("NEW", File.ReadAllText(tree.R("out/f.txt")));
        Assert.Equal(["f.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a durable replacement that keeps the destination's permission bits applies them before the
    ///     content flush, so the flush also covers the kept mode, both for a whole-file write and for the commit of an
    ///     atomic write stream.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OutputWriter_WriteFileAndPublish_DurableKeptMode_PermissionsSetBeforeFileFlush()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange: two existing destinations with a mode to keep; the permission and flush steps are recorded
        using var tree = new TestTree();
        tree.Write("out/whole.txt", "OLD");
        tree.Write("out/streamed.txt", "OLD");
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(tree.R("out/whole.txt"), mode);
        File.SetUnixFileMode(tree.R("out/streamed.txt"), mode);
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var steps = new List<string>();
        primitives.Before = (operation, _) =>
        {
            if (operation is PrimitiveOperation.SetPermissions or PrimitiveOperation.FlushFile or PrimitiveOperation.ReplaceName)
            {
                steps.Add(operation.ToString());
            }
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act: a whole-file write, then a streamed write committed through Publish
        var whole = scope.Writer.WriteFile("out/whole.txt", "NEW"u8, refuseReduced: false);
        var wholeSteps = steps.ToList();
        steps.Clear();
        var (stream, opened) = scope.Writer.OpenWriteAtomic("out/streamed.txt", refuseReduced: false);
        using (stream)
        {
            stream!.Write("NEW"u8);
            stream.Commit();
        }

        // Assert: the kept mode is set before the file flush, and both happen before the replacement
        Assert.True(whole.IsAllowed);
        Assert.True(opened.IsAllowed);
        Assert.Equal(["SetPermissions", "FlushFile", "ReplaceName"], wholeSteps);
        Assert.Equal(["SetPermissions", "FlushFile", "ReplaceName"], steps);
        Assert.Equal(mode, File.GetUnixFileMode(tree.R("out/whole.txt")));
        Assert.Equal(mode, File.GetUnixFileMode(tree.R("out/streamed.txt")));
    }

    /// <summary>
    ///     Validates the rename a move asks the primitives for: a free destination is an exclusive move (never replaces), an
    ///     existing file or link name with overwrite is a replacing move, a destination that exists without overwrite is
    ///     refused before the primitives are asked, and the entry moved is the one decided on (its metadata is read
    ///     without following a link).
    /// </summary>
    [Fact]
    public void OutputWriter_Move_FreeAndExistingDestination_ExclusiveOrReplacingRename()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt", "A");
            tree.Write("b.txt", "B");
            tree.Write("old.txt", "OLD");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives);

            // Act
            var free = scope.Writer.Move("a.txt", "free.txt", overwrite: false, refuseReduced: false);
            var refused = scope.Writer.Move("b.txt", "old.txt", overwrite: false, refuseReduced: false);
            var replaced = scope.Writer.Move("b.txt", "old.txt", overwrite: true, refuseReduced: false);
            var overwriteFree = scope.Writer.Move("free.txt", "second-free.txt", overwrite: true, refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.True(free.IsAllowed, label);
            Assert.Equal(PathFault.Exists, refused.Fault);
            Assert.True(replaced.IsAllowed, label);
            Assert.True(overwriteFree.IsAllowed, label);
            Assert.Equal(
                [("a.txt", "free.txt", false), ("b.txt", "old.txt", true), ("free.txt", "second-free.txt", false)],
                primitives.MoveCalls.Select(call => (call.Source, call.Destination, call.Replace)));
            Assert.Equal("B", File.ReadAllText(tree.R("old.txt")));
            Assert.Equal("A", File.ReadAllText(tree.R("second-free.txt")));
            Assert.False(File.Exists(tree.R("b.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that, when durable, both folders of a move are flushed after the rename (once when it is one folder),
    ///     that a move to missing folders creates them (and flushes their parents) before the rename, and that, when
    ///     relaxed, nothing is flushed.
    /// </summary>
    [Fact]
    public void OutputWriter_Move_DurableAndRelaxed_FlushesBothFoldersOnceWhenOneFolder()
    {
        foreach (var durability in Enum.GetValues<Durability>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/f.txt");
            tree.Write("a/g.txt");
            tree.Folder("b");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var steps = new List<string>();
            primitives.Before = (operation, argument) =>
            {
                if (operation is PrimitiveOperation.CreateFolder or PrimitiveOperation.MoveName)
                {
                    steps.Add($"{operation}:{argument}");
                }
                else if (operation == PrimitiveOperation.FlushFolder)
                {
                    steps.Add("FlushFolder:" + argument);
                }
            };
            using var scope = tree.Open(LinkMode.Block, primitives, durability: durability);

            // Act
            scope.Writer.Move("a/f.txt", "b/f.txt", overwrite: false, refuseReduced: false);
            var between = steps.ToList();
            steps.Clear();
            scope.Writer.Move("a/g.txt", "a/h.txt", overwrite: false, refuseReduced: false);
            var sameFolder = steps.ToList();
            steps.Clear();
            scope.Writer.Move("a/h.txt", "c/d/h.txt", overwrite: false, refuseReduced: false);
            var creating = steps.ToList();

            // Assert
            var durable = durability == Durability.Durable;
            Assert.Equal(durable ? ["MoveName:f.txt", "FlushFolder:" + tree.R("a"), "FlushFolder:" + tree.R("b")] : ["MoveName:f.txt"], between);
            Assert.Equal(durable ? ["MoveName:h.txt", "FlushFolder:" + tree.R("a")] : ["MoveName:h.txt"], sameFolder);
            Assert.Equal(
                durable
                    ? ["CreateFolder:c", "FlushFolder:" + tree.Root, "CreateFolder:d", "FlushFolder:" + tree.R("c"), "MoveName:h.txt", "FlushFolder:" + tree.R("a"), "FlushFolder:" + tree.R("c/d")]
                    : ["CreateFolder:c", "CreateFolder:d", "MoveName:h.txt"],
                creating);
            Assert.True(File.Exists(tree.R("c/d/h.txt")), durability.ToString());
        }
    }

    /// <summary>
    ///     Validates that a move refused by a decision creates no folder and renames nothing, however it is refused (a link in the block
    ///     mode, an existing destination, a missing source, a folder into itself), and that an allowed move to missing
    ///     folders creates them before the rename and not before the decision.
    /// </summary>
    [Fact]
    public void OutputWriter_Move_Refused_CreatesNoFolderAndRenamesNothing()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "F");
        tree.Write("folder/inner.txt", "I");
        tree.FolderLink("link", tree.Outside);
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var steps = new List<string>();
        primitives.Before = (operation, argument) =>
        {
            if (operation is PrimitiveOperation.CreateFolder or PrimitiveOperation.MoveName)
            {
                steps.Add($"{operation}:{argument}");
            }
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var link = scope.Writer.Move("link", "new/a/x", overwrite: false, refuseReduced: false);
        var missing = scope.Writer.Move("missing.txt", "new/a/x", overwrite: false, refuseReduced: false);
        var itself = scope.Writer.Move("folder", "folder/new/a/x", overwrite: false, refuseReduced: false);
        var refusedSteps = steps.ToList();
        var createdByRefusals = Directory.Exists(tree.R("new")) || Directory.Exists(tree.R("folder/new"));
        var allowed = scope.Writer.Move("f.txt", "new/a/x.txt", overwrite: false, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.LinkRefused, link.Fault);
        Assert.Equal(PathFault.NotFound, missing.Fault);
        Assert.Equal(PathFault.Unsupported, itself.Fault);
        Assert.Empty(refusedSteps);
        Assert.False(createdByRefusals);
        Assert.True(allowed.IsAllowed);
        Assert.Equal(["CreateFolder:new", "CreateFolder:a", "MoveName:x.txt"], steps);
        Assert.Equal("F", File.ReadAllText(tree.R("new/a/x.txt")));
    }

    /// <summary>
    ///     Validates that a deletion hands the primitives the metadata its decision was made on, and that a name that no
    ///     longer holds that entry (the primitives report <see cref="ChangeStatus.Changed"/>) is refused with
    ///     <see cref="PathFault.Changed"/> and removes nothing, while the other outcomes keep their decisions.
    /// </summary>
    [Fact]
    public void OutputWriter_Delete_Changed_RefusedChangedNothingRemoved()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "F");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            ForceDeleteNameStatus = ChangeStatus.Changed,
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var changed = scope.Writer.Delete("f.txt", refuseReduced: false);
        primitives.ForceDeleteNameStatus = ChangeStatus.NotFound;
        var notFound = scope.Writer.Delete("f.txt", refuseReduced: false);
        primitives.ForceDeleteNameStatus = ChangeStatus.IsFolder;
        var folder = scope.Writer.Delete("f.txt", refuseReduced: false);
        primitives.ForceDeleteNameStatus = ChangeStatus.AccessDenied;
        var denied = Assert.Throws<UnauthorizedAccessException>(() => scope.Writer.Delete("f.txt", refuseReduced: false));
        primitives.ForceDeleteNameStatus = null;
        var arguments = primitives.DeleteNameArguments.ToList();

        // Assert
        Assert.Equal(PathFault.Changed, changed.Fault);
        Assert.Equal(PathFault.NotFound, notFound.Fault);
        Assert.Equal(PathFault.NotRegularFile, folder.Fault);
        Assert.Contains("'f.txt'", denied.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(tree.R("f.txt")));
        Assert.All(arguments, call => Assert.Equal(("f.txt", EntryKind.File), (call.Name, call.Expected.Kind)));
        Assert.Equal(4, arguments.Count);
    }

    /// <summary>
    ///     Validates that a move hands the primitives the metadata of the source it decided on, and the metadata of the
    ///     destination only when it replaces it (an exclusive move to a free name gets none).
    /// </summary>
    [Fact]
    public void OutputWriter_Move_PassesDecidedEntriesToMoveName()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.Write("b.txt", "B");
        tree.Write("old.txt", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives);
        using var root = FileSystemPrimitives.ForCurrentPlatform().OpenRoot(tree.Root);
        var aIdentity = FileSystemPrimitives.ForCurrentPlatform().StatChild(root, "a.txt")!.Identity;
        var bIdentity = FileSystemPrimitives.ForCurrentPlatform().StatChild(root, "b.txt")!.Identity;
        var oldIdentity = FileSystemPrimitives.ForCurrentPlatform().StatChild(root, "old.txt")!.Identity;

        // Act
        var free = scope.Writer.Move("a.txt", "free.txt", overwrite: false, refuseReduced: false);
        var replaced = scope.Writer.Move("b.txt", "old.txt", overwrite: true, refuseReduced: false);
        var calls = primitives.MoveArguments.ToList();

        // Assert
        Assert.True(free.IsAllowed);
        Assert.True(replaced.IsAllowed);
        Assert.Equal(2, calls.Count);
        Assert.Equal(aIdentity, calls[0].Source.Identity);
        Assert.Null(calls[0].Replacing);
        Assert.Equal(bIdentity, calls[1].Source.Identity);
        Assert.Equal(oldIdentity, calls[1].Replacing!.Identity);
        Assert.Equal(EntryKind.File, calls[1].Replacing!.Kind);
    }

    /// <summary>
    ///     Validates the owner rule that no operation destroys a root (decision C16) for the deletions and the writes of
    ///     the writer: the file of a file root, reached through a folder root, is Denied by identity for Delete (also by a
    ///     hard-link name, with hard links allowed) before the primitives are asked to remove anything, for DeleteIf
    ///     before the predicate runs, and for every replacing write before a temporary file is created; another file of
    ///     the folder is unaffected.
    /// </summary>
    [Fact]
    public void OutputWriter_Delete_DeleteIf_Writes_FileRootLeaf_DeniedByIdentityNothingChanged()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: f/leaf.txt is a file root and also under the folder root; hl.txt is a second name of it
            using var tree = new TestTree();
            tree.Write("f/leaf.txt", "LEAF");
            tree.Write("f/other.txt", "OTHER");
            tree.HardLink("hl.txt", tree.R("f/leaf.txt"));
            var operations = new List<string>();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                Before = (operation, name) =>
                {
                    if (operation is PrimitiveOperation.DeleteName or PrimitiveOperation.DeleteChild or PrimitiveOperation.CreateFile or PrimitiveOperation.MoveName)
                    {
                        operations.Add($"{operation}:{name}");
                    }
                },
            };
            using var scope = tree.OpenRoots(mode, [tree.Root, tree.R("f/leaf.txt")], primitives, allowHardLinks: true);
            var calls = 0;

            // Act
            var delete = scope.Writer.Delete("f/leaf.txt", refuseReduced: false);
            var deleteHardLink = scope.Writer.Delete("hl.txt", refuseReduced: false);
            var (deleted, deleteIf) = scope.Writer.DeleteIf("f/leaf.txt", _ => { calls++; return true; }, refuseReduced: false);
            var write = scope.Writer.WriteFile("f/leaf.txt", "NEW"u8, refuseReduced: false);
            var open = scope.Writer.OpenWriteAtomic("f/leaf.txt", refuseReduced: false);
            var replace = scope.Writer.OpenReplace("f/leaf.txt", refuseReduced: false);
            var other = scope.Writer.Delete("f/other.txt", refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(PathFault.Denied, delete.Fault);
            Assert.Equal(PathFault.Denied, deleteHardLink.Fault);
            Assert.False(deleted, label);
            Assert.Equal(PathFault.Denied, deleteIf.Fault);
            Assert.Equal(0, calls);
            Assert.Equal(PathFault.Denied, write.Fault);
            Assert.Equal(PathFault.Denied, open.Decision.Fault);
            Assert.Equal(PathFault.Denied, replace.Decision.Fault);
            Assert.True(other.IsAllowed, label);
            Assert.Equal(["DeleteName:other.txt"], operations);
            Assert.Equal("LEAF", File.ReadAllText(tree.R("f/leaf.txt")));
        }
    }

    /// <summary>
    ///     Validates that the stale-temporary cleanup skips a candidate that is the file of a file root, by identity, and
    ///     removes the other stale temporary file.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_FileRootLeaf_Skipped()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("g/.fs-0123456789ab.tmp", "ROOT");
        tree.Write("g/.fs-0123456789ac.tmp", "STALE");
        foreach (var name in new[] { ".fs-0123456789ab.tmp", ".fs-0123456789ac.tmp" })
        {
            File.SetLastWriteTimeUtc(tree.R("g/" + name), DateTime.UtcNow.AddHours(-2));
        }

        using var scope = tree.OpenRoots(LinkMode.Within, [tree.Root, tree.R("g/.fs-0123456789ab.tmp")]);

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("g", TimeSpan.FromHours(1), refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.Equal("ROOT", File.ReadAllText(tree.R("g/.fs-0123456789ab.tmp")));
        Assert.False(File.Exists(tree.R("g/.fs-0123456789ac.tmp")));
    }

    /// <summary>
    ///     Validates the qualified claim about folders: a move refused by a decision creates none (see the test above), but
    ///     a failure of the rename itself (here forced after the walk created the folders) leaves the destination folders
    ///     it created, as a write and <c>CreateFolder</c> can, and moves nothing.
    /// </summary>
    [Fact]
    public void OutputWriter_Move_RenameFails_DestinationFoldersRemain()
    {
        foreach (var status in new[] { ChangeStatus.Exists, ChangeStatus.CrossDevice, ChangeStatus.Changed })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt", "F");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                ForceMoveStatus = status,
            };
            using var scope = tree.Open(LinkMode.Within, primitives);

            // Act
            var decision = scope.Writer.Move("f.txt", "new/a/x.txt", overwrite: false, refuseReduced: false);

            // Assert
            Assert.False(decision.IsAllowed, status.ToString());
            Assert.True(Directory.Exists(tree.R("new/a")), status.ToString());
            Assert.True(File.Exists(tree.R("f.txt")), status.ToString());
            Assert.False(File.Exists(tree.R("new/a/x.txt")), status.ToString());
        }
    }

    /// <summary>
    ///     Validates how the outcomes of the operating system's rename become decisions: a name taken in between is Exists
    ///     (never replaced), a vanished source or folder is Changed, another file system is MountCrossing, an invalid
    ///     target is Unsupported, an entry that is not the one decided on is Changed, and a denial is an
    ///     UnauthorizedAccessException naming the source (the outcomes are forced; nothing is moved).
    /// </summary>
    [Fact]
    public void OutputWriter_Move_RenameOutcomes_MappedToDecisionsOrExceptions()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "F");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives);
        PathDecision Forced(ChangeStatus status)
        {
            primitives.ForceMoveStatus = status;
            return scope.Writer.Move("f.txt", "g.txt", overwrite: false, refuseReduced: false);
        }

        // Act
        var exists = Forced(ChangeStatus.Exists);
        var notFound = Forced(ChangeStatus.NotFound);
        var crossDevice = Forced(ChangeStatus.CrossDevice);
        var invalid = Forced(ChangeStatus.InvalidTarget);
        var changed = Forced(ChangeStatus.Changed);
        var denied = Assert.Throws<UnauthorizedAccessException>(() => Forced(ChangeStatus.AccessDenied));

        // Assert
        Assert.Equal(PathFault.Exists, exists.Fault);
        Assert.Equal(PathFault.Changed, notFound.Fault);
        Assert.Equal(PathFault.MountCrossing, crossDevice.Fault);
        Assert.Equal(PathFault.Unsupported, invalid.Fault);
        Assert.Equal(PathFault.Changed, changed.Fault);
        Assert.Contains("'f.txt'", denied.Message, StringComparison.Ordinal);
        Assert.Equal("F", File.ReadAllText(tree.R("f.txt")));
        Assert.False(File.Exists(tree.R("g.txt")));
    }

    /// <summary>
    ///     Validates the arguments of a move: a null source or destination throws, and a move whose gates refuse (an
    ///     outside destination) is refused before the source is read.
    /// </summary>
    [Fact]
    public void OutputWriter_Move_NullArgumentsAndOutsideDestination_ThrowOrRefuseBeforeAnyRead()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "F");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var reads = 0;
        primitives.Before = (operation, _) =>
        {
            if (operation is PrimitiveOperation.StatChild or PrimitiveOperation.OpenChild)
            {
                reads++;
            }
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var nullSource = Assert.Throws<ArgumentNullException>(() => scope.Writer.Move(null!, "x", false, false));
        var nullDestination = Assert.Throws<ArgumentNullException>(() => scope.Writer.Move("f.txt", null!, false, false));
        var outside = scope.Writer.Move("f.txt", tree.O("g.txt"), overwrite: false, refuseReduced: false);

        // Assert
        Assert.NotNull(nullSource);
        Assert.NotNull(nullDestination);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.Equal(0, reads);
        Assert.True(File.Exists(tree.R("f.txt")));
    }

    /// <summary>
    ///     Records the creations, replacements, and folder flushes of a change, in order: "CreateFile", "CreateFolder",
    ///     "ReplaceName", and "FlushFolder:" with the real path of the flushed folder.
    /// </summary>
    /// <param name="primitives">The primitives to observe.</param>
    /// <returns>The list the steps are appended to.</returns>
    private static List<string> RecordChangeSteps(FaultInjectingPrimitives primitives)
    {
        var steps = new List<string>();
        primitives.Before = (operation, argument) =>
        {
            switch (operation)
            {
                case PrimitiveOperation.CreateFile:
                case PrimitiveOperation.CreateFolder:
                case PrimitiveOperation.ReplaceName:
                case PrimitiveOperation.FlushFile:
                    steps.Add(operation.ToString());
                    break;
                case PrimitiveOperation.FlushFolder:
                    steps.Add("FlushFolder:" + argument);
                    break;
                default:
                    break;
            }
        };
        return steps;
    }

    /// <summary>
    ///     Records the flushes and replacements of a write, in order: "FlushFile", "ReplaceName", and "FlushFolder:" with
    ///     the real path of the flushed folder.
    /// </summary>
    /// <param name="primitives">The primitives to observe.</param>
    /// <returns>The list the steps are appended to.</returns>
    private static List<string> RecordWriteSteps(FaultInjectingPrimitives primitives)
    {
        var steps = new List<string>();
        primitives.Before = (operation, argument) =>
        {
            switch (operation)
            {
                case PrimitiveOperation.FlushFile:
                case PrimitiveOperation.ReplaceName:
                    steps.Add(operation.ToString());
                    break;
                case PrimitiveOperation.FlushFolder:
                    steps.Add("FlushFolder:" + argument);
                    break;
                default:
                    break;
            }
        };
        return steps;
    }

    /// <summary>
    ///     Writes a root-relative file and dates its last write a given time ago (a negative age dates it in the future).
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="relative">The root-relative path.</param>
    /// <param name="age">How long ago the file was written last.</param>
    private static void WriteAged(TestTree tree, string relative, TimeSpan age)
    {
        tree.Write(relative);
        File.SetLastWriteTimeUtc(tree.R(relative), DateTime.UtcNow - age);
    }

    /// <summary>
    ///     Decides whether the process may open a file for reading despite its permissions (for example as root).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>True when the file could be opened.</returns>
    private static bool CanOpen(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Validates that a name operation on a denied name is Denied whether or not the name exists (no existence oracle
    ///     at the final name): the deletion of a missing denied name is Denied and not NotFound, the entry of a denied
    ///     name is never read or removed, a folder deletion and a creation of a folder or file at a denied name create or
    ///     remove nothing, while a missing name that is not denied is NotFound.
    /// </summary>
    [Fact]
    public void OutputWriter_Delete_DeniedMissingName_DeniedNotNotFound()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("docs/Key.pem", "KEY");
            tree.Folder("docs/secrets/empty");
            using var scope = tree.Open(mode, denyPatterns: ["**/*.pem", "docs/secrets"]);
            var ran = false;

            // Act
            var existing = scope.Writer.Delete("docs/Key.pem", refuseReduced: false);
            var missing = scope.Writer.Delete("docs/none.pem", refuseReduced: false);
            var notDenied = scope.Writer.Delete("docs/none.txt", refuseReduced: false);
            var conditional = scope.Writer.DeleteIf("docs/Key.pem", _ => ran = true, refuseReduced: false);
            var emptyFolder = scope.Writer.DeleteEmptyFolder("docs/secrets", refuseReduced: false);
            var createdFile = scope.Writer.CreateNew("docs/new.pem", refuseReduced: false);
            var createdFolder = scope.Writer.CreateFolder("docs/secrets", refuseReduced: false);
            var existingFolder = scope.Writer.CreateFolder("docs/secrets/empty", refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(PathFault.Denied, existing.Fault);
            Assert.Equal(PathFault.Denied, missing.Fault);
            Assert.Equal(PathFault.NotFound, notDenied.Fault);
            Assert.False(conditional.Deleted);
            Assert.Equal(PathFault.Denied, conditional.Decision.Fault);
            Assert.False(ran, label);
            Assert.Equal(PathFault.Denied, emptyFolder.Fault);
            Assert.Null(createdFile.Stream);
            Assert.Equal(PathFault.Denied, createdFile.Decision.Fault);
            Assert.False(createdFolder.Created);
            Assert.Equal(PathFault.Denied, createdFolder.Decision.Fault);
            Assert.Equal(PathFault.Denied, existingFolder.Decision.Fault);
            Assert.Equal("KEY", File.ReadAllText(tree.R("docs/Key.pem")));
            Assert.False(File.Exists(tree.R("docs/new.pem")), label);
            Assert.True(Directory.Exists(tree.R("docs/secrets/empty")), label);
        }
    }

    /// <summary>
    ///     Validates that a write to a denied name is Denied before any temporary file or folder is made, for a
    ///     replacement, an atomic stream, a replacing stream, and a write below a missing denied folder: the folder holds
    ///     nothing new afterwards and the previous content is kept.
    /// </summary>
    [Fact]
    public void OutputWriter_WriteFile_DeniedName_NothingCreatedPreviousKept()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("out/Key.pem", "OLD");
            tree.Folder("out/ok");
            using var scope = tree.Open(mode, denyPatterns: ["**/*.pem", "vault"]);

            // Act
            var write = scope.Writer.WriteFile("out/Key.pem", "NEW"u8, refuseReduced: false);
            var fresh = scope.Writer.WriteFile("out/fresh.pem", "NEW"u8, refuseReduced: false);
            var atomic = scope.Writer.OpenWriteAtomic("out/Key.pem", refuseReduced: false);
            var replace = scope.Writer.OpenReplace("out/Key.pem", refuseReduced: false);
            var vault = scope.Writer.WriteFile("vault/a/b/f.txt", "NEW"u8, refuseReduced: false);
            var control = scope.Writer.WriteFile("out/ok/f.txt", "NEW"u8, refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(PathFault.Denied, write.Fault);
            Assert.Equal(PathFault.Denied, fresh.Fault);
            Assert.Null(atomic.Stream);
            Assert.Equal(PathFault.Denied, atomic.Decision.Fault);
            Assert.Null(replace.Stream);
            Assert.Equal(PathFault.Denied, replace.Decision.Fault);
            Assert.Equal(PathFault.Denied, vault.Fault);
            Assert.True(control.IsAllowed, label);
            Assert.Equal("OLD", File.ReadAllText(tree.R("out/Key.pem")));
            Assert.False(Directory.Exists(tree.R("vault")), label);
            Assert.Equal(["Key.pem", "ok"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///     Validates that a move is Denied before any folder is created or anything is renamed, at both ends and for the
    ///     chain of folders still to be created, and that a folder move whose subtree holds a denied entry is refused with
    ///     the folder left where it was; a move between allowed names is made.
    /// </summary>
    [Fact]
    public void OutputWriter_Move_DeniedEnds_NothingCreatedNothingMoved()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("docs/public.md", "P");
            tree.Write("docs/secrets/key.txt", "K");
            tree.Write("proj/.git/HEAD", "H");
            tree.Write("proj/src/a.cs", "A");
            using var scope = tree.Open(mode, denyPatterns: ["docs/secrets/**", "**/.git"]);

            // Act
            var into = scope.Writer.Move("docs/public.md", "docs/secrets/public.md", overwrite: false, refuseReduced: false);
            var intoChain = scope.Writer.Move("docs/public.md", "docs/secrets/a/b/public.md", overwrite: false, refuseReduced: false);
            var outOf = scope.Writer.Move("docs/secrets/key.txt", "docs/key.txt", overwrite: false, refuseReduced: false);
            var anchorShift = scope.Writer.Move("docs", "pub", overwrite: false, refuseReduced: false);
            var holder = scope.Writer.Move("proj", "proj2", overwrite: false, refuseReduced: false);
            var intoGit = scope.Writer.Move("proj/src/a.cs", "proj/.git/a.cs", overwrite: false, refuseReduced: false);
            var allowed = scope.Writer.Move("proj/src", "proj/lib", overwrite: false, refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(PathFault.Denied, into.Fault);
            Assert.Equal(PathFault.Denied, intoChain.Fault);
            Assert.Equal(PathFault.Denied, outOf.Fault);
            Assert.Equal(PathFault.Denied, anchorShift.Fault);
            Assert.Equal(PathFault.Denied, holder.Fault);
            Assert.Equal(PathFault.Denied, intoGit.Fault);
            Assert.True(allowed.IsAllowed, label);
            Assert.False(Directory.Exists(tree.R("docs/secrets/a")), label);
            Assert.Equal("P", File.ReadAllText(tree.R("docs/public.md")));
            Assert.Equal("K", File.ReadAllText(tree.R("docs/secrets/key.txt")));
            Assert.Equal("H", File.ReadAllText(tree.R("proj/.git/HEAD")));
            Assert.Equal("A", File.ReadAllText(tree.R("proj/lib/a.cs")));
            Assert.False(Directory.Exists(tree.R("pub")), label);
            Assert.False(Directory.Exists(tree.R("proj2")), label);
        }
    }

    /// <summary>
    ///     Validates that the cleanup of stale temporary files skips a candidate whose real path a deny pattern matches
    ///     (and never removes it) while removing the others, and that cleaning a denied folder is Denied.
    /// </summary>
    [Fact]
    public void OutputWriter_DeleteStaleTemporaries_DeniedCandidateSkipped_DeniedFolderRefused()
    {
        // Arrange: two stale temporary files, one denied by its exact name, and a denied folder with one
        using var tree = new TestTree();
        tree.Write("out/.fs-aaaaaaaaaaaa.tmp");
        tree.Write("out/.fs-bbbbbbbbbbbb.tmp");
        tree.Write("vault/.fs-cccccccccccc.tmp");
        using var scope = tree.Open(LinkMode.Within, denyPatterns: ["out/.fs-aaaaaaaaaaaa.tmp", "vault"]);

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("out", TimeSpan.Zero, refuseReduced: false);
        var (vaultDeleted, vaultDecision) = scope.Writer.DeleteStaleTemporaries("vault", TimeSpan.Zero, refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.True(File.Exists(tree.R("out/.fs-aaaaaaaaaaaa.tmp")));
        Assert.False(File.Exists(tree.R("out/.fs-bbbbbbbbbbbb.tmp")));
        Assert.Equal(0, vaultDeleted);
        Assert.Equal(PathFault.Denied, vaultDecision.Fault);
        Assert.True(File.Exists(tree.R("vault/.fs-cccccccccccc.tmp")));
    }

    /// <summary>
    ///     Lists every entry below a folder with the content of each file, to prove that nothing was changed.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The snapshot.</returns>
    private static string Snapshot(string folder) => string.Join(
        ";",
        Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(entry => Path.GetRelativePath(folder, entry) + (File.Exists(entry) ? "=" + File.ReadAllText(entry) : "/")));
}
