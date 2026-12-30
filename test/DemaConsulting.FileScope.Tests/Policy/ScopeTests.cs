namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the Scope unit: creation and fail-closed decisions, and every operation in every link mode over real
///     temporary trees, with the throwing and decision-returning forms.
/// </summary>
public class ScopeTests
{
    /// <summary>
    ///     Validates that a trusted scope follows links, enforces no roots, is writable, and reports race safety, and that a
    ///     contained scope defaults to the block mode and captures its roots as real paths.
    /// </summary>
    [Fact]
    public void Scope_Create_TrustedAndContainedFactories_DefaultsApplied()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        using var trusted = Scope.Trusted(tree.Root);
        using var contained = Scope.Contained(tree.Base, ["root"]);
        using var fromOptions = Scope.Create(new ScopeOptions { BaseDirectory = tree.Root });

        // Assert
        Assert.Equal(LinkMode.Follow, trusted.LinkMode);
        Assert.False(trusted.IsContained);
        Assert.False(trusted.IsReadOnly);
        Assert.True(trusted.HasRaceSafety);
        Assert.Empty(trusted.Roots);
        Assert.Equal(tree.Root, trusted.BaseDirectory);
        Assert.Equal(LinkMode.Block, contained.LinkMode);
        Assert.True(contained.IsContained);
        Assert.Equal([tree.Root], contained.Roots);
        Assert.Equal(LinkMode.Follow, fromOptions.LinkMode);
    }

    /// <summary>
    ///     Validates that invalid options are refused before any root is held: a relative base, roots in the follow mode, no
    ///     roots in a contained mode, an undefined link mode, a missing root, and null arguments.
    /// </summary>
    [Fact]
    public void Scope_Create_InvalidOptions_Refused()
    {
        // Arrange
        using var tree = new TestTree();

        // Act / Assert
        Assert.Equal(PathFault.Unsupported, Assert.Throws<PathException>(() => Scope.Trusted("relative")).Fault);
        Assert.Equal(PathFault.InvalidOption, Assert.Throws<PathException>(() => Scope.Create(
            new ScopeOptions { BaseDirectory = tree.Root, Roots = [tree.Root] })).Fault);
        Assert.Equal(PathFault.InvalidOption, Assert.Throws<PathException>(() => Scope.Contained(tree.Root, [])).Fault);
        Assert.Equal(PathFault.InvalidOption, Assert.Throws<PathException>(() => Scope.Create(
            new ScopeOptions { BaseDirectory = tree.Root, LinkMode = (LinkMode)42, Roots = [tree.Root] })).Fault);
        Assert.Equal(PathFault.NotFound, Assert.Throws<PathException>(() => Scope.Contained(tree.Root, ["missing"])).Fault);
        Assert.Throws<ArgumentNullException>(() => Scope.Create(null!));
        Assert.Throws<ArgumentNullException>(() => Scope.Contained(tree.Root, null!));
    }

    /// <summary>
    ///     Validates that an undefined durability is refused with InvalidOption and a hint naming the valid values, in
    ///     the follow and a contained mode.
    /// </summary>
    [Fact]
    public void Scope_Create_UndefinedDurability_RefusedInvalidOption()
    {
        // Arrange
        using var tree = new TestTree();
        var options = new ScopeOptions { BaseDirectory = tree.Root, Durability = (Durability)7 };

        // Act
        var trusted = Assert.Throws<PathException>(() => Scope.Create(options));
        var contained = Assert.Throws<PathException>(
            () => Scope.Create(options with { LinkMode = LinkMode.Block, Roots = [tree.Root] }));

        // Assert
        Assert.Equal(PathFault.InvalidOption, trusted.Fault);
        Assert.Equal("7", trusted.Input);
        Assert.Equal("use durable or relaxed", trusted.Hint);
        Assert.Equal(PathFault.InvalidOption, contained.Fault);
    }

    /// <summary>
    ///     Validates that a scope reports the durability of its options (durable by default, also for the trusted and
    ///     contained factories) and that both durabilities write an output whole.
    /// </summary>
    [Fact]
    public void Scope_Durability_FromOptions_Reported()
    {
        // Arrange
        using var tree = new TestTree();
        using var trusted = Scope.Trusted(tree.Root);
        using var contained = Scope.Contained(tree.Base, [tree.Root]);
        using var relaxed = tree.OpenScope(LinkMode.Within, durability: Durability.Relaxed);

        // Act
        relaxed.WriteAllText("r.txt", "RELAXED");
        trusted.WriteAllText("d.txt", "DURABLE");

        // Assert
        Assert.Equal(Durability.Durable, trusted.Durability);
        Assert.Equal(Durability.Durable, contained.Durability);
        Assert.Equal(Durability.Relaxed, relaxed.Durability);
        Assert.Equal("RELAXED", File.ReadAllText(tree.R("r.txt")));
        Assert.Equal("DURABLE", File.ReadAllText(tree.R("d.txt")));
    }

    /// <summary>
    ///     Validates that a contained scope fails closed on primitives that lack any race-safe operation, including only the
    ///     write operations, unless reduced guarantees are accepted, when it uses the name-based managed primitives and
    ///     reports no race safety; the follow mode needs no race safety.
    /// </summary>
    [Fact]
    public void Scope_Create_PrimitivesWithoutRaceSafety_FailsClosedUnlessAccepted()
    {
        // Arrange: primitives with race-safe reads but no relative writes
        using var tree = new TestTree();
        var readsOnly = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.RaceSafeRead };
        var options = new ScopeOptions { BaseDirectory = tree.Base, LinkMode = LinkMode.Within, Roots = ["root"] };

        // Act
        var refused = Assert.Throws<PathException>(() => Scope.Create(options, readsOnly));
        var blocked = Assert.Throws<PathException>(() => Scope.Create(options with { LinkMode = LinkMode.Block }, readsOnly));
        using var accepted = Scope.Create(options with { AcceptReducedGuarantees = true }, readsOnly);
        using var trusted = Scope.Create(new ScopeOptions { BaseDirectory = tree.Root }, FileSystemPrimitives.ForCurrentPlatform());

        // Assert
        Assert.Equal(PathFault.Unsupported, refused.Fault);
        Assert.Equal(PathFault.Unsupported, blocked.Fault);
        Assert.Same(ManagedPrimitives.Instance, accepted.RootSet.Primitives);
        Assert.False(accepted.HasRaceSafety);
        Assert.True(accepted.IsContained);
        Assert.True(trusted.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that a contained root that is not on a known local file system is refused with NetworkRefused, naming
    ///     the root as given and closing every root already opened, unless reduced guarantees are accepted, when the scope
    ///     reports no race safety and marks every operation as reduced.
    /// </summary>
    [Fact]
    public void Scope_Create_RootNotLocal_NetworkRefusedUnlessAccepted()
    {
        // Arrange: a local root and a root reported on an unknown file system
        using var tree = new TestTree();
        tree.Write("f.txt");
        Directory.CreateDirectory(tree.O("remote"));
        var remote = tree.O("remote");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) => string.Equals(real, remote, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        var options = new ScopeOptions { BaseDirectory = tree.Base, LinkMode = LinkMode.Within, Roots = ["root", "outside/remote"] };

        // Act
        var error = Assert.Throws<PathAccessException>(() => Scope.Create(options, primitives));
        var leaked = primitives.Leaked();
        using var accepted = Scope.Create(options with { AcceptReducedGuarantees = true }, primitives);
        accepted.TryReadAllText("root/f.txt", out _, out var decision);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, error.Fault);
        Assert.Equal("outside/remote", error.Input);
        Assert.Empty(leaked);
        Assert.False(accepted.HasRaceSafety);
        Assert.True(decision.IsAllowed);
        Assert.False(decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that a file root is refused with NetworkRefused when either the file or the folder held for it is not
    ///     on a known local file system, as for a folder root, unless reduced guarantees are accepted, when the scope
    ///     reports no race safety and reads the file with the operation marked as reduced.
    /// </summary>
    [Fact]
    public void Scope_Create_FileRootFileOrFolderNotLocal_NetworkRefusedUnlessAccepted()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        foreach (var fileNotLocal in new[] { true, false })
        {
            // Arrange: the file's own file system, or the one of its folder, is reported as unknown
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            var unknown = fileNotLocal ? tree.R("README.md") : tree.Root;
            var primitives = new FaultInjectingPrimitives(platform)
            {
                MapLocality = (real, locality) => string.Equals(real, unknown, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
            };
            var options = new ScopeOptions { BaseDirectory = tree.Base, LinkMode = LinkMode.Block, Roots = ["root/README.md"] };

            // Act
            var error = Assert.Throws<PathAccessException>(() => Scope.Create(options, primitives));
            var leaked = primitives.Leaked();
            using var accepted = Scope.Create(options with { AcceptReducedGuarantees = true }, primitives);
            var read = accepted.TryReadAllText("root/README.md", out var text, out var decision);

            // Assert
            Assert.Equal(PathFault.NetworkRefused, error.Fault);
            Assert.Equal("root/README.md", error.Input);
            Assert.Empty(leaked);
            Assert.False(accepted.HasRaceSafety);
            Assert.True(read && decision.IsAllowed, $"{fileNotLocal}: {decision}");
            Assert.Equal("ROOT-FILE", text);
        }
    }

    /// <summary>
    ///     Validates that a regular file is read as text, as bytes, and through an opened file in every link mode, with its
    ///     requested and final paths and length, and not marked reduced.
    /// </summary>
    [Fact]
    public void Scope_Read_PlainFile_EveryForm_EveryMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/f.txt", "CONTENT");
            using var scope = tree.OpenScope(mode);

            // Act
            var text = scope.ReadAllText("a/f.txt");
            var bytes = scope.ReadAllBytes("a/f.txt");
            using var file = scope.OpenRead("a/f.txt");
            using var reader = new StreamReader(file.Stream);
            var streamed = reader.ReadToEnd();
            scope.TryReadAllText("a/f.txt", out _, out var decision);

            // Assert
            Assert.Equal("CONTENT", text);
            Assert.Equal("CONTENT"u8.ToArray(), bytes);
            Assert.Equal("CONTENT", streamed);
            Assert.Equal("a/f.txt", file.RequestedPath);
            Assert.Equal(tree.R("a/f.txt"), file.FinalPath);
            Assert.Equal(7, file.Length);
            Assert.False(file.ReducedGuarantees);
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.False(decision.ReducedGuarantees);
        }
    }

    /// <summary>
    ///     Validates that the stream of an opened file is seekable in every link mode, through both forms: after a seek
    ///     from the end, from the start, and from the current position, a read continues from the new position (on .NET
    ///     11 on Linux and macOS a handle opened non-blocking would read from where the previous read ended).
    /// </summary>
    [Fact]
    public void Scope_OpenRead_SeekThenRead_ReadsFromNewPosition()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/f.txt", "0123456789");
            using var scope = tree.OpenScope(mode);

            // Act: read the start, then seek from the end, from the start, and from the current position
            string tryLast;
            using var file = scope.OpenRead("a/f.txt");
            var first = ReadText(file.Stream, 2);
            file.Stream.Seek(-3, SeekOrigin.End);
            var fromEnd = ReadText(file.Stream, 3);
            file.Stream.Seek(4, SeekOrigin.Begin);
            var fromStart = ReadText(file.Stream, 2);
            file.Stream.Seek(1, SeekOrigin.Current);
            var fromCurrent = ReadText(file.Stream, 1);
            var opened = scope.TryOpenRead("a/f.txt", out var tryFile, out var decision);
            using (tryFile)
            {
                tryFile!.Stream.Seek(-1, SeekOrigin.End);
                tryLast = ReadText(tryFile.Stream, 1);
            }

            // Assert
            Assert.True(file.Stream.CanSeek, mode.ToString());
            Assert.Equal("01", first);
            Assert.Equal("789", fromEnd);
            Assert.Equal("45", fromStart);
            Assert.Equal("7", fromCurrent);
            Assert.True(opened, mode.ToString());
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.Equal("9", tryLast);
        }

        static string ReadText(Stream stream, int count)
        {
            var buffer = new byte[count];
            stream.ReadExactly(buffer);
            return System.Text.Encoding.ASCII.GetString(buffer);
        }
    }

    /// <summary>
    ///     Validates the link modes on reads through a folder link to the outside: followed in the follow mode, refused as
    ///     outside the roots in the within mode and as a link in the block mode, with an access exception from the throwing
    ///     form whose message equals the decision's.
    /// </summary>
    [Fact]
    public void Scope_Read_FolderLinkToOutside_AppliedPerMode()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("out", tree.Outside);
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var outcomes = new[] { follow, within, block }.Select(scope => scope.Outcome("out/f.txt")).ToList();
        var error = Assert.Throws<PathAccessException>(() => block.ReadAllText("out/f.txt"));
        block.TryOpenRead("out/f.txt", out var file, out var decision);

        // Assert
        Assert.Equal(["read:" + TestTree.Secret, "refused:OutsideRoots", "refused:LinkRefused"], outcomes);
        Assert.Null(file);
        Assert.Equal(decision.Message, error.Message);
        Assert.Equal(PathFault.LinkRefused, error.Fault);
    }

    /// <summary>
    ///     Validates that a hard-linked file is refused in the contained modes unless hard links are allowed, and read in
    ///     the follow mode, and that a missing file is a FileNotFoundException.
    /// </summary>
    [Fact]
    public void Scope_Read_HardLinkAndMissing_RefusedUnlessAllowed()
    {
        // Arrange: root/hl.txt is a second name of outside/secret.txt
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var block = tree.OpenScope(LinkMode.Block);
        using var allowing = tree.OpenScope(LinkMode.Block, allowHardLinks: true);

        // Act / Assert
        Assert.Equal("read:" + TestTree.Secret, follow.Outcome("hl.txt"));
        Assert.Equal("refused:HardLinkRefused", block.Outcome("hl.txt"));
        Assert.Equal("read:" + TestTree.Secret, allowing.Outcome("hl.txt"));
        Assert.Throws<FileNotFoundException>(() => block.ReadAllBytes("missing.txt"));
    }

    /// <summary>
    ///     Validates a listing: entries sorted by ordinal name with their kinds and full paths, a link reported as a link
    ///     and not resolved, in every mode; and a listing through a link to the outside refused in the contained modes.
    /// </summary>
    [Fact]
    public void Scope_List_FolderWithLinkAndFiles_SortedKindsPerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("d/b.txt");
            tree.Write("d/A.txt");
            tree.Write("d/sub/x.txt");
            tree.FolderLink("d/link", tree.Outside);
            using var scope = tree.OpenScope(mode);

            // Act
            var listing = scope.List("d");
            var refused = scope.TryList("d/link", out var through, out var decision);

            // Assert
            Assert.Equal(["A.txt", "b.txt", "link", "sub"], listing.Select(entry => entry.Name));
            Assert.Equal([EntryKind.File, EntryKind.File, EntryKind.Link, EntryKind.Folder], listing.Select(entry => entry.Kind));
            Assert.Equal(tree.R("d/b.txt"), listing[1].FullPath);
            Assert.Equal(4, listing.Count);
            Assert.Equal("d", listing.RequestedPath);
            Assert.Equal(tree.R("d"), listing.FinalPath);
            Assert.False(listing.ReducedGuarantees);
            Assert.Equal(mode == LinkMode.Follow, refused);
            Assert.Equal(
                mode switch { LinkMode.Within => PathFault.OutsideRoots, LinkMode.Block => PathFault.LinkRefused, _ => PathFault.None },
                decision.Fault);
            Assert.Equal(mode == LinkMode.Follow ? 2 : 0, through?.Count ?? 0);
        }
    }

    /// <summary>
    ///     Validates that a listing in which the primitives classified an entry on another file system than the folder's
    ///     (a mount point in a folder that does not record entry types) is refused with NetworkRefused in the contained
    ///     modes, allowed and marked reduced with reduced guarantees accepted, and allowed unmarked in the follow mode.
    /// </summary>
    [Fact]
    public void Scope_List_EntryOnOtherFileSystem_RefusedOrMarkedReduced()
    {
        // Arrange: the entry 'mnt' of 'd' is reported as classified on another file system
        using var tree = new TestTree();
        tree.Write("d/f.txt");
        Directory.CreateDirectory(tree.R("d/mnt"));
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapEntries = entries => entries.Select(entry => entry.Name == "mnt" ? entry with { OtherFileSystem = true } : entry).ToList(),
        };
        var options = new ScopeOptions { BaseDirectory = tree.Root, LinkMode = LinkMode.Within, Roots = [tree.Root] };
        using var within = Scope.Create(options, primitives);
        using var block = Scope.Create(options with { LinkMode = LinkMode.Block }, primitives);
        using var accepting = Scope.Create(options with { AcceptReducedGuarantees = true }, primitives);
        using var follow = Scope.Create(new ScopeOptions { BaseDirectory = tree.Root }, primitives);

        // Act
        var withinListed = within.TryList("d", out var withinListing, out var withinDecision);
        var blockError = Assert.Throws<PathAccessException>(() => block.List("d"));
        var acceptedListing = accepting.List("d");
        accepting.TryList("d", out _, out var acceptedDecision);
        var followListing = follow.List("d");

        // Assert
        Assert.False(withinListed);
        Assert.Null(withinListing);
        Assert.Equal(PathFault.NetworkRefused, withinDecision.Fault);
        Assert.Equal(PathFault.NetworkRefused, blockError.Fault);
        Assert.Equal(["f.txt", "mnt"], acceptedListing.Select(entry => entry.Name));
        Assert.True(acceptedListing.ReducedGuarantees);
        Assert.True(acceptedDecision.ReducedGuarantees);
        Assert.True(accepting.HasRaceSafety);
        Assert.False(followListing.ReducedGuarantees);
        Assert.Equal(2, followListing.Count);
    }

    /// <summary>
    ///     Validates metadata queries: a file's kind, length, last write time, and link count, a folder's kind, existence of
    ///     present and missing entries, and a refused link that makes the existence query throw in the block mode.
    /// </summary>
    [Fact]
    public void Scope_GetInfoAndExists_FilesFoldersLinks_ReportedPerMode()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "12345");
        tree.Write("d/x.txt");
        tree.FolderLink("link", tree.Outside);
        var written = new DateTime(2021, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(tree.R("f.txt"), written);
        using var block = tree.OpenScope(LinkMode.Block);
        using var follow = tree.OpenScope(LinkMode.Follow);

        // Act
        var file = block.GetInfo("f.txt");
        var folder = block.GetInfo("d");
        var throughLink = follow.GetInfo("link");

        // Assert
        Assert.Equal(new ScopedEntryInfo("f.txt", tree.R("f.txt"), EntryKind.File, 5, written, 1) { FileId = file.FileId }, file);
        Assert.NotEqual(default, file.FileId);
        Assert.Equal(EntryKind.Folder, folder.Kind);
        Assert.Equal(EntryKind.Folder, throughLink.Kind);
        Assert.True(block.Exists("f.txt"));
        Assert.True(block.Exists("d"));
        Assert.False(block.Exists("missing.txt"));
        Assert.False(block.Exists("missing/x.txt"));
        Assert.Equal(PathFault.LinkRefused, Assert.Throws<PathAccessException>(() => block.Exists("link")).Fault);
        Assert.Throws<FileNotFoundException>(() => block.GetInfo("missing.txt"));
    }

    /// <summary>
    ///     Validates that the metadata and existence of a hard-linked file are refused with HardLinkRefused in the within
    ///     and block modes unless hard links are allowed, by the decision-returning and the throwing forms, and reported
    ///     in the follow mode.
    /// </summary>
    [Fact]
    public void Scope_GetInfoAndExists_HardLinkedFile_RefusedUnlessAllowed()
    {
        // Arrange: root/hl.txt is a second name of outside/secret.txt
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var allowing = tree.OpenScope(LinkMode.Within, allowHardLinks: true);

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            using var scope = tree.OpenScope(mode);

            // Act
            var queried = scope.TryGetInfo("hl.txt", out var info, out var decision);
            var infoError = Assert.Throws<PathAccessException>(() => scope.GetInfo("hl.txt"));
            var existsError = Assert.Throws<PathAccessException>(() => scope.Exists("hl.txt"));

            // Assert
            Assert.False(queried, mode.ToString());
            Assert.Null(info);
            Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
            Assert.Equal(PathFault.HardLinkRefused, infoError.Fault);
            Assert.Equal(PathFault.HardLinkRefused, existsError.Fault);
        }

        // Assert: allowed when hard links are allowed, and in the follow mode
        Assert.Equal(2, allowing.GetInfo("hl.txt").LinkCount);
        Assert.True(allowing.Exists("hl.txt"));
        Assert.Equal(2, follow.GetInfo("hl.txt").LinkCount);
        Assert.True(follow.Exists("hl.txt"));
    }

    /// <summary>
    ///     Validates writing in every mode: text and bytes are written with missing folders created, an existing file is
    ///     replaced whole, the written text has no byte-order mark, and a hard link to the outside at the destination is
    ///     decided per level: replaced as a name in the follow mode, refused with HardLinkRefused in the within and block
    ///     modes unless hard links are allowed, and then replaced as a name, never writing the outside file.
    /// </summary>
    [Fact]
    public void Scope_Write_NewExistingAndHardLinked_ReplacedOrRefusedPerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("old.txt", "OLD-CONTENT");
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode, allowHardLinks: allow);

                // Act
                scope.WriteAllText("new/deep/report.txt", "REPORT");
                scope.WriteFile("old.txt", "NEW"u8);
                var replaced = scope.TryWriteAllText("hl.txt", "MINE", out var decision);

                // Assert
                var label = $"{mode}/allow={allow}";
                Assert.Equal("REPORT"u8.ToArray(), File.ReadAllBytes(tree.R("new/deep/report.txt")));
                Assert.Equal("NEW", File.ReadAllText(tree.R("old.txt")));
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.False(decision.ReducedGuarantees);
                if (mode == LinkMode.Follow || allow)
                {
                    Assert.True(replaced, label);
                    Assert.Equal("MINE", File.ReadAllText(tree.R("hl.txt")));
                }
                else
                {
                    Assert.False(replaced, label);
                    Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
                    Assert.Equal(PathFault.HardLinkRefused, Assert.Throws<PathAccessException>(() => scope.WriteAllText("hl.txt", "MINE")).Fault);
                    Assert.Equal(TestTree.Secret, File.ReadAllText(tree.R("hl.txt")));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a link at the name of a write is decided by the link mode through the public write forms: a
    ///     link to the outside is replaced as a name at Follow, refused naming the link at Block, and refused as outside
    ///     the roots at Within; a link under the root has its target replaced at Within with the link kept and is refused
    ///     at Block; the throwing forms carry the same fault and message as the decision; a read-only scope refuses
    ///     before anything is resolved.
    /// </summary>
    [Fact]
    public void Scope_Write_LinkAtDestination_AppliedPerMode()
    {
        // Arrange: root/in -> root/real/t.txt, root/out -> outside/secret.txt
        using var tree = new TestTree();
        tree.Write("real/t.txt", "OLD");
        tree.SymbolicLink("in", tree.R("real/t.txt"));
        tree.SymbolicLink("out", tree.O("secret.txt"));
        var before = tree.OutsideSnapshot();
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);

        // Act
        var blockOut = block.TryWriteAllText("out", "X", out var blockOutDecision);
        var blockError = Assert.Throws<PathAccessException>(() => block.WriteAllText("out", "X"));
        var withinOut = within.TryWriteAllText("out", "X", out var withinOutDecision);
        var readOnlyIn = readOnly.TryWriteAllText("in", "X", out var readOnlyDecision);
        var blockIn = block.TryWriteAllText("in", "X", out var blockInDecision);
        var untouched = File.ReadAllText(tree.R("real/t.txt"));
        var withinIn = within.TryWriteAllText("in", "WITHIN", out _);
        var withinResult = File.ReadAllText(tree.R("real/t.txt"));
        var followOut = follow.TryWriteAllText("out", "FOLLOW", out _);

        // Assert
        Assert.False(blockOut);
        Assert.Equal(PathFault.LinkRefused, blockOutDecision.Fault);
        Assert.Equal("out", blockOutDecision.LinkPath);
        Assert.Equal(blockOutDecision.Message, blockError.Message);
        Assert.False(withinOut);
        Assert.Equal(PathFault.OutsideRoots, withinOutDecision.Fault);
        Assert.False(readOnlyIn);
        Assert.Equal(PathFault.Denied, readOnlyDecision.Fault);
        Assert.False(blockIn);
        Assert.Equal(PathFault.LinkRefused, blockInDecision.Fault);
        Assert.Equal("OLD", untouched);
        Assert.True(withinIn);
        Assert.Equal("WITHIN", withinResult);
        Assert.NotNull(new FileInfo(tree.R("in")).LinkTarget);
        Assert.True(followOut);
        Assert.Null(new FileInfo(tree.R("out")).LinkTarget);
        Assert.Equal("FOLLOW", File.ReadAllText(tree.R("out")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that Check is lexical for a write and does not look at what the file system holds: a link name is
    ///     allowed by Check in every mode even where the write itself is refused (Block), a hard-linked name is allowed
    ///     by Check even where the write is refused, and Check refuses what needs no I/O (a read-only scope).
    /// </summary>
    [Fact]
    public void Scope_Check_WriteToLinkAndHardLinkName_LexicalOnlyAllowed()
    {
        // Arrange: root/in -> root/real.txt, root/hl.txt is a second name of outside/secret.txt
        using var tree = new TestTree();
        tree.Write("real.txt");
        tree.SymbolicLink("in", tree.R("real.txt"));
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var block = tree.OpenScope(LinkMode.Block);
        using var within = tree.OpenScope(LinkMode.Within);
        using var readOnly = tree.OpenScope(LinkMode.Block, readOnly: true);

        // Act
        var checks = new[] { block, within }
            .SelectMany(scope => new[] { "in", "hl.txt" }.Select(name => scope.Check(name, ScopeAccess.Write)))
            .ToList();
        var blockWrite = block.TryWriteAllText("in", "X", out var writeDecision);

        // Assert
        Assert.All(checks, decision => Assert.True(decision.IsAllowed));
        Assert.False(blockWrite);
        Assert.Equal(PathFault.LinkRefused, writeDecision.Fault);
        Assert.Equal(PathFault.Denied, readOnly.Check("in", ScopeAccess.Write).Fault);
    }

    /// <summary>
    ///     Validates the order in which the facade reports several faults of a write: the path's own text and position
    ///     under the roots first, then the read-only gate (Denied, before anything is walked, for a link on the way and
    ///     for a hard-linked name alike), then the first fault of the walk, then the rule of the final name; Check, which
    ///     walks nothing, reports the first two and allows what only the walk or the name would refuse.
    /// </summary>
    [Fact]
    public void Scope_Write_SeveralFaults_TextThenReadOnlyGateThenWalkThenName()
    {
        // Arrange: root/esc is a link to the outside folder, which holds secret.txt, also a second name root/hl.txt
        using var tree = new TestTree();
        tree.FolderLink("esc", tree.Outside);
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var outsideText = readOnly.WriteOutcome("../outside/new.txt", "X");
        var gateOverWalk = readOnly.WriteOutcome("esc/secret.txt", "X");
        var gateOverName = readOnly.WriteOutcome("hl.txt", "X");
        var walkOverName = new[] { within, block }.Select(scope => scope.WriteOutcome("esc/secret.txt", "X")).ToList();
        var name = new[] { within, block }.Select(scope => scope.WriteOutcome("hl.txt", "X")).ToList();
        var checks = new[]
        {
            readOnly.Check("../outside/new.txt", ScopeAccess.Write).Fault,
            readOnly.Check("esc/secret.txt", ScopeAccess.Write).Fault,
            within.Check("esc/secret.txt", ScopeAccess.Write).Fault,
            block.Check("hl.txt", ScopeAccess.Write).Fault,
        };

        // Assert
        Assert.Equal("refused:OutsideRoots", outsideText);
        Assert.Equal("refused:Denied", gateOverWalk);
        Assert.Equal("refused:Denied", gateOverName);
        Assert.Equal(["refused:OutsideRoots", "refused:LinkRefused"], walkOverName);
        Assert.Equal(["refused:HardLinkRefused", "refused:HardLinkRefused"], name);
        Assert.Equal([PathFault.OutsideRoots, PathFault.Denied, PathFault.None, PathFault.None], checks);
    }

    /// <summary>
    ///     Validates that a scope on the name-based fallback, the trusted scope that <c>Scope.Trusted</c> builds where no
    ///     native primitives exist and a contained scope that opted in, writes text and bytes with missing folders created
    ///     and reports the write as written, not changed: allowed, reduced only in the contained scope (which reports no
    ///     race safety), and with no temporary file left behind.
    /// </summary>
    [Fact]
    public void Scope_Write_NameBasedFallback_WrittenAndReported()
    {
        // Arrange
        using var tree = new TestTree();
        using var trusted = Scope.Create(new ScopeOptions { BaseDirectory = tree.Root }, ManagedPrimitives.Instance);
        using var contained = tree.OpenScope(LinkMode.Within, ManagedPrimitives.Instance);

        foreach (var (scope, folder, reduced) in new[] { (trusted, "t", false), (contained, "c", true) })
        {
            // Act
            scope.WriteAllText($"{folder}/w.txt", "W");
            scope.WriteFile($"{folder}/b.bin", "B"u8);
            var written = scope.TryWriteAllText($"{folder}/t.txt", "T", out var decision);

            // Assert
            Assert.Equal("W", File.ReadAllText(tree.R($"{folder}/w.txt")));
            Assert.Equal("B", File.ReadAllText(tree.R($"{folder}/b.bin")));
            Assert.Equal("T", File.ReadAllText(tree.R($"{folder}/t.txt")));
            Assert.True(written, folder);
            Assert.True(decision.IsAllowed, folder);
            Assert.Equal(reduced, decision.ReducedGuarantees);
        }

        Assert.False(contained.HasRaceSafety);
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    ///     Validates the link modes on writes through a folder link to the outside: refused as outside the roots in the
    ///     within mode and as a link in the block mode, with nothing written outside; the trusted follow mode writes where
    ///     the link leads, as a tool does today.
    /// </summary>
    [Fact]
    public void Scope_Write_FolderLinkToOutside_AppliedPerMode()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("out", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);
        using var follow = tree.OpenScope(LinkMode.Follow);

        // Act
        var withinOutcome = within.WriteOutcome("out/new.txt", "X");
        var blockOutcome = block.WriteOutcome("out/new.txt", "X");
        var unchanged = tree.OutsideSnapshot();
        var followOutcome = follow.WriteOutcome("out/new.txt", "X");

        // Assert
        Assert.Equal("refused:OutsideRoots", withinOutcome);
        Assert.Equal("refused:LinkRefused", blockOutcome);
        Assert.Equal(before, unchanged);
        Assert.Equal("written", followOutcome);
        Assert.Equal("X", File.ReadAllText(tree.O("new.txt")));
    }

    /// <summary>
    ///     Validates exclusive creation: a new file is created through the returned stream (with missing folders), and an
    ///     existing file or a link at the name is refused with Exists, an input fault, in every mode.
    /// </summary>
    [Fact]
    public void Scope_CreateNew_NewExistingAndLink_CreatedOrExists()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.FolderLink("link", tree.Outside);
            using var scope = tree.OpenScope(mode);

            // Act
            using (var stream = scope.CreateNew("sub/new.txt"))
            {
                stream.Write("NEW"u8);
            }

            var existing = Assert.Throws<PathException>(() => scope.CreateNew("f.txt"));
            var link = scope.TryCreateNew("link", out var linkStream, out var decision);

            // Assert
            Assert.Equal("NEW", File.ReadAllText(tree.R("sub/new.txt")));
            Assert.Equal(PathFault.Exists, existing.Fault);
            Assert.False(link);
            Assert.Null(linkStream);
            Assert.Equal(PathFault.Exists, decision.Fault);
        }
    }

    /// <summary>
    ///     Validates deletion: a file is deleted in every mode; a link to the outside is deleted as the link (its target
    ///     kept) in the within and follow modes and refused with LinkRefused, kept, at Block; a folder is refused as not a
    ///     regular file, and a missing entry is a FileNotFoundException, in every mode.
    /// </summary>
    [Fact]
    public void Scope_Delete_FileLinkFolderMissing_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.Write("d/x.txt");
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            scope.Delete("f.txt");
            var link = scope.TryDelete("link", out var linkDecision);
            var folder = Assert.Throws<PathAccessException>(() => scope.Delete("d"));
            var missing = Record.Exception(() => scope.Delete("missing.txt"));

            // Assert
            Assert.False(File.Exists(tree.R("f.txt")));
            Assert.Equal(mode != LinkMode.Block, link);
            Assert.Equal(mode != LinkMode.Block, linkDecision.IsAllowed);
            Assert.Equal(mode == LinkMode.Block, Directory.Exists(tree.R("link")));
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.None, linkDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, folder.Fault);
            Assert.IsType<FileNotFoundException>(missing);
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates creating a folder through the Scope facade in every mode: the throwing form returns whether it
    ///     created the folder, a folder that is there returns false, a file at the name is a PathException with Exists, a
    ///     file on the way is a FileNotFoundException, and the Try form reports the same with the out fields; null is an
    ///     ArgumentNullException and a disposed scope an ObjectDisposedException.
    /// </summary>
    [Fact]
    public void Scope_CreateFolder_CreatedExistingFileAndArguments_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            using var scope = tree.OpenScope(mode);

            // Act
            var created = scope.CreateFolder("a/b");
            var existing = scope.CreateFolder("a/b");
            var tried = scope.TryCreateFolder("c/d", out var triedCreated, out var triedDecision);
            var triedAgain = scope.TryCreateFolder("c/d", out var againCreated, out var againDecision);
            var file = Assert.Throws<PathException>(() => scope.CreateFolder("f.txt"));
            var tryFile = scope.TryCreateFolder("f.txt", out var fileCreated, out var fileDecision);
            var onTheWay = Record.Exception(() => scope.CreateFolder("f.txt/sub"));
            var nullPath = Assert.Throws<ArgumentNullException>(() => scope.CreateFolder(null!));
            var nullTry = Assert.Throws<ArgumentNullException>(() => scope.TryCreateFolder(null!, out _, out _));
            scope.Dispose();
            var disposed = Assert.Throws<ObjectDisposedException>(() => scope.CreateFolder("late"));
            var disposedTry = Assert.Throws<ObjectDisposedException>(() => scope.TryCreateFolder("late", out _, out _));

            // Assert
            var label = mode.ToString();
            Assert.True(created, label);
            Assert.False(existing, label);
            Assert.True(Directory.Exists(tree.R("a/b")), label);
            Assert.True(tried);
            Assert.True(triedCreated);
            Assert.True(triedDecision.IsAllowed);
            Assert.True(triedAgain);
            Assert.False(againCreated);
            Assert.True(againDecision.IsAllowed);
            Assert.Equal(PathFault.Exists, file.Fault);
            Assert.False(tryFile);
            Assert.False(fileCreated);
            Assert.Equal(PathFault.Exists, fileDecision.Fault);
            Assert.IsType<FileNotFoundException>(onTheWay);
            Assert.Equal("path", nullPath.ParamName);
            Assert.Equal("path", nullTry.ParamName);
            Assert.NotNull(disposed);
            Assert.NotNull(disposedTry);
            Assert.False(Directory.Exists(tree.R("late")), label);
        }
    }

    /// <summary>
    ///     Validates that creating a folder is a change: a read-only scope refuses it with Denied (an access refusal)
    ///     before anything is created, in every mode, and the name of a file root is Denied too.
    /// </summary>
    [Fact]
    public void Scope_CreateFolder_ReadOnlyScopeAndFileRoot_DeniedNothingCreated()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("holder/secret.txt");
            using var readOnly = tree.OpenScope(mode, readOnly: true);

            // Act
            var created = readOnly.TryCreateFolder("new", out var createdFlag, out var decision);
            var thrown = Assert.Throws<PathAccessException>(() => readOnly.CreateFolder("new"));

            // Assert
            Assert.False(created, mode.ToString());
            Assert.False(createdFlag);
            Assert.Equal(PathFault.Denied, decision.Fault);
            Assert.Equal(PathFault.Denied, thrown.Fault);
            Assert.False(Directory.Exists(tree.R("new")));
        }

        // A file root: its own name is Denied, and a folder beside the file is outside the roots; nothing is created
        using var fileTree = new TestTree();
        fileTree.Write("holder/secret.txt");
        using var fileRoot = fileTree.OpenScopeRoots(LinkMode.Within, ["holder/secret.txt"]);
        Assert.False(fileRoot.TryCreateFolder("holder/new", out _, out var beside));
        Assert.Equal(PathFault.OutsideRoots, beside.Fault);
        Assert.False(fileRoot.TryCreateFolder("holder/secret.txt", out _, out var own));
        Assert.Equal(PathFault.Denied, own.Fault);
        Assert.False(Directory.Exists(fileTree.R("holder/new")));
    }

    /// <summary>
    ///     Validates moving through the Scope facade in every mode: the throwing form moves a file and a folder and creates
    ///     missing destination folders, an existing destination is a PathException with Exists, a missing source is a
    ///     FileNotFoundException, and the Try form reports the same with its decision; a null argument is an
    ///     ArgumentNullException (naming the argument) and a disposed scope an ObjectDisposedException.
    /// </summary>
    [Fact]
    public void Scope_Move_FileFolderExistingMissingAndArguments_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt", "F");
            tree.Write("taken.txt", "T");
            tree.Write("dir/x.txt", "X");
            using var scope = tree.OpenScope(mode);

            // Act
            scope.Move("f.txt", "new/g.txt");
            scope.Move("dir", "dir2");
            var tried = scope.TryMove("new/g.txt", "h.txt", false, out var triedDecision);
            var exists = Assert.Throws<PathException>(() => scope.Move("h.txt", "taken.txt"));
            var replaced = scope.TryMove("h.txt", "taken.txt", true, out var replacedDecision);
            var missing = Assert.Throws<FileNotFoundException>(() => scope.Move("missing.txt", "x.txt"));
            var tryMissing = scope.TryMove("missing.txt", "x.txt", false, out var missingDecision);
            var nullSource = Assert.Throws<ArgumentNullException>(() => scope.Move(null!, "x"));
            var nullDestination = Assert.Throws<ArgumentNullException>(() => scope.TryMove("f.txt", null!, false, out _));
            scope.Dispose();
            var disposed = Assert.Throws<ObjectDisposedException>(() => scope.Move("taken.txt", "late.txt"));
            var disposedTry = Assert.Throws<ObjectDisposedException>(() => scope.TryMove("taken.txt", "late.txt", false, out _));

            // Assert
            var label = mode.ToString();
            Assert.True(tried, label);
            Assert.True(triedDecision.IsAllowed);
            Assert.Equal(PathFault.Exists, exists.Fault);
            Assert.True(replaced, label);
            Assert.True(replacedDecision.IsAllowed);
            Assert.Equal("F", File.ReadAllText(tree.R("taken.txt")));
            Assert.NotNull(missing);
            Assert.False(tryMissing);
            Assert.Equal(PathFault.NotFound, missingDecision.Fault);
            Assert.Equal("source", nullSource.ParamName);
            Assert.Equal("destination", nullDestination.ParamName);
            Assert.NotNull(disposed);
            Assert.NotNull(disposedTry);
            Assert.Equal("X", File.ReadAllText(tree.R("dir2/x.txt")));
            Assert.False(File.Exists(tree.R("late.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that moving is a change: a read-only scope refuses it with Denied (an access refusal) before anything
    ///     is read or created, in every mode, whichever end is outside or missing.
    /// </summary>
    [Fact]
    public void Scope_Move_ReadOnlyScope_DeniedNothingMovedOrCreated()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            using var readOnly = tree.OpenScope(mode, readOnly: true);

            // Act
            var moved = readOnly.TryMove("f.txt", "new/g.txt", false, out var decision);
            var thrown = Assert.Throws<PathAccessException>(() => readOnly.Move("f.txt", "g.txt"));
            var missing = readOnly.TryMove("missing.txt", "g.txt", true, out var missingDecision);

            // Assert
            Assert.False(moved || missing, mode.ToString());
            Assert.Equal(PathFault.Denied, decision.Fault);
            Assert.Equal(PathFault.Denied, thrown.Fault);
            Assert.Equal(PathFault.Denied, missingDecision.Fault);
            Assert.True(File.Exists(tree.R("f.txt")));
            Assert.False(Directory.Exists(tree.R("new")));
        }
    }

    /// <summary>
    ///     Validates the empty-folder deletion in every mode: an empty folder is removed; a folder with an entry is refused
    ///     with NotEmpty and kept; a link to an empty folder is refused with LinkRefused and neither removed nor followed;
    ///     a file and a missing name are FileNotFoundException, nothing removed.
    /// </summary>
    [Fact]
    public void Scope_DeleteEmptyFolder_EmptyNonEmptyLinkFileMissing_PerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/link is a link to an empty outside folder
            using var tree = new TestTree();
            tree.Folder("e");
            tree.Write("d/x.txt");
            tree.Write("f.txt");
            Directory.CreateDirectory(tree.O("empty"));
            tree.FolderLink("link", tree.O("empty"));
            using var scope = tree.OpenScope(mode);

            // Act
            scope.DeleteEmptyFolder("e");
            var full = Assert.Throws<PathAccessException>(() => scope.DeleteEmptyFolder("d"));
            var link = scope.TryDeleteEmptyFolder("link", out var linkDecision);
            var linkError = Assert.Throws<PathAccessException>(() => scope.DeleteEmptyFolder("link"));
            var file = Record.Exception(() => scope.DeleteEmptyFolder("f.txt"));
            var missing = scope.TryDeleteEmptyFolder("missing", out var missingDecision);

            // Assert
            Assert.False(Directory.Exists(tree.R("e")), mode.ToString());
            Assert.Equal(PathFault.NotEmpty, full.Fault);
            Assert.Equal("Path 'd' is a folder that is not empty; delete its entries first or use DeleteTree.", full.Message);
            Assert.True(File.Exists(tree.R("d/x.txt")));
            Assert.False(link, mode.ToString());
            Assert.Equal(PathFault.LinkRefused, linkDecision.Fault);
            Assert.Equal(linkDecision.Message, linkError.Message);
            Assert.True(Directory.Exists(tree.R("link")), mode.ToString());
            Assert.True(Directory.Exists(tree.O("empty")), mode.ToString());
            Assert.IsType<FileNotFoundException>(file);
            Assert.True(File.Exists(tree.R("f.txt")));
            Assert.False(missing);
            Assert.Equal(PathFault.NotFound, missingDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that the empty-folder deletion refuses a file another handle holds open sharing reading only (without
    ///     sharing deletion on Windows) as not found in every mode, by both forms, rather than failing with a sharing
    ///     violation, and keeps the file.
    /// </summary>
    [Fact]
    public void Scope_DeleteEmptyFolder_FileHeldOpen_NotFoundFileKept()
    {
        // Arrange: root/f.txt is held open by another handle that shares reading only
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var holder = new FileStream(tree.R("f.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);

        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            using var scope = tree.OpenScope(mode);

            // Act
            var removed = scope.TryDeleteEmptyFolder("f.txt", out var decision);
            var error = Record.Exception(() => scope.DeleteEmptyFolder("f.txt"));

            // Assert
            Assert.False(removed, mode.ToString());
            Assert.Equal(PathFault.NotFound, decision.Fault);
            Assert.IsType<FileNotFoundException>(error);
            Assert.True(File.Exists(tree.R("f.txt")), mode.ToString());
        }
    }

    /// <summary>
    ///     Validates that the empty-folder deletion is refused, nothing removed, by a read-only scope (Denied), for a
    ///     folder outside the roots (OutsideRoots), for a root itself, and through a link to the outside on the way in the
    ///     block mode (LinkRefused).
    /// </summary>
    [Fact]
    public void Scope_DeleteEmptyFolder_ReadOnlyOutsideRootsAndRoot_RefusedNothingRemoved()
    {
        // Arrange: outside/empty is an empty folder reachable through root/out, a link to the outside folder
        using var tree = new TestTree();
        tree.Folder("e");
        Directory.CreateDirectory(tree.O("empty"));
        tree.FolderLink("out", tree.Outside);
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        readOnly.TryDeleteEmptyFolder("e", out var denied);
        within.TryDeleteEmptyFolder("../outside/empty", out var outside);
        within.TryDeleteEmptyFolder("out/empty", out var throughLink);
        block.TryDeleteEmptyFolder("out/empty", out var blocked);
        within.TryDeleteEmptyFolder(".", out var root);

        // Assert
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.Equal(PathFault.OutsideRoots, throughLink.Fault);
        Assert.Equal(PathFault.LinkRefused, blocked.Fault);
        Assert.Equal(PathFault.NotRegularFile, root.Fault);
        Assert.True(Directory.Exists(tree.R("e")));
        Assert.True(Directory.Exists(tree.O("empty")));
        Assert.True(Directory.Exists(tree.Root));
    }

    /// <summary>
    ///     Validates that a real 8.3 short name of an empty folder is refused by the empty-folder deletion in the
    ///     contained modes with ShortName and its normal hint, never Changed, by both the Try and the throwing forms, and
    ///     that the folder is kept (Windows only; skipped when 8.3 short names are disabled on the volume).
    /// </summary>
    [Fact]
    public void Scope_DeleteEmptyFolder_RealShortName_RefusedShortNameFolderKept()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short names");

        // Arrange
        using var tree = new TestTree();
        tree.Folder("LongFolderName");
        Assert.SkipUnless(Directory.Exists(tree.R("LONGFO~1")), "8.3 short names are disabled");
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            using var scope = tree.OpenScope(mode);

            // Act
            var removed = scope.TryDeleteEmptyFolder("LONGFO~1", out var decision);
            var error = Assert.Throws<PathException>(() => scope.DeleteEmptyFolder("LONGFO~1"));

            // Assert
            Assert.False(removed, mode.ToString());
            Assert.Equal(PathFault.ShortName, decision.Fault);
            Assert.Equal("write the full long name", decision.Hint);
            Assert.Equal(PathFault.ShortName, error.Fault);
            Assert.True(Directory.Exists(tree.R("LongFolderName")), mode.ToString());
        }
    }

    /// <summary>
    ///     Validates the conditional deletion in every link mode: the throwing form deletes a file the predicate accepts and
    ///     returns false, keeping the file, for one it declines; the Try form reports an inspected file as allowed with
    ///     the outcome in its deleted flag.
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_AcceptedAndDeclined_DeletedOnlyWhenAccepted()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("yes.txt", "OLD");
            tree.Write("no.txt", "KEEP");
            tree.Write("try.txt", "OLD");
            using var scope = tree.OpenScope(mode);
            static bool IsOld(Stream stream)
            {
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd() == "OLD";
            }

            // Act
            var yes = scope.DeleteIf("yes.txt", IsOld);
            var no = scope.DeleteIf("no.txt", IsOld);
            var inspected = scope.TryDeleteIf("try.txt", IsOld, out var deleted, out var decision);

            // Assert
            Assert.True(yes, mode.ToString());
            Assert.False(no, mode.ToString());
            Assert.True(inspected, mode.ToString());
            Assert.True(deleted, mode.ToString());
            Assert.True(decision.IsAllowed);
            Assert.False(decision.ReducedGuarantees);
            Assert.False(File.Exists(tree.R("yes.txt")));
            Assert.Equal("KEEP", File.ReadAllText(tree.R("no.txt")));
            Assert.False(File.Exists(tree.R("try.txt")));
        }
    }

    /// <summary>
    ///     Validates that the conditional deletion refuses, without running the predicate and without removing anything,
    ///     a link at the name (LinkRefused in every mode), a folder (NotRegularFile), a missing file (FileNotFoundException),
    ///     a hard-linked file in a contained mode (HardLinkRefused), a read-only scope (Denied), and a null predicate
    ///     (ArgumentNullException), and that a hard-linked file is deleted by name, its other link kept, when hard links
    ///     are allowed.
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_LinkFolderHardLinkAndMissing_RefusedPredicateNotRun()
    {
        // Arrange: root/link is a folder link to the outside; root/h.txt is a hard link to outside/f.txt
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        tree.Folder("d");
        tree.Write("f.txt");
        tree.HardLink("h.txt", tree.O("f.txt"));
        var before = tree.OutsideSnapshot();
        var runs = 0;
        bool Count(Stream stream)
        {
            runs++;
            return true;
        }

        using var within = tree.OpenScope(LinkMode.Within);
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var allowing = tree.OpenScope(LinkMode.Block, allowHardLinks: true);
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);

        // Act
        within.TryDeleteIf("link", Count, out _, out var link);
        follow.TryDeleteIf("link", Count, out _, out var followLink);
        within.TryDeleteIf("d", Count, out _, out var folder);
        var missing = Record.Exception(() => within.DeleteIf("missing.txt", Count));
        within.TryDeleteIf("h.txt", Count, out _, out var hardLinked);
        readOnly.TryDeleteIf("f.txt", Count, out _, out var denied);
        var nullPredicate = Record.Exception(() => within.DeleteIf("f.txt", null!));
        var refusedRuns = runs;
        var allowed = allowing.DeleteIf("h.txt", Count);

        // Assert
        Assert.Equal(PathFault.LinkRefused, link.Fault);
        Assert.Equal("use Delete to remove the link itself", link.Hint);
        Assert.Equal(PathFault.LinkRefused, followLink.Fault);
        Assert.Equal(PathFault.NotRegularFile, folder.Fault);
        Assert.IsType<FileNotFoundException>(missing);
        Assert.Equal(PathFault.HardLinkRefused, hardLinked.Fault);
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.IsType<ArgumentNullException>(nullPredicate);
        Assert.Equal(0, refusedRuns);
        Assert.True(allowed);
        Assert.Equal(1, runs);
        Assert.True(Directory.Exists(tree.R("link")));
        Assert.True(Directory.Exists(tree.R("d")));
        Assert.True(File.Exists(tree.R("f.txt")));
        Assert.False(File.Exists(tree.R("h.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the conditional deletion refuses a folder that another scope holds open (without sharing
    ///     deletion on Windows) with the NotRegularFile fault in every link mode, rather than failing with a sharing
    ///     violation, without running the predicate and keeping the folder.
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_FolderHeldByAnotherScope_RefusedNotRegularFile()
    {
        // Arrange: a second scope holds root/held as its root
        using var tree = new TestTree();
        tree.Folder("held");
        using var holder = Scope.Create(new ScopeOptions
        {
            BaseDirectory = tree.R("held"),
            LinkMode = LinkMode.Within,
            Roots = [tree.R("held")],
        });
        var runs = 0;
        bool Count(Stream stream)
        {
            runs++;
            return true;
        }

        // Act: try the deletion from a scope in every link mode
        var results = Enum.GetValues<LinkMode>()
            .Select(mode =>
            {
                using var scope = tree.OpenScope(mode);
                var refused = !scope.TryDeleteIf("held", Count, out var deleted, out var decision);
                return (Refused: refused, Deleted: deleted, decision.Fault);
            })
            .ToList();

        // Assert
        Assert.All(results, result =>
        {
            Assert.True(result.Refused);
            Assert.False(result.Deleted);
            Assert.Equal(PathFault.NotRegularFile, result.Fault);
        });
        Assert.Equal(0, runs);
        Assert.True(Directory.Exists(tree.R("held")));
    }

    /// <summary>
    ///     Validates that a symbolic link to a file at the name is refused by the conditional deletion in every mode, and
    ///     that neither the link nor its target is removed (skipped locally where symbolic links are unavailable).
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_SymbolicLinkToFile_RefusedLinkAndTargetKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/fl.txt is a symbolic link to outside/f.txt
            using var tree = new TestTree();
            tree.SymbolicLink("fl.txt", tree.O("f.txt"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            var error = Assert.Throws<PathAccessException>(() => scope.DeleteIf("fl.txt", _ => true));

            // Assert
            Assert.Equal(PathFault.LinkRefused, error.Fault);
            Assert.NotNull(new FileInfo(tree.R("fl.txt")).LinkTarget);
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates that a real 8.3 short name of a file is refused by the conditional deletion in the contained modes
    ///     with ShortName and its normal hint, never Changed, by both the Try and the throwing forms, without running the
    ///     predicate, and that the file is kept (Windows only; skipped when 8.3 short names are disabled on the volume).
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_RealShortName_RefusedShortNamePredicateNotRun()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short names");

        // Arrange
        using var tree = new TestTree();
        tree.Write("LongFileName.txt", "KEEP");
        Assert.SkipUnless(File.Exists(tree.R("LONGFI~1.TXT")), "8.3 short names are disabled");
        var runs = 0;
        bool Count(Stream stream)
        {
            runs++;
            return true;
        }

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            using var scope = tree.OpenScope(mode);

            // Act
            var inspected = scope.TryDeleteIf("LONGFI~1.TXT", Count, out var deleted, out var decision);
            var error = Assert.Throws<PathException>(() => scope.DeleteIf("LONGFI~1.TXT", Count));

            // Assert
            Assert.False(inspected, mode.ToString());
            Assert.False(deleted, mode.ToString());
            Assert.Equal(PathFault.ShortName, decision.Fault);
            Assert.Equal("write the full long name", decision.Hint);
            Assert.Equal(PathFault.ShortName, error.Fault);
            Assert.Equal(0, runs);
            Assert.Equal("KEEP", File.ReadAllText(tree.R("LongFileName.txt")));
        }
    }

    /// <summary>
    ///     Validates that a file another writer appends to while the predicate inspects it is never deleted with its new
    ///     content: on Linux and macOS the change is seen and the deletion refused with Changed, keeping the new content;
    ///     on Windows the inspected file cannot be written while it is held (the append fails with a sharing violation),
    ///     so the unchanged file that was inspected is deleted.
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_WrittenDuringInspection_NeverDeletesChangedContent()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt", "OLD");
            using var scope = tree.OpenScope(mode);
            Exception? appendError = null;

            // Act: the predicate itself is the other writer
            var inspected = scope.TryDeleteIf(
                "f.txt",
                _ =>
                {
                    appendError = Record.Exception(() => File.AppendAllText(tree.R("f.txt"), " NEW"));
                    return true;
                },
                out var deleted,
                out var decision);

            // Assert
            if (OperatingSystem.IsWindows())
            {
                Assert.IsAssignableFrom<IOException>(appendError);
                Assert.True(inspected, mode.ToString());
                Assert.True(deleted, mode.ToString());
                Assert.False(File.Exists(tree.R("f.txt")));
            }
            else
            {
                Assert.Null(appendError);
                Assert.False(inspected, mode.ToString());
                Assert.False(deleted);
                Assert.Equal(PathFault.Changed, decision.Fault);
                Assert.Equal("OLD NEW", File.ReadAllText(tree.R("f.txt")));
            }
        }
    }

    /// <summary>
    ///     Validates that a file replaced at its name while the predicate inspects it (a new file renamed over it, as an
    ///     editor saves) is never deleted: on Linux and macOS the inspected file lost its name and the deletion is refused
    ///     with Changed, keeping the replacement; on Windows the inspected file pins its name, so the replacement fails and
    ///     the inspected file is deleted.
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_ReplacedDuringInspection_ReplacementKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt", "OLD");
            using var scope = tree.OpenScope(mode);
            Exception? replaceError = null;

            // Act: the predicate replaces the name it inspects
            var inspected = scope.TryDeleteIf(
                "f.txt",
                _ =>
                {
                    replaceError = Record.Exception(() =>
                    {
                        File.WriteAllText(tree.R("new.tmp"), "REPLACEMENT");
                        File.Move(tree.R("new.tmp"), tree.R("f.txt"), overwrite: true);
                    });
                    return true;
                },
                out var deleted,
                out var decision);

            // Assert
            if (OperatingSystem.IsWindows())
            {
                Assert.NotNull(replaceError);
                Assert.True(inspected && deleted, mode.ToString());
                Assert.False(File.Exists(tree.R("f.txt")));
                Assert.Equal("REPLACEMENT", File.ReadAllText(tree.R("new.tmp")));
            }
            else
            {
                Assert.Null(replaceError);
                Assert.False(inspected, mode.ToString());
                Assert.False(deleted);
                Assert.Equal(PathFault.Changed, decision.Fault);
                Assert.Equal("REPLACEMENT", File.ReadAllText(tree.R("f.txt")));
            }
        }
    }

    /// <summary>
    ///     Validates that an exception thrown by the predicate propagates from both forms and that the file is kept.
    /// </summary>
    [Fact]
    public void Scope_DeleteIf_PredicateThrows_ExceptionPropagatesFileKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var thrown = Assert.Throws<InvalidDataException>(() => scope.DeleteIf("f.txt", _ => throw new InvalidDataException("bad")));
        var tried = Assert.Throws<InvalidDataException>(
            () => scope.TryDeleteIf("f.txt", _ => throw new InvalidDataException("bad"), out _, out _));

        // Assert
        Assert.Equal("bad", thrown.Message);
        Assert.Equal("bad", tried.Message);
        Assert.Equal(TestTree.Inside, File.ReadAllText(tree.R("f.txt")));
    }

    /// <summary>
    ///     Validates that a link refused in the block mode is named the same way by the throwing and the Try forms of a
    ///     read, a write, and a deletion: the same link path (the caller's text through the link) and the same message,
    ///     and that the link's target is not named.
    /// </summary>
    [Fact]
    public void Scope_LinkRefused_ThrowingAndTryForms_SameLinkPathAndMessage()
    {
        // Arrange: root/docs/shared is a link to the outside folder
        using var tree = new TestTree();
        tree.Folder("docs");
        tree.FolderLink("docs/shared", tree.Outside);
        using var scope = tree.OpenScope(LinkMode.Block);
        var before = tree.OutsideSnapshot();

        // Act
        scope.TryReadAllText("docs/shared/secret.txt", out _, out var read);
        var readError = Assert.Throws<PathAccessException>(() => scope.ReadAllText("docs/shared/secret.txt"));
        scope.TryWriteAllText("docs/shared/new/out.txt", "X", out var write);
        var writeError = Assert.Throws<PathAccessException>(() => scope.WriteAllText("docs/shared/new/out.txt", "X"));
        scope.TryDelete("docs/shared/f.txt", out var delete);
        var deleteError = Assert.Throws<PathAccessException>(() => scope.Delete("docs/shared/f.txt"));

        // Assert
        foreach (var (decision, error) in new[] { (read, readError), (write, writeError), (delete, deleteError) })
        {
            Assert.Equal(PathFault.LinkRefused, decision.Fault);
            Assert.Equal("docs/shared", decision.LinkPath);
            Assert.Equal(decision.LinkPath, error.LinkPath);
            Assert.Equal(decision.Message, error.Message);
            Assert.Contains("'docs/shared'", decision.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(tree.Outside, decision.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the temporary-name predicate refuses a null name and needs no scope.
    /// </summary>
    [Fact]
    public void Scope_IsTemporaryName_Null_ThrowsArgumentNull()
    {
        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => Scope.IsTemporaryName(null!));
        Assert.True(Scope.IsTemporaryName(".fs-0123456789ab.tmp"));
        Assert.False(Scope.IsTemporaryName("report.txt"));
    }

    /// <summary>
    ///     Validates that a negative minimum age is refused by both cleanup forms with ArgumentOutOfRangeException before
    ///     any I/O, so even an old temporary file is kept.
    /// </summary>
    [Fact]
    public void Scope_DeleteStaleTemporaries_NegativeAge_ThrowsArgumentOutOfRange()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write(".fs-000000000001.tmp");
        File.SetLastWriteTimeUtc(tree.R(".fs-000000000001.tmp"), DateTime.UtcNow.AddDays(-1));
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act / Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => scope.DeleteStaleTemporaries(".", TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => scope.TryDeleteStaleTemporaries(".", TimeSpan.FromSeconds(-1), out _, out _));
        Assert.True(File.Exists(tree.R(".fs-000000000001.tmp")));
    }

    /// <summary>
    ///     Validates in every link mode that a zero minimum age removes every temporary file not dated in the future, a
    ///     just-written one included, and keeps one dated in the future and every other entry.
    /// </summary>
    [Fact]
    public void Scope_DeleteStaleTemporaries_ZeroAge_RemovesEveryTemporaryNotDatedInFuture()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("out/.fs-000000000001.tmp");
            tree.Write("out/.fs-000000000002.tmp");
            File.SetLastWriteTimeUtc(tree.R("out/.fs-000000000002.tmp"), DateTime.UtcNow.AddHours(-1));
            tree.Write("out/.fs-000000000003.tmp");
            File.SetLastWriteTimeUtc(tree.R("out/.fs-000000000003.tmp"), DateTime.UtcNow.AddHours(1));
            tree.Write("out/report.txt");
            using var scope = tree.OpenScope(mode);

            // Act
            var deleted = scope.DeleteStaleTemporaries("out", TimeSpan.Zero);

            // Assert
            Assert.Equal(2, deleted);
            Assert.Equal(
                [".fs-000000000003.tmp", "report.txt"],
                Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///     Validates that the cleanup is refused, nothing removed, by a read-only scope (Denied), for a folder outside the
    ///     roots (OutsideRoots), through a link to the outside in the within mode (OutsideRoots) and the block mode
    ///     (LinkRefused), and for a missing folder or a file (NotFound), by the throwing and the Try forms.
    /// </summary>
    [Fact]
    public void Scope_DeleteStaleTemporaries_ReadOnlyOutsideRootsAndThroughLink_RefusedNothingRemoved()
    {
        // Arrange: outside/.fs-..1.tmp is an old temporary file reachable through root/out, a link to the outside folder
        using var tree = new TestTree();
        tree.Write(".fs-000000000002.tmp");
        File.SetLastWriteTimeUtc(tree.R(".fs-000000000002.tmp"), DateTime.UtcNow.AddDays(-1));
        File.WriteAllText(tree.O(".fs-000000000001.tmp"), TestTree.Secret);
        File.SetLastWriteTimeUtc(tree.O(".fs-000000000001.tmp"), DateTime.UtcNow.AddDays(-1));
        tree.FolderLink("out", tree.Outside);
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);
        var before = tree.OutsideSnapshot();

        // Act
        readOnly.TryDeleteStaleTemporaries(".", TimeSpan.Zero, out var deniedCount, out var denied);
        within.TryDeleteStaleTemporaries("../outside", TimeSpan.Zero, out _, out var outside);
        within.TryDeleteStaleTemporaries("out", TimeSpan.Zero, out _, out var throughLink);
        block.TryDeleteStaleTemporaries("out", TimeSpan.Zero, out _, out var blocked);
        within.TryDeleteStaleTemporaries("missing", TimeSpan.Zero, out _, out var missing);
        var thrown = Assert.Throws<PathAccessException>(() => block.DeleteStaleTemporaries("out", TimeSpan.Zero));
        Assert.Throws<FileNotFoundException>(() => within.DeleteStaleTemporaries(".fs-000000000002.tmp", TimeSpan.Zero));

        // Assert
        Assert.Equal(0, deniedCount);
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.Equal(PathFault.OutsideRoots, throughLink.Fault);
        Assert.Equal(PathFault.LinkRefused, blocked.Fault);
        Assert.Equal(PathFault.NotFound, missing.Fault);
        Assert.Equal(PathFault.LinkRefused, thrown.Fault);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.True(File.Exists(tree.R(".fs-000000000002.tmp")));
    }

    /// <summary>
    ///     Validates that the Try form reports the number removed with an allowed, unreduced decision for the folder as
    ///     written, and an allowed decision with zero when nothing is old enough.
    /// </summary>
    [Fact]
    public void Scope_TryDeleteStaleTemporaries_Allowed_ReportsCountAndDecision()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/.fs-000000000001.tmp");
        File.SetLastWriteTimeUtc(tree.R("a/.fs-000000000001.tmp"), DateTime.UtcNow.AddDays(-1));
        tree.Write("b/.fs-000000000002.tmp");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var cleaned = scope.TryDeleteStaleTemporaries("a", TimeSpan.FromHours(1), out var deleted, out var decision);
        var young = scope.TryDeleteStaleTemporaries("b", TimeSpan.FromHours(1), out var none, out var youngDecision);

        // Assert
        Assert.True(cleaned);
        Assert.Equal(1, deleted);
        Assert.True(decision.IsAllowed);
        Assert.False(decision.ReducedGuarantees);
        Assert.Equal("a", decision.Input);
        Assert.True(young);
        Assert.Equal(0, none);
        Assert.True(youngDecision.IsAllowed);
        Assert.True(File.Exists(tree.R("b/.fs-000000000002.tmp")));
    }

    /// <summary>
    ///     Validates that a read-only scope refuses every change with Denied before any I/O, in the throwing and the
    ///     decision-returning forms, while reads are allowed.
    /// </summary>
    [Fact]
    public void Scope_ReadOnly_ChangesDeniedReadsAllowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Folder("e");
        using var scope = tree.OpenScope(LinkMode.Within, readOnly: true);

        // Act
        var write = Assert.Throws<PathAccessException>(() => scope.WriteAllText("f.txt", "X"));
        scope.TryCreateNew("new.txt", out var stream, out var create);
        scope.TryDelete("f.txt", out var delete);
        scope.TryDeleteEmptyFolder("e", out var deleteFolder);
        scope.TryDeleteIf("f.txt", _ => true, out _, out var deleteIf);
        var checkWrite = scope.Check("f.txt", ScopeAccess.Write);
        var checkRead = scope.Check("f.txt", ScopeAccess.Read);

        // Assert
        Assert.True(scope.IsReadOnly);
        Assert.Equal(PathFault.Denied, write.Fault);
        Assert.Null(stream);
        Assert.Equal(PathFault.Denied, create.Fault);
        Assert.Equal(PathFault.Denied, delete.Fault);
        Assert.Equal(PathFault.Denied, deleteFolder.Fault);
        Assert.True(Directory.Exists(tree.R("e")));
        Assert.Equal(PathFault.Denied, deleteIf.Fault);
        Assert.Equal(PathFault.Denied, checkWrite.Fault);
        Assert.True(checkRead.IsAllowed);
        Assert.Equal(TestTree.Inside, scope.ReadAllText("f.txt"));
        Assert.False(File.Exists(tree.R("new.txt")));
    }

    /// <summary>
    ///     Validates that every decision-returning form reports the same fault and message as the exception of its throwing
    ///     form.
    /// </summary>
    [Fact]
    public void Scope_TryForms_SameFaultAndMessageAsThrowingForms()
    {
        // Arrange: every operation refused for a path outside the roots
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Block);
        const string path = "../outside/f.txt";
        var decisions = new List<PathDecision>();
        scope.TryOpenRead(path, out _, out var d1);
        scope.TryReadAllBytes(path, out _, out var d2);
        scope.TryReadAllText(path, out _, out var d3);
        scope.TryList(path, out _, out var d4);
        scope.TryGetInfo(path, out _, out var d5);
        scope.TryWriteFile(path, "X"u8, out var d6);
        scope.TryWriteAllText(path, "X", out var d7);
        scope.TryCreateNew(path, out _, out var d8);
        scope.TryDelete(path, out var d9);
        scope.TryCreateOrReplace(path, out _, out var d10);
        scope.TryExists(path, out _, out var d11);
        scope.TryFileExists(path, out _, out var d12);
        scope.TryFolderExists(path, out _, out var d13);
        scope.TryDeleteEmptyFolder(path, out var d14);
        scope.TryDeleteIf(path, _ => true, out _, out var d15);
        decisions.AddRange([d1, d2, d3, d4, d5, d6, d7, d8, d9, d10, d11, d12, d13, d14, d15]);

        // Act
        var errors = new Action[]
        {
            () => scope.OpenRead(path), () => scope.ReadAllBytes(path), () => scope.ReadAllText(path), () => scope.List(path),
            () => scope.GetInfo(path), () => scope.WriteFile(path, "X"u8), () => scope.WriteAllText(path, "X"),
            () => scope.CreateNew(path), () => scope.Delete(path), () => scope.CreateOrReplace(path),
            () => scope.Exists(path), () => scope.FileExists(path), () => scope.FolderExists(path),
            () => scope.DeleteEmptyFolder(path), () => scope.DeleteIf(path, _ => true),
        }.Select(action => Assert.Throws<PathAccessException>(action)).ToList();

        // Assert
        Assert.All(decisions, decision => Assert.Equal(PathFault.OutsideRoots, decision.Fault));
        Assert.Equal(decisions.Select(decision => decision.Message), errors.Select(error => error.Message));
    }

    /// <summary>
    ///     Validates the lexical operations: Check decides on the form and the roots without I/O and is never marked
    ///     reduced, and Resolve resolves against the base folder.
    /// </summary>
    [Fact]
    public void Scope_CheckAndResolve_LexicalOnly()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var outside = scope.Check("../outside/f.txt", ScopeAccess.Read);
        var missing = scope.Check("not/yet/there.txt", ScopeAccess.Write);
        var resolved = scope.Resolve("a/../b.txt");

        // Assert
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.True(missing.IsAllowed);
        Assert.False(missing.ReducedGuarantees);
        Assert.Equal(tree.R("b.txt"), resolved);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(PathFault.DriveRelative, Assert.Throws<PathException>(() => scope.Resolve("C:x")).Fault);
        }
    }

    /// <summary>
    ///     Validates that Check refuses an access kind other than read or write with ArgumentOutOfRangeException, in a
    ///     read-only and in a writable scope, so an undefined value can never be decided as a read and bypass the
    ///     read-only rule.
    /// </summary>
    [Fact]
    public void Scope_Check_UndefinedAccess_ThrowsArgumentOutOfRange()
    {
        // Arrange
        using var tree = new TestTree();
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);
        using var writable = tree.OpenScope(LinkMode.Within);

        foreach (var access in new[] { (ScopeAccess)2, (ScopeAccess)(-1) })
        {
            // Act
            var readOnlyError = Assert.Throws<ArgumentOutOfRangeException>(() => readOnly.Check("f.txt", access));
            var writableError = Assert.Throws<ArgumentOutOfRangeException>(() => writable.Check("f.txt", access));

            // Assert
            Assert.Equal("access", readOnlyError.ParamName);
            Assert.Equal(access, readOnlyError.ActualValue);
            Assert.Equal("access", writableError.ParamName);
        }

        // Assert: the defined values still decide
        Assert.Equal(PathFault.Denied, readOnly.Check("f.txt", ScopeAccess.Write).Fault);
        Assert.True(readOnly.Check("f.txt", ScopeAccess.Read).IsAllowed);
    }

    /// <summary>
    ///     Validates that disposing a scope closes its held root handles and that every operation afterwards throws
    ///     ObjectDisposedException.
    /// </summary>
    [Fact]
    public void Scope_Dispose_ClosesRootsAndRefusesOperations()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var scope = tree.OpenScope(LinkMode.Block, primitives);
        scope.ReadAllText("f.txt");

        // Act
        scope.Dispose();
        scope.Dispose();

        // Assert
        Assert.Empty(primitives.Leaked());
        Assert.Throws<ObjectDisposedException>(() => scope.ReadAllText("f.txt"));
        Assert.Throws<ObjectDisposedException>(() => scope.WriteAllText("f.txt", "X"));
        Assert.Throws<ObjectDisposedException>(() => scope.Check("f.txt", ScopeAccess.Read));
    }

    /// <summary>
    ///     Validates that with reduced guarantees accepted every operation that meets a folder or entry not on a known local
    ///     file system reports it, in its decision and its result, while the same operations on the local file system do
    ///     not, and that without the opt-in every such operation is refused with NetworkRefused.
    /// </summary>
    [Fact]
    public void Scope_ReducedGuarantees_EveryOperationReportsCrossing()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        tree.Write("mnt/del.txt");
        tree.Write("f.txt");
        tree.Write("del.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) => real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase)
                ? FileSystemLocality.Unknown
                : locality,
        };
        using var refusing = tree.OpenScope(LinkMode.Block, primitives);
        using var accepting = tree.OpenScope(LinkMode.Block, primitives, acceptReducedGuarantees: true);

        // Act
        var crossed = Operations(accepting, "mnt");
        var local = Operations(accepting, string.Empty);
        var refused = Operations(refusing, "mnt");

        // Assert
        Assert.True(accepting.HasRaceSafety);
        Assert.All(crossed, r => Assert.True(r.Decision.IsAllowed && r.Decision.ReducedGuarantees && r.ResultFlag != false, r.Name));
        Assert.All(local, r => Assert.True(r.Decision.IsAllowed && !r.Decision.ReducedGuarantees && r.ResultFlag != true, r.Name));
        Assert.All(refused, r => Assert.Equal(PathFault.NetworkRefused, r.Decision.Fault));
    }

    /// <summary>
    ///     Validates that in a scope that reports race safety each form whose result cannot carry the reduced flag refuses
    ///     an operation that would cross a file system not known to be local with NetworkRefused, before any change, and
    ///     that the matching Try form performs the same operation and marks it reduced.
    /// </summary>
    [Fact]
    public void Scope_PlainResultForms_ReducedInRaceSafeScope_RefusedNothingChanged()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "OLD");
        tree.Write("mnt/del.txt", "DEL");
        tree.Folder("mnt/empty");
        tree.Write("mnt/cond.txt", "COND");
        tree.Write("mnt/stale/.fs-000000000001.tmp", "STALE");
        File.SetLastWriteTimeUtc(tree.R("mnt/stale/.fs-000000000001.tmp"), DateTime.UtcNow.AddDays(-1));
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = UnknownBelow(mnt) };
        using var scope = tree.OpenScope(LinkMode.Block, primitives, acceptReducedGuarantees: true);
        var plainForms = new (string Name, Action Run)[]
        {
            ("ReadAllBytes", () => scope.ReadAllBytes("mnt/f.txt")),
            ("ReadAllText", () => scope.ReadAllText("mnt/f.txt")),
            ("Exists", () => scope.Exists("mnt/f.txt")),
            ("WriteFile", () => scope.WriteFile("mnt/f.txt", "NEW"u8)),
            ("WriteAllText", () => scope.WriteAllText("mnt/new/w.txt", "NEW")),
            ("CreateNew", () => scope.CreateNew("mnt/n.txt").Dispose()),
            ("Delete", () => scope.Delete("mnt/del.txt")),
            ("DeleteEmptyFolder", () => scope.DeleteEmptyFolder("mnt/empty")),
            ("DeleteIf", () => scope.DeleteIf("mnt/cond.txt", _ => true)),
            ("DeleteStaleTemporaries", () => scope.DeleteStaleTemporaries("mnt/stale", TimeSpan.Zero)),
        };
        var before = Snapshot(mnt);

        // Act: every plain form, then every matching Try form
        var errors = plainForms.Select(form => (form.Name, Error: Record.Exception(form.Run))).ToList();
        var after = Snapshot(mnt);
        scope.TryReadAllBytes("mnt/f.txt", out _, out var readBytes);
        scope.TryReadAllText("mnt/f.txt", out _, out var readText);
        scope.TryGetInfo("mnt/f.txt", out _, out var info);
        scope.TryWriteFile("mnt/f.txt", "NEW"u8, out var write);
        scope.TryWriteAllText("mnt/new/w.txt", "NEW", out var writeText);
        scope.TryCreateNew("mnt/n.txt", out var stream, out var create);
        stream?.Dispose();
        scope.TryDelete("mnt/del.txt", out var delete);
        scope.TryDeleteEmptyFolder("mnt/empty", out var deleteFolder);
        scope.TryDeleteIf("mnt/cond.txt", _ => true, out var conditionallyDeleted, out var deleteIf);
        scope.TryDeleteStaleTemporaries("mnt/stale", TimeSpan.Zero, out var staleDeleted, out var stale);

        // Assert
        Assert.True(scope.HasRaceSafety);
        Assert.All(errors, e => Assert.Equal(PathFault.NetworkRefused, Assert.IsType<PathAccessException>(e.Error).Fault));
        Assert.All(errors, e => Assert.Contains("Try form", ((PathAccessException)e.Error!).Hint, StringComparison.Ordinal));
        Assert.Equal(before, after);
        Assert.All(
            new[] { readBytes, readText, info, write, writeText, create, delete, deleteFolder, deleteIf, stale },
            decision => Assert.True(decision.IsAllowed && decision.ReducedGuarantees, decision.Input));
        Assert.Equal("NEW", File.ReadAllText(tree.R("mnt/new/w.txt")));
        Assert.False(File.Exists(tree.R("mnt/del.txt")));
        Assert.False(Directory.Exists(tree.R("mnt/empty")));
        Assert.True(conditionallyDeleted);
        Assert.False(File.Exists(tree.R("mnt/cond.txt")));
        Assert.Equal(1, staleDeleted);
        Assert.False(File.Exists(tree.R("mnt/stale/.fs-000000000001.tmp")));
    }

    /// <summary>
    ///     Validates that in a scope that reports race safety the throwing forms whose result object carries the reduced
    ///     flag (OpenRead, List, and GetInfo) perform an operation that crosses a file system not known to be local and
    ///     report it in that object.
    /// </summary>
    [Fact]
    public void Scope_ResultObjectForms_ReducedInRaceSafeScope_ProceedMarked()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "OLD");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = UnknownBelow(tree.R("mnt")) };
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        using var file = scope.OpenRead("mnt/f.txt");
        var listing = scope.List("mnt");
        var info = scope.GetInfo("mnt/f.txt");

        // Assert
        Assert.True(scope.HasRaceSafety);
        Assert.True(file.ReducedGuarantees);
        Assert.True(listing.ReducedGuarantees);
        Assert.Equal(["f.txt"], listing.Select(entry => entry.Name));
        Assert.True(info.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that in a scope that reports no race safety (a root not on a known local file system, with the
    ///     opt-in) every form whose result cannot carry the reduced flag proceeds, because the scope's report covers it.
    /// </summary>
    [Fact]
    public void Scope_PlainResultForms_ScopeWithoutRaceSafety_Proceed()
    {
        // Arrange: every handle is reported on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        tree.Write("del.txt", "DEL");
        tree.Folder("empty");
        tree.Write("cond.txt", "COND");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Unknown };
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        var bytes = scope.ReadAllBytes("f.txt");
        var text = scope.ReadAllText("f.txt");
        var exists = scope.Exists("f.txt");
        scope.WriteFile("f.txt", "NEW"u8);
        scope.WriteAllText("sub/w.txt", "TEXT");
        using (var stream = scope.CreateNew("n.txt"))
        {
            stream.WriteByte((byte)'N');
        }

        scope.Delete("del.txt");
        scope.DeleteEmptyFolder("empty");
        var conditional = scope.DeleteIf("cond.txt", _ => true);

        // Assert
        Assert.False(scope.HasRaceSafety);
        Assert.Equal("OLD"u8.ToArray(), bytes);
        Assert.Equal("OLD", text);
        Assert.True(exists);
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
        Assert.Equal("TEXT", File.ReadAllText(tree.R("sub/w.txt")));
        Assert.Equal("N", File.ReadAllText(tree.R("n.txt")));
        Assert.False(File.Exists(tree.R("del.txt")));
        Assert.False(Directory.Exists(tree.R("empty")));
        Assert.True(conditional);
        Assert.False(File.Exists(tree.R("cond.txt")));
    }

    /// <summary>
    ///     Builds a locality mapping that reports a folder and everything below it on an unknown file system.
    /// </summary>
    /// <param name="folder">The folder's real path.</param>
    /// <returns>The mapping for <see cref="FaultInjectingPrimitives.MapLocality"/>.</returns>
    private static Func<string?, FileSystemLocality, FileSystemLocality> UnknownBelow(string folder) =>
        (real, locality) => real is not null && real.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            ? FileSystemLocality.Unknown
            : locality;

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

    /// <summary>
    ///     Validates that a glob refuses null patterns and a disposed scope, and that a pattern the options make invalid
    ///     throws InvalidPattern.
    /// </summary>
    [Fact]
    public void Scope_Glob_AfterDispose_ThrowsObjectDisposed()
    {
        // Arrange
        using var tree = new TestTree();
        var scope = tree.OpenScope(LinkMode.Block);
        var overCap = PatternList.Of(string.Concat(Enumerable.Repeat("{a,b,c}", 6)));

        // Act
        var nullError = Assert.Throws<ArgumentNullException>(() => scope.Glob(null!));
        var invalid = Assert.Throws<PathException>(() => scope.Glob(overCap, new GlobOptions { Braces = true }));
        scope.Dispose();
        var disposed = Assert.Throws<ObjectDisposedException>(() => scope.Glob(PatternList.Of("*")));

        // Assert
        Assert.Equal("patterns", nullError.ParamName);
        Assert.Equal(PathFault.InvalidPattern, invalid.Fault);
        Assert.NotNull(disposed);
    }

    /// <summary>
    ///     Validates that a pattern whose base the scope refuses gives a refused diagnostic, never an exception, and that
    ///     the other patterns of the list still match.
    /// </summary>
    [Fact]
    public void Scope_Glob_RefusedBase_DiagnosticNotException()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("*.txt", "../outside/*.txt"));

        // Assert
        Assert.Equal(tree.R("a.txt"), Assert.Single(result.Matches).FullPath);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((PathDiagnosticKind.Refused, PathFault.OutsideRoots), (diagnostic.Kind, diagnostic.Fault));
        Assert.Contains("outside the allowed roots", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that a trusted scope created without a base folder uses the working directory at creation, never
    ///     changing it.
    /// </summary>
    [Fact]
    public void Scope_Trusted_NoBase_UsesWorkingDirectoryAtCreation()
    {
        // Arrange
        var expected = FsPath.Normalize(Environment.CurrentDirectory);

        // Act
        using var scope = Scope.Trusted();

        // Assert
        Assert.Equal(expected, scope.BaseDirectory);
        Assert.Equal(LinkMode.Follow, scope.LinkMode);
        Assert.False(scope.IsContained);
        Assert.Equal(FsPath.Join(expected, "x.txt"), scope.Resolve("x.txt"));
    }

    /// <summary>
    ///     Validates that a trusted scope needs no disposal: it holds no handles, so a folder it was used on can be
    ///     deleted while the scope is still referenced.
    /// </summary>
    [Fact]
    public void Scope_Trusted_NotDisposed_HoldsNoHandles()
    {
        // Arrange
        var tree = new TestTree();
        var scope = Scope.Trusted(tree.Root);
        scope.WriteAllText("a/b.txt", "B");

        // Act: delete the tree while the scope is alive
        tree.Dispose();

        // Assert
        Assert.False(Directory.Exists(tree.Base));
        GC.KeepAlive(scope);
    }

    /// <summary>
    ///     Validates that FileExists and FolderExists tell files from folders and from missing entries while Exists is
    ///     true for every kind of entry, in every link mode.
    /// </summary>
    [Fact]
    public void Scope_FileExists_FileFolderAndMissing_OnlyTheMatchingKindIsTrue()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt");
            tree.Folder("dir");
            using var scope = tree.OpenScope(mode);

            // Act and assert
            Assert.True(scope.FileExists("a.txt"), mode.ToString());
            Assert.False(scope.FileExists("dir"), mode.ToString());
            Assert.False(scope.FileExists("missing.txt"), mode.ToString());
            Assert.True(scope.FolderExists("dir"), mode.ToString());
            Assert.False(scope.FolderExists("a.txt"), mode.ToString());
            Assert.False(scope.FolderExists("missing"), mode.ToString());
            Assert.True(scope.Exists("a.txt"), mode.ToString());
            Assert.True(scope.Exists("dir"), mode.ToString());
            Assert.False(scope.Exists("missing"), mode.ToString());
        }
    }

    /// <summary>
    ///     Validates that a log written entry by entry through CreateOrReplace replaces the previous file at open time
    ///     and that each flushed entry is visible to a reader that shares deletion while the stream is still open.
    /// </summary>
    [Fact]
    public void Scope_CreateOrReplace_LogWrittenEntryByEntry_PreviousReplacedAtOpenAndVisibleWhileWriting()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("logs/run.log", "PREVIOUS-RUN-LOG");
            using var scope = tree.OpenScope(mode);

            // Act
            using var stream = scope.CreateOrReplace("logs/run.log");
            var lengthAtOpen = new FileInfo(tree.R("logs/run.log")).Length;
            using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine("entry 1");
            var afterFirst = ScopeTestExtensions.ReadShared(tree.R("logs/run.log"));
            writer.WriteLine("entry 2");
            var afterSecond = ScopeTestExtensions.ReadShared(tree.R("logs/run.log"));

            // Assert
            Assert.Equal(0, lengthAtOpen);
            Assert.Equal("entry 1" + writer.NewLine, afterFirst);
            Assert.Equal("entry 1" + writer.NewLine + "entry 2" + writer.NewLine, afterSecond);
            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that the real path of a log can be read while its CreateOrReplace stream is open: on Windows the
    ///     stream holds delete access, which refuses an open that reads data, so the query opens for attributes only.
    /// </summary>
    [Fact]
    public void Scope_TryGetRealPath_CreateOrReplaceStreamOpen_ReturnsRealPath()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: the expected real path is read before the stream opens, because the test helper reads data
            using var tree = new TestTree();
            tree.Write("logs/run.log", "PREVIOUS");
            var expected = TestTree.RealPathOf(tree.R("logs/run.log"));
            using var scope = tree.OpenScope(mode);
            using var stream = scope.CreateOrReplace("logs/run.log");

            // Act
            var found = scope.TryGetRealPath("logs/run.log", out var realPath, out var decision);
            var info = scope.GetInfo("logs/run.log");

            // Assert
            Assert.True(found, mode + ": " + decision);
            Assert.Equal(expected, realPath);
            Assert.Equal(expected, info.FinalPath);
            Assert.Equal(EntryKind.File, info.Kind);
        }
    }

    /// <summary>
    ///     Validates that a log opened through CreateOrReplace is the same file as itself under the same spelling, a
    ///     different spelling (upper case where the folder ignores case, as probed, otherwise a dot segment), and a hard
    ///     link to it, while its stream is still open.
    /// </summary>
    [Fact]
    public void Scope_TryIsSameFile_CreateOrReplaceStreamOpen_SameSpellingOtherSpellingAndHardLinkSame()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: the hard link is made to the new file the stream holds, and the other spelling is the upper-case
            // name where the tree's folder ignores case (probed, not assumed from the operating system) and a dot
            // segment where it does not
            using var tree = new TestTree();
            tree.Write("logs/run.log", "PREVIOUS");
            var otherSpelling = tree.IgnoresCase() ? "LOGS/RUN.LOG" : "logs/./run.log";
            using var scope = tree.OpenScope(mode, allowHardLinks: true);
            using var stream = scope.CreateOrReplace("logs/run.log");
            tree.HardLink("logs/linked.log", tree.R("logs/run.log"));

            // Act
            var same = scope.TryIsSameFile("logs/run.log", "logs/run.log", out var isSame, out var sameDecision);
            var other = scope.TryIsSameFile("logs/run.log", otherSpelling, out var isOther, out var otherDecision);
            var linked = scope.TryIsSameFile("logs/run.log", "logs/linked.log", out var isLinked, out var linkedDecision);

            // Assert
            Assert.True(same && isSame, mode + ": " + sameDecision);
            Assert.True(other && isOther, mode + ": " + otherDecision);
            Assert.True(linked && isLinked, mode + ": " + linkedDecision);
        }
    }

    /// <summary>
    ///     Validates that CreateOrReplace refuses a read-only scope, a path outside the roots, and a link in the folder
    ///     chain of a blocking scope, and that every refusal leaves the previous file and the outside folder intact.
    /// </summary>
    [Fact]
    public void Scope_CreateOrReplace_ReadOnlyOutsideRootsAndLinkBlocked_RefusedPreviousKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.log", "PREVIOUS");
        tree.FolderLink("link", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var readOnly = tree.OpenScope(LinkMode.Block, readOnly: true);
        using var blocking = tree.OpenScope(LinkMode.Block);

        // Act
        var denied = Assert.Throws<PathAccessException>(() => readOnly.CreateOrReplace("f.log"));
        var outside = Assert.Throws<PathAccessException>(() => blocking.CreateOrReplace("../outside/f.log"));
        var linked = blocking.TryCreateOrReplace("link/secret.txt", out var linkedStream, out var linkedDecision);

        // Assert
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.False(linked);
        Assert.Null(linkedStream);
        Assert.Equal(PathFault.LinkRefused, linkedDecision.Fault);
        Assert.Equal("PREVIOUS", File.ReadAllText(tree.R("f.log")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that TryCreateOrReplace reports the same fault and message as the exception of CreateOrReplace, and
    ///     that a folder at the destination is refused as not a regular file in both forms.
    /// </summary>
    [Fact]
    public void Scope_TryCreateOrReplace_SameFaultAndMessageAsThrowingForm()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("d/x.txt");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var tried = scope.TryCreateOrReplace("d", out var stream, out var decision);
        var error = Assert.Throws<PathAccessException>(() => scope.CreateOrReplace("d"));

        // Assert
        Assert.False(tried);
        Assert.Null(stream);
        Assert.Equal(PathFault.NotRegularFile, decision.Fault);
        Assert.Equal(decision.Fault, error.Fault);
        Assert.Equal(decision.Message, error.Message);
        Assert.True(File.Exists(tree.R("d/x.txt")));
    }

    /// <summary>
    ///     Validates that in a scope that reports race safety CreateOrReplace refuses, before any change, a replacement
    ///     that would cross a file system not known to be local, and that TryCreateOrReplace performs it and marks it
    ///     reduced.
    /// </summary>
    [Fact]
    public void Scope_CreateOrReplace_ReducedUnreported_RefusedNetworkRefused()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.log", "OLD");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = UnknownBelow(mnt) };
        using var scope = tree.OpenScope(LinkMode.Block, primitives, acceptReducedGuarantees: true);

        // Act
        var error = Assert.Throws<PathAccessException>(() => scope.CreateOrReplace("mnt/f.log"));
        var unchanged = File.ReadAllText(tree.R("mnt/f.log"));
        var tried = scope.TryCreateOrReplace("mnt/f.log", out var stream, out var decision);
        stream?.Dispose();

        // Assert
        Assert.Equal(PathFault.NetworkRefused, error.Fault);
        Assert.Equal("OLD", unchanged);
        Assert.True(tried);
        Assert.True(decision.IsAllowed && decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that the stream CreateOrReplace returns is write-only: it can be written and cannot be read.
    /// </summary>
    [Fact]
    public void Scope_CreateOrReplace_Stream_WriteOnlyNotReadable()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        using var stream = scope.CreateOrReplace("w.log");

        // Assert
        Assert.True(stream.CanWrite);
        Assert.False(stream.CanRead);
    }

    /// <summary>
    ///     Validates that the Try existence checks answer true for a question that ran, with the matching answer for a
    ///     file, a folder, and a missing entry, in every link mode.
    /// </summary>
    [Fact]
    public void Scope_TryFileExists_FileFolderMissing_AnsweredTrueWithMatchingExists()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt");
            tree.Folder("dir");
            using var scope = tree.OpenScope(mode);

            // Act
            var file = scope.TryFileExists("a.txt", out var fileExists, out var fileDecision);
            var fileAsFolder = scope.TryFolderExists("a.txt", out var fileIsFolder, out _);
            var folder = scope.TryFolderExists("dir", out var folderExists, out _);
            var folderAsFile = scope.TryFileExists("dir", out var folderIsFile, out _);
            var missing = scope.TryFileExists("missing.txt", out var missingExists, out var missingDecision);
            var anyFile = scope.TryExists("a.txt", out var anyFileExists, out _);
            var anyFolder = scope.TryExists("dir", out var anyFolderExists, out _);
            var anyMissing = scope.TryExists("missing", out var anyMissingExists, out _);

            // Assert
            var name = mode.ToString();
            Assert.True(file && fileAsFolder && folder && folderAsFile && missing && anyFile && anyFolder && anyMissing, name);
            Assert.True(fileExists, name);
            Assert.True(fileDecision.IsAllowed, name);
            Assert.False(fileIsFolder, name);
            Assert.True(folderExists, name);
            Assert.False(folderIsFile, name);
            Assert.False(missingExists, name);
            Assert.True(missingDecision.IsAllowed, name);
            Assert.True(anyFileExists, name);
            Assert.True(anyFolderExists, name);
            Assert.False(anyMissingExists, name);
        }
    }

    /// <summary>
    ///     Validates that on every operating system an invalid name (NUL), a link in a blocking scope, and a path outside
    ///     the roots are not answered: false with the refusal in the decision, the same fault as the throwing form.
    /// </summary>
    [Fact]
    public void Scope_TryFileExists_InvalidNameAndRefusals_NotAnsweredFalseWithFault()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var invalid = scope.TryFileExists("bad\0name.pdf", out var invalidExists, out var invalidDecision);
        var linked = scope.TryFileExists("link/secret.txt", out var linkedExists, out var linkedDecision);
        var outside = scope.TryExists("../outside/secret.txt", out var outsideExists, out var outsideDecision);
        var thrown = Assert.Throws<PathAccessException>(() => scope.FileExists("link/secret.txt"));

        // Assert
        Assert.False(invalid);
        Assert.False(invalidExists);
        Assert.Equal(PathFault.InvalidName, invalidDecision.Fault);
        Assert.False(linked);
        Assert.False(linkedExists);
        Assert.Equal(PathFault.LinkRefused, linkedDecision.Fault);
        Assert.Equal(thrown.Fault, linkedDecision.Fault);
        Assert.False(outside);
        Assert.False(outsideExists);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
    }

    /// <summary>
    ///     Validates that a name with a colon and a page range such as "a.pdf:1-3" is not answered on Windows, where it
    ///     names an alternate data stream (Windows only).
    /// </summary>
    [Fact]
    public void Scope_TryFileExists_AlternateStreamName_NotAnsweredAlternateStream()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a colon names an alternate data stream on Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a.pdf");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var answered = scope.TryFileExists("a.pdf:1-3", out var exists, out var decision);

        // Assert
        Assert.False(answered);
        Assert.False(exists);
        Assert.Equal(PathFault.AlternateStream, decision.Fault);
    }

    /// <summary>
    ///     Validates that a name with a colon and a page range such as "a.pdf:1-3" is an ordinary missing file on Linux and
    ///     macOS: answered, false (Linux and macOS only).
    /// </summary>
    [Fact]
    public void Scope_TryFileExists_ColonName_AnsweredFalseWhenMissing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a colon is an ordinary name character on Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a.pdf");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var answered = scope.TryFileExists("a.pdf:1-3", out var exists, out var decision);

        // Assert
        Assert.True(answered);
        Assert.False(exists);
        Assert.True(decision.IsAllowed);
    }

    /// <summary>
    ///     Validates that a hard-linked file in a contained scope is not answered: false with HardLinkRefused, as the
    ///     throwing form refuses it, unless hard links are allowed.
    /// </summary>
    [Fact]
    public void Scope_TryFileExists_HardLinkedInContainedScope_NotAnsweredHardLinkRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var answered = scope.TryFileExists("hl.txt", out var exists, out var decision);
        var thrown = Assert.Throws<PathAccessException>(() => scope.FileExists("hl.txt"));

        // Assert
        Assert.False(answered);
        Assert.False(exists);
        Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
        Assert.Equal(PathFault.HardLinkRefused, thrown.Fault);
    }

    /// <summary>
    ///     Validates that a missing entry below a folder on a file system not known to be local is answered false with
    ///     the reduced mark kept, and that a missing entry on the local file system is answered unmarked.
    /// </summary>
    [Fact]
    public void Scope_TryFileExists_MissingBelowReducedFolder_AnsweredFalseKeepsReducedMark()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "OLD");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = UnknownBelow(tree.R("mnt")) };
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        var file = scope.TryFileExists("mnt/missing.txt", out var fileExists, out var fileDecision);
        var any = scope.TryExists("mnt/deeper/missing", out var anyExists, out var anyDecision);
        var folder = scope.TryFolderExists("mnt/missing", out var folderExists, out var folderDecision);
        var local = scope.TryFileExists("missing.txt", out var localExists, out var localDecision);

        // Assert
        Assert.True(file && any && folder && local);
        Assert.False(fileExists || anyExists || folderExists || localExists);
        Assert.True(fileDecision.IsAllowed && fileDecision.ReducedGuarantees);
        Assert.True(anyDecision.IsAllowed && anyDecision.ReducedGuarantees);
        Assert.True(folderDecision.IsAllowed && folderDecision.ReducedGuarantees);
        Assert.True(localDecision.IsAllowed && !localDecision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that the real path of a missing leaf behind a folder link is the link target's real path plus the
    ///     missing names, that an existing entry reports its final path, and that a missing ancestor chain is handled.
    /// </summary>
    [Fact]
    public void Scope_TryGetRealPath_MissingLeafBehindFolderLink_ResolvesLinkKeepsMissingNames()
    {
        // Arrange: root/link -> outside
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        tree.Write("a.txt");
        using var scope = tree.OpenScope(LinkMode.Follow);
        var outside = TestTree.RealPathOf(tree.Outside);

        // Act
        var missing = scope.TryGetRealPath("link/new.txt", out var missingPath, out var missingDecision);
        var deep = scope.TryGetRealPath("link/x/y/z.txt", out var deepPath, out _);
        var existing = scope.TryGetRealPath("link/f.txt", out var existingPath, out _);
        var viaLink = scope.GetRealPath("link/new.txt");
        var underFile = scope.TryGetRealPath("a.txt/child", out var filePath, out var fileDecision);

        // Assert
        Assert.True(missing);
        Assert.True(missingDecision.IsAllowed);
        Assert.Equal(FsPath.Join(outside, "new.txt"), missingPath);
        Assert.Equal(viaLink, missingPath);
        Assert.True(deep);
        Assert.Equal(FsPath.Join(outside, "x", "y", "z.txt"), deepPath);
        Assert.True(existing);
        Assert.Equal(FsPath.Join(outside, "f.txt"), existingPath);
        Assert.False(underFile);
        Assert.Null(filePath);
        Assert.Equal(PathFault.NotFound, fileDecision.Fault);
    }

    /// <summary>
    ///     Validates that the real path of a missing leaf is refused outside the roots in the contained modes, and that
    ///     the throwing form reports a missing everything as a missing entry.
    /// </summary>
    [Fact]
    public void Scope_TryGetRealPath_OutsideRootsAndNothingExists_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var outside = scope.TryGetRealPath("../outside/new.txt", out _, out var decision);

        // Assert
        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, decision.Fault);
        Assert.Throws<PathAccessException>(() => scope.GetRealPath("../outside/new.txt"));
    }

    /// <summary>
    ///     Validates that two hard links of one file are the same file, that two different files are not, and that the
    ///     entry info carries the identity. The real paths of two hard links are not compared: a platform may report the
    ///     same name for both (macOS can), so only the identity is guaranteed.
    /// </summary>
    [Fact]
    public void Scope_IsSameFile_HardLinksAndDifferentFiles_ComparedByIdentity()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.Write("other.txt");
        tree.HardLink("b.txt", tree.R("a.txt"));
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var hardLinked = scope.IsSameFile("a.txt", "b.txt");
        var different = scope.IsSameFile("a.txt", "other.txt");
        var infoA = scope.GetInfo("a.txt");
        var infoB = scope.GetInfo("b.txt");

        // Assert
        Assert.True(hardLinked);
        Assert.False(different);
        Assert.Equal(infoA.FileId, infoB.FileId);
        Assert.Equal(2, infoA.LinkCount);
    }

    /// <summary>
    ///     Validates that a contained scope refuses to compare a hard-linked file unless hard links are allowed, and that
    ///     a missing path is refused as missing.
    /// </summary>
    [Fact]
    public void Scope_TryIsSameFile_ContainedHardLinkAndMissing_RefusedUnlessAllowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.HardLink("b.txt", tree.R("a.txt"));
        using var strict = tree.OpenScope(LinkMode.Block);
        using var allowing = tree.OpenScope(LinkMode.Block, allowHardLinks: true);

        // Act
        var refused = strict.TryIsSameFile("a.txt", "b.txt", out var sameStrict, out var decision);
        var allowed = allowing.TryIsSameFile("a.txt", "b.txt", out var sameAllowing, out _);
        var missing = allowing.TryIsSameFile("a.txt", "none.txt", out _, out var missingDecision);

        // Assert
        Assert.False(refused);
        Assert.False(sameStrict);
        Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
        Assert.True(allowed);
        Assert.True(sameAllowing);
        Assert.False(missing);
        Assert.Equal(PathFault.NotFound, missingDecision.Fault);
        Assert.Throws<FileNotFoundException>(() => allowing.IsSameFile("a.txt", "none.txt"));
    }

    /// <summary>
    ///     Validates that DeleteTree removes a folder tree in every link mode, is refused by a read-only scope and outside
    ///     the roots, reports a missing path, and that Delete still refuses a folder.
    /// </summary>
    [Fact]
    public void Scope_DeleteTree_FolderTree_RemovedRefusedWhereNotAllowed()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("work/a.txt");
            tree.Write("work/deep/b.txt");
            using var scope = tree.OpenScope(mode);
            using var readOnly = tree.OpenScope(mode, readOnly: true);

            // Act
            var refusedReadOnly = readOnly.TryDeleteTree("work", out var readOnlyDecision);
            var refusedDelete = scope.TryDelete("work", out var deleteDecision);
            var deleted = scope.TryDeleteTree("work", out _);
            var missing = scope.TryDeleteTree("work", out var missingDecision);

            // Assert
            Assert.False(refusedReadOnly, mode.ToString());
            Assert.False(readOnlyDecision.IsAllowed, mode.ToString());
            Assert.False(refusedDelete, mode.ToString());
            Assert.Equal(PathFault.NotRegularFile, deleteDecision.Fault);
            Assert.True(deleted, mode.ToString());
            Assert.False(Directory.Exists(tree.R("work")), mode.ToString());
            Assert.False(missing, mode.ToString());
            Assert.Equal(PathFault.NotFound, missingDecision.Fault);
            Assert.Throws<FileNotFoundException>(() => scope.DeleteTree("work"));
        }
    }

    /// <summary>
    ///     Validates that DeleteTree in a contained scope refuses a folder outside the roots and a root itself, leaving
    ///     the outside tree intact.
    /// </summary>
    [Fact]
    public void Scope_DeleteTree_OutsideRootsAndRoot_RefusedNothingRemoved()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Within);
        var before = tree.OutsideSnapshot();

        // Act
        var outside = scope.TryDeleteTree("../outside", out var outsideDecision);
        var root = scope.TryDeleteTree(".", out var rootDecision);

        // Assert
        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
        Assert.False(root);
        Assert.False(rootDecision.IsAllowed);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.True(Directory.Exists(tree.Root));
    }

    /// <summary>
    ///     Validates that the facade reports the owner rule that no operation destroys a root (decision C16) in both forms:
    ///     DeleteTree of a folder that holds a nested root throws a PathAccessException with NotRegularFile and the Try
    ///     form returns the decision, Delete of the file of a file root throws Denied, and nothing is removed.
    /// </summary>
    [Fact]
    public void Scope_DeleteTreeAndDelete_HolderOfRootAndFileRootFile_RefusedNothingRemoved()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: a/nested is a nested folder root, f/leaf.txt a file root
            using var tree = new TestTree();
            tree.Write("a/nested/n.txt", "N");
            tree.Write("a/sibling.txt", "S");
            tree.Write("f/leaf.txt", "LEAF");
            using var scope = tree.OpenScopeRoots(mode, [tree.Root, tree.R("a/nested"), tree.R("f/leaf.txt")]);

            // Act
            var tree1 = scope.TryDeleteTree("a", out var treeDecision);
            var thrownTree = Assert.Throws<PathAccessException>(() => scope.DeleteTree("a"));
            var delete = scope.TryDelete("f/leaf.txt", out var deleteDecision);
            var thrownDelete = Assert.Throws<PathAccessException>(() => scope.Delete("f/leaf.txt"));

            // Assert
            var label = mode.ToString();
            Assert.False(tree1 || delete, label);
            Assert.Equal(PathFault.NotRegularFile, treeDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, thrownTree.Fault);
            Assert.Equal(PathFault.Denied, deleteDecision.Fault);
            Assert.Equal(PathFault.Denied, thrownDelete.Fault);
            Assert.Equal("N", File.ReadAllText(tree.R("a/nested/n.txt")));
            Assert.Equal("S", File.ReadAllText(tree.R("a/sibling.txt")));
            Assert.Equal("LEAF", File.ReadAllText(tree.R("f/leaf.txt")));
        }
    }

    /// <summary>
    ///     Validates the error guarantees a tool relies on: a missing entry throws FileNotFoundException whose FileName is
    ///     the path as written and whose message is the catalog text, and a refusal carries the fault and the input.
    /// </summary>
    [Fact]
    public void Scope_Errors_MissingAndRefused_FileNameFaultAndInputAsWritten()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var missing = Assert.Throws<FileNotFoundException>(() => scope.ReadAllText("docs/missing.md"));
        var outside = Assert.Throws<PathAccessException>(() => scope.ReadAllText("../secret.txt"));
        scope.TryReadAllText("docs/missing.md", out _, out var decision);

        // Assert
        Assert.Equal("docs/missing.md", missing.FileName);
        Assert.Equal("Path 'docs/missing.md' does not exist.", missing.Message);
        Assert.Equal(missing.Message, decision.Message);
        Assert.Equal(PathFault.NotFound, decision.Fault);
        Assert.Equal("docs/missing.md", decision.Input);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.Equal("../secret.txt", outside.Input);
    }

    /// <summary>
    ///     Validates that a file root reads exactly its file in every form and contained mode, lists its real path in
    ///     <see cref="Scope.Roots"/>, and is writable-looking (not read-only) while still refusing every change.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRoot_ReadsOnlyThatFile()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.Write("other.txt", "CANARY");
            using var scope = tree.OpenScopeRoots(mode, ["README.md"]);

            // Act
            var text = scope.ReadAllText("README.md");
            var bytes = scope.ReadAllBytes("./sub/../README.md");
            using var file = scope.OpenRead(tree.R("README.md"));
            using var reader = new StreamReader(file.Stream);
            var streamed = reader.ReadToEnd();
            var opened = scope.TryOpenRead("README.md", out var tried, out var decision);
            tried?.Dispose();

            // Assert
            Assert.Equal("ROOT-FILE", text);
            Assert.Equal("ROOT-FILE"u8.ToArray(), bytes);
            Assert.Equal("ROOT-FILE", streamed);
            Assert.Equal(tree.R("README.md"), file.FinalPath);
            Assert.Equal(9, file.Length);
            Assert.True(opened && decision.IsAllowed);
            Assert.Equal([tree.R("README.md")], scope.Roots);
            Assert.Equal(tree.R("README.md"), scope.Resolve("README.md"));
            Assert.False(scope.IsReadOnly);
            Assert.True(scope.IsContained);
        }
    }

    /// <summary>
    ///     Validates that a file root refuses, as outside the roots, every read, existence query, metadata query, real-path
    ///     query, and same-file query on a sibling, a name that starts with the file's name, and the folder that holds the
    ///     file.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRoot_SiblingsParentAndPrefixRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Write("README.md.bak", "CANARY");
        tree.Write("README.mdx", "CANARY");
        tree.Write("other.txt", "CANARY");
        using var scope = tree.OpenScopeRoots(LinkMode.Block, ["README.md"]);

        foreach (var path in new[] { "other.txt", "README.md.bak", "README.mdx", ".", "..", "README.md/child" })
        {
            // Act
            var attempts = new (string Name, Action Call)[]
            {
                ("ReadAllText", () => scope.ReadAllText(path)),
                ("ReadAllBytes", () => scope.ReadAllBytes(path)),
                ("OpenRead", () => scope.OpenRead(path).Dispose()),
                ("Exists", () => scope.Exists(path)),
                ("FileExists", () => scope.FileExists(path)),
                ("FolderExists", () => scope.FolderExists(path)),
                ("GetInfo", () => scope.GetInfo(path)),
                ("GetRealPath", () => scope.GetRealPath(path)),
                ("IsSameFile", () => scope.IsSameFile("README.md", path)),
            };

            // Assert
            foreach (var (name, call) in attempts)
            {
                var refused = Assert.Throws<PathAccessException>(call);
                Assert.True(refused.Fault == PathFault.OutsideRoots, $"{name} '{path}': {refused.Fault}");
            }

            scope.TryReadAllText(path, out var text, out var decision);
            Assert.Null(text);
            Assert.Equal(PathFault.OutsideRoots, decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that existence and metadata queries work on the file root itself: it exists as a file and not as a
    ///     folder, and its metadata is the file's.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRoot_ExistenceAndMetadata_Allowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        using var scope = tree.OpenScopeRoots(LinkMode.Within, ["README.md"]);

        // Act
        var info = scope.GetInfo("README.md");

        // Assert
        Assert.True(scope.Exists("README.md"));
        Assert.True(scope.FileExists("README.md"));
        Assert.False(scope.FolderExists("README.md"));
        Assert.True(scope.IsSameFile("README.md", "./README.md"));
        Assert.Equal(EntryKind.File, info.Kind);
        Assert.Equal(9, info.Length);
        Assert.Equal(tree.R("README.md"), info.FinalPath);
        Assert.Equal(tree.R("README.md"), scope.GetRealPath("README.md"));
    }

    /// <summary>
    ///     Validates that the folder that holds a file root cannot be listed through it, and that listing the file itself
    ///     finds no folder.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRoot_ListParentAndFileRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("other.txt");
        using var scope = tree.OpenScopeRoots(LinkMode.Block, ["README.md"]);

        // Act
        var parent = scope.TryList(".", out var parentListing, out var parentDecision);
        var file = scope.TryList("README.md", out var fileListing, out var fileDecision);

        // Assert
        Assert.False(parent);
        Assert.Null(parentListing);
        Assert.Equal(PathFault.OutsideRoots, parentDecision.Fault);
        Assert.False(file);
        Assert.Null(fileListing);
        Assert.Equal(PathFault.NotFound, fileDecision.Fault);
    }

    /// <summary>
    ///     Validates that a folder that replaces a file root after the scope was created is never opened through it: a read,
    ///     a listing, and a glob of its name are refused and none of its entries is disclosed, in both contained modes, as
    ///     a file root only ever yields a regular file.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRoot_ReplacedByFolderAfterCreation_ListGlobReadRefused()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: a file root whose name later holds a folder with entries
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            using var scope = tree.OpenScopeRoots(mode, ["README.md"]);
            File.Delete(tree.R("README.md"));
            tree.Write("README.md/secret.txt", "CANARY");

            // Act
            var read = scope.TryReadAllText("README.md", out var text, out var readDecision);
            var listed = scope.TryList("README.md", out var listing, out var listDecision);
            var literal = scope.Glob(PatternList.Of("README.md"));
            var below = scope.Glob(PatternList.Of("README.md/**"));
            var belowRead = scope.TryReadAllText("README.md/secret.txt", out var belowText, out var belowDecision);

            // Assert
            Assert.False(read);
            Assert.Null(text);
            Assert.Equal(PathFault.NotRegularFile, readDecision.Fault);
            Assert.False(listed);
            Assert.Null(listing);
            Assert.Equal(PathFault.NotRegularFile, listDecision.Fault);
            Assert.Empty(literal.Matches);
            Assert.Empty(below.Matches);
            Assert.False(belowRead);
            Assert.Null(belowText);
            Assert.Equal(PathFault.OutsideRoots, belowDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that every change operation, in every form, is refused with Denied on a file root (whether the scope is
    ///     writable or read-only), that the no-I/O check agrees, and that the file and its folder are left unchanged; a
    ///     sibling or the folder is refused as outside the roots.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRoot_AllChangeOperations_DeniedNothingChanged()
    {
        foreach (var readOnly in new[] { false, true })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.Write("other.txt", "CANARY");
            using var scope = tree.OpenScopeRoots(LinkMode.Within, ["README.md"], readOnly: readOnly);
            var before = Directory.GetFileSystemEntries(tree.Root).Order().ToList();

            // Act
            var decisions = new List<(string Name, PathDecision Decision)>();
            foreach (var path in new[] { "README.md", "other.txt", "new.txt", "." })
            {
                scope.TryWriteFile(path, "X"u8, out var d1);
                scope.TryWriteAllText(path, "X", out var d2);
                scope.TryOpenWriteAtomic(path, out var atomic, out var d3);
                atomic?.Dispose();
                scope.TryWrite(path, stream => stream.WriteByte(1), out var d4);
                scope.TryCreateNew(path, out var created, out var d5);
                created?.Dispose();
                scope.TryCreateOrReplace(path, out var replaced, out var d6);
                replaced?.Dispose();
                scope.TryDelete(path, out var d7);
                scope.TryDeleteEmptyFolder(path, out var d8);
                scope.TryDeleteIf(path, _ => true, out _, out var d9);
                scope.TryDeleteTree(path, out var d10);
                scope.TryDeleteStaleTemporaries(path, TimeSpan.Zero, out _, out var d11);
                decisions.AddRange(new[] { d1, d2, d3, d4, d5, d6, d7, d8, d9, d10, d11 }.Select((d, i) => ($"{path}#{i + 1}", d)));
                var check = scope.Check(path, ScopeAccess.Write);
                decisions.Add(($"{path}#check", check));
            }

            // Assert: the file root is Denied everywhere; every other path is outside the roots
            var denied = decisions.Where(d => d.Name.StartsWith("README.md#", StringComparison.Ordinal)).ToList();
            Assert.All(denied, d => Assert.True(d.Decision.Fault == PathFault.Denied, $"{d.Name}: {d.Decision.Fault}"));
            var others = decisions.Where(d => !d.Name.StartsWith("README.md#", StringComparison.Ordinal)).ToList();
            Assert.All(others, d => Assert.True(d.Decision.Fault == PathFault.OutsideRoots, $"{d.Name}: {d.Decision.Fault}"));
            Assert.Equal("ROOT-FILE", File.ReadAllText(tree.R("README.md")));
            Assert.Equal("CANARY", File.ReadAllText(tree.R("other.txt")));
            Assert.Equal(before, Directory.GetFileSystemEntries(tree.Root).Order().ToList());
            Assert.Equal(PathFault.None, scope.Check("README.md", ScopeAccess.Read).Fault);

            // The throwing forms agree
            var thrown = Assert.Throws<PathAccessException>(() => scope.WriteAllText("README.md", "X"));
            Assert.Equal(PathFault.Denied, thrown.Fault);
            Assert.Throws<PathAccessException>(() => scope.Delete("README.md"));
            Assert.Throws<PathAccessException>(() => scope.DeleteTree("README.md"));
            Assert.Equal("ROOT-FILE", File.ReadAllText(tree.R("README.md")));
        }
    }

    /// <summary>
    ///     Validates that, with a file root next to a folder root, writes and deletions under the folder root still work
    ///     while the file root stays read-only.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRootAndFolderRoot_WritesUnderFolderRootStillWork()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Folder("out");
        using var scope = tree.OpenScopeRoots(LinkMode.Block, ["README.md", "out"]);

        // Act
        scope.WriteAllText("out/a/new.txt", "NEW");
        var created = File.ReadAllText(tree.R("out/a/new.txt"));
        scope.Delete("out/a/new.txt");
        scope.DeleteTree("out/a");
        var denied = scope.TryWriteAllText("README.md", "X", out var decision);

        // Assert
        Assert.Equal("NEW", created);
        Assert.False(Directory.Exists(tree.R("out/a")));
        Assert.False(denied);
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Equal("ROOT-FILE", scope.ReadAllText("README.md"));
        Assert.Equal(PathFault.None, scope.Check("out/x.txt", ScopeAccess.Write).Fault);
        Assert.Equal(PathFault.Denied, scope.Check("README.md", ScopeAccess.Write).Fault);
    }

    /// <summary>
    ///     Validates that a literal glob selects the file root, while a wildcard that needs its folder, a pattern below the
    ///     file, and a literal sibling select nothing and report the refusal.
    /// </summary>
    [Fact]
    public void Scope_Contained_FileRoot_GlobLiteralSelectsWildcardInParentRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("other.md");
        using var scope = tree.OpenScopeRoots(LinkMode.Block, ["README.md"]);

        // Act
        var literal = scope.Glob(PatternList.Of("README.md"));
        var wildcard = scope.Glob(PatternList.Of("*.md"));
        var below = scope.Glob(PatternList.Of("README.md/**"));
        var sibling = scope.Glob(PatternList.Of("other.md"));

        // Assert
        Assert.Equal(tree.R("README.md"), Assert.Single(literal.Matches).FullPath);
        Assert.Empty(wildcard.Matches);
        Assert.Contains(wildcard.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.OutsideRoots);
        Assert.Empty(below.Matches);
        Assert.Empty(sibling.Matches);
        Assert.Contains(sibling.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.OutsideRoots);
    }

    /// <summary>
    ///     Validates that a root that does not exist or is neither a regular file nor a folder is refused with NotFound
    ///     when the scope is created.
    /// </summary>
    [Fact]
    public void Scope_Create_NeitherFileNorFolderRoot_ThrowsNotFound()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");

        // Act
        var missing = Assert.Throws<PathException>(() => Scope.Contained(tree.Root, ["README.md.missing"]));
        var mixed = Assert.Throws<PathException>(() => Scope.Contained(tree.Root, ["README.md", "missing/README.md"]));
        Assert.SkipWhen(OperatingSystem.IsWindows(), "no device file that a root can name without a drive");
        var device = Assert.Throws<PathException>(() => Scope.Contained(tree.Root, ["/dev/null"]));

        // Assert
        Assert.Equal(PathFault.NotFound, missing.Fault);
        Assert.Equal(PathFault.NotFound, mixed.Fault);
        Assert.Equal(PathFault.NotFound, device.Fault);
        Assert.Equal("pass an existing regular file or folder as a root", device.Hint);
    }

    /// <summary>
    ///     Validates that disposing a scope with a file root releases the handle of the folder that holds the file, so the
    ///     folder can be deleted afterwards (a held folder pins it on Windows).
    /// </summary>
    [Fact]
    public void Scope_Create_FileRoot_DisposeReleasesHandles()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/README.md");
        var scope = tree.OpenScopeRoots(LinkMode.Block, ["sub/README.md"]);
        var root = scope.RootSet.Roots[0];

        // Act
        scope.Dispose();
        Directory.Delete(tree.R("sub"), recursive: true);

        // Assert
        Assert.True(root.Handle.IsDisposed);
        Assert.False(Directory.Exists(tree.R("sub")));
        Assert.Throws<ObjectDisposedException>(() => scope.ReadAllText("sub/README.md"));
    }

    /// <summary>
    ///     Validates, as a regression guard, that scopes of folder roots behave as before the file roots were added: reads,
    ///     listings, writes, refusals of outside paths, and the real paths listed.
    /// </summary>
    [Fact]
    public void Scope_Contained_FolderRoots_BehaveAsBefore()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/f.txt", "CONTENT");
            using var scope = tree.OpenScopeRoots(mode, ["."]);

            // Act
            var text = scope.ReadAllText("a/f.txt");
            var listing = scope.List("a");
            scope.WriteAllText("a/g.txt", "G");
            var outside = Assert.Throws<PathAccessException>(() => scope.ReadAllText("../outside/f.txt"));

            // Assert
            Assert.Equal("CONTENT", text);
            Assert.Equal(["f.txt"], listing.Select(entry => entry.Name));
            Assert.Equal("G", File.ReadAllText(tree.R("a/g.txt")));
            Assert.Equal(PathFault.OutsideRoots, outside.Fault);
            Assert.Equal([tree.Root], scope.Roots);
            Assert.Equal(PathFault.None, scope.Check("a/x.txt", ScopeAccess.Write).Fault);
            Assert.True(scope.FolderExists("a"));
        }
    }

    /// <summary>
    ///     Runs every operation of a scope on entries in a folder and reports each decision with the reduced flag of its
    ///     result object, where it has one.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="folder">The folder, or empty for the root.</param>
    /// <returns>The operation names, decisions, and result flags.</returns>
    private static List<(string Name, PathDecision Decision, bool? ResultFlag)> Operations(Scope scope, string folder)
    {
        string P(string name) => folder.Length == 0 ? name : folder + "/" + name;
        var results = new List<(string, PathDecision, bool?)>();
        scope.TryOpenRead(P("f.txt"), out var file, out var open);
        results.Add(("open", open, file?.ReducedGuarantees));
        file?.Dispose();
        scope.TryReadAllText(P("f.txt"), out _, out var read);
        results.Add(("read", read, null));
        scope.TryList(folder.Length == 0 ? "." : folder, out var listing, out var list);
        results.Add(("list", list, listing?.ReducedGuarantees));
        scope.TryGetInfo(P("f.txt"), out var info, out var meta);
        results.Add(("info", meta, info?.ReducedGuarantees));
        scope.TryWriteAllText(P("w.txt"), "W", out var write);
        results.Add(("write", write, null));
        scope.TryCreateNew(P("n.txt"), out var stream, out var create);
        stream?.Dispose();
        results.Add(("create", create, null));
        scope.TryDelete(P("del.txt"), out var delete);
        results.Add(("delete", delete, null));
        return results;
    }

    /// <summary>
    ///     Validates that deny patterns are refused at the follow level with InvalidOption (naming the first pattern and
    ///     the reason) before any root is opened, while a contained scope with the same patterns is created.
    /// </summary>
    [Fact]
    public void Scope_Create_DenyPatternsAtFollow_InvalidOptionBeforeRootsOpened()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var options = new ScopeOptions { BaseDirectory = tree.Root, DenyPatterns = ["**/.git", "docs/**"] };

        // Act
        var error = Assert.Throws<PathException>(() => Scope.Create(options, primitives));
        var withRoots = Assert.Throws<PathException>(() => Scope.Create(options with { Roots = [tree.Root] }, primitives));
        using var contained = Scope.Create(options with { LinkMode = LinkMode.Within, Roots = [tree.Root] });

        // Assert
        Assert.Equal(PathFault.InvalidOption, error.Fault);
        Assert.Equal("**/.git", error.Input);
        Assert.Contains("only to the within and block modes", error.Hint, StringComparison.Ordinal);
        Assert.Equal(PathFault.InvalidOption, withRoots.Fault);
        Assert.Empty(primitives.OpenedRealPaths);
        Assert.True(contained.IsContained);
    }

    /// <summary>
    ///     Validates that an invalid deny pattern (empty, malformed, rooted, or leading with '..') is refused when a
    ///     contained scope is created, with InvalidPattern and a hint that names the fix, before any root is opened (a
    ///     missing root would otherwise be NotFound), so no handle is left open; a null pattern is an
    ///     ArgumentNullException.
    /// </summary>
    [Fact]
    public void Scope_Create_InvalidDenyPattern_Refused_NoHandleLeaked()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        foreach (var pattern in new[] { "", "a[b", "/etc/**", "../x", "." })
        {
            // Act
            var error = Assert.Throws<PathException>(() => Scope.Create(
                new ScopeOptions { BaseDirectory = tree.Root, LinkMode = LinkMode.Block, Roots = ["missing"], DenyPatterns = [pattern] },
                primitives));

            // Assert
            Assert.True(error.Fault is PathFault.InvalidPattern or PathFault.RootRelative, pattern + " " + error.Fault);
        }

        Assert.Throws<ArgumentNullException>(() => Scope.Create(
            new ScopeOptions { BaseDirectory = tree.Root, LinkMode = LinkMode.Block, Roots = ["missing"], DenyPatterns = [null!] },
            primitives));
        Assert.Empty(primitives.OpenedRealPaths);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a listing leaves denied entries out of its entries and reports each one in its diagnostics, in
    ///     ordinal order, with a path relative to the base folder, and that a listing without any denied entry reports
    ///     none.
    /// </summary>
    [Fact]
    public void Scope_List_DeniedEntries_OmittedAndReported()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/b.txt");
        tree.Write("docs/a.pem");
        tree.Write("docs/Z.PEM");
        tree.Write("docs/keep.txt");
        tree.Folder("docs/.git");
        tree.Folder("clean");
        using var scope = tree.OpenScope(LinkMode.Block, denyPatterns: ["**/*.pem", "**/.git"]);

        // Act
        var listing = scope.List("docs");
        var clean = scope.List("clean");
        var tried = scope.TryList("docs", out var again, out var decision);

        // Assert
        Assert.Equal(["b.txt", "keep.txt"], listing.Select(entry => entry.Name));
        Assert.Equal(["docs/.git", "docs/Z.PEM", "docs/a.pem"], listing.Diagnostics.Select(d => d.Path));
        Assert.All(listing.Diagnostics, d => Assert.Equal((PathDiagnosticKind.Refused, PathFault.Denied), (d.Kind, d.Fault)));
        Assert.All(listing.Diagnostics, d => Assert.Contains(d.Path, d.Message, StringComparison.Ordinal));
        Assert.Empty(clean.Diagnostics);
        Assert.True(tried);
        Assert.True(decision.IsAllowed);
        Assert.Equal(listing.Diagnostics, again!.Diagnostics);
    }

    /// <summary>
    ///     Validates that listing a folder a pattern denies is refused as a whole with Denied through both forms, and that
    ///     listing below it is too, while the folder's sibling lists.
    /// </summary>
    [Fact]
    public void Scope_List_DeniedFolder_Denied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("secrets/a.txt");
        tree.Write("secrets/sub/b.txt");
        tree.Write("pub/c.txt");
        using var scope = tree.OpenScope(LinkMode.Within, denyPatterns: ["SECRETS"]);

        // Act
        var top = scope.TryList("secrets", out var topListing, out var topDecision);
        var below = scope.TryList("secrets/sub", out _, out var belowDecision);
        var thrown = Assert.Throws<PathAccessException>(() => scope.List("secrets"));

        // Assert
        Assert.False(top || below);
        Assert.Null(topListing);
        Assert.Equal(PathFault.Denied, topDecision.Fault);
        Assert.Equal(PathFault.Denied, belowDecision.Fault);
        Assert.Equal(PathFault.Denied, thrown.Fault);
        var root = scope.List(".");
        Assert.Equal(["c.txt"], scope.List("pub").Select(entry => entry.Name));
        Assert.Equal(["pub"], root.Select(entry => entry.Name));
        Assert.Equal(["secrets"], root.Diagnostics.Select(d => d.Path));
    }

    /// <summary>
    ///     Validates that Check stays lexical and does not decide the deny patterns: a path that a pattern denies is
    ///     allowed by Check (for a read and a write, the decision cannot see the real path) and is refused when it is used,
    ///     so an allowed Check is not a promise.
    /// </summary>
    [Fact]
    public void Scope_Check_DoesNotDecideDeny_Lexical()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("secrets/a.txt");
        using var scope = tree.OpenScope(LinkMode.Within, denyPatterns: ["secrets/**"]);

        // Act
        var read = scope.Check("secrets/a.txt", ScopeAccess.Read);
        var write = scope.Check("secrets/new.txt", ScopeAccess.Write);
        var used = scope.TryReadAllText("secrets/a.txt", out _, out var usedDecision);

        // Assert
        Assert.True(read.IsAllowed);
        Assert.True(write.IsAllowed);
        Assert.False(used);
        Assert.Equal(PathFault.Denied, usedDecision.Fault);
    }
}
