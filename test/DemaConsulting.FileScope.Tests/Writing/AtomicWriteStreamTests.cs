using System.Runtime.Versioning;

namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Unit tests of the AtomicWriteStream unit: streaming atomic writes through a temporary file that is published by a
///     commit and discarded by disposal.
/// </summary>
public class AtomicWriteStreamTests
{
    /// <summary>
    ///     Validates that a commit in a durable scope (the default) flushes the temporary file before the replacement and
    ///     the destination folder after it, and that nothing is flushed while the content is written.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_Durable_FlushesFileThenFolder()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("out");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var steps = RecordFlushes(primitives);
        using var scope = tree.OpenScope(LinkMode.Block, primitives);

        // Act
        using var stream = scope.OpenWriteAtomic("out/report.txt");
        stream.Write("NEW"u8);
        stream.Flush();
        var beforeCommit = steps.ToList();
        stream.Commit();

        // Assert
        Assert.Equal(Durability.Durable, scope.Durability);
        Assert.Empty(beforeCommit);
        Assert.Equal(["FlushFile", "ReplaceName", "FlushFolder:" + tree.R("out")], steps);
        Assert.Equal("NEW", File.ReadAllText(tree.R("out/report.txt")));
    }

    /// <summary>
    ///     Validates that a commit in a relaxed scope flushes neither the file nor the folder and still replaces the
    ///     destination whole.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_Relaxed_ReplacedWithoutFlushes()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("out/report.txt", "OLD-AND-MUCH-LONGER-CONTENT");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var steps = RecordFlushes(primitives);
        using var scope = tree.OpenScope(LinkMode.Block, primitives, durability: Durability.Relaxed);

        // Act
        using (var stream = scope.OpenWriteAtomic("out/report.txt"))
        {
            stream.Write("NEW"u8);
            stream.Commit();
        }

        // Assert
        Assert.Equal(["ReplaceName"], steps);
        Assert.Equal("NEW", File.ReadAllText(tree.R("out/report.txt")));
        Assert.Equal(["report.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that committing replaces the destination whole with the streamed content, in every link mode, and
    ///     leaves no temporary file.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_ExistingDestination_ReplacedWholeNoTemporaries()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("out/report.txt", "OLD-AND-MUCH-LONGER-CONTENT");
            using var scope = tree.OpenScope(mode);

            // Act
            using (var stream = scope.OpenWriteAtomic("out/report.txt"))
            {
                stream.Write("NEW"u8);
                stream.Commit();
                Assert.True(stream.IsCommitted);
            }

            // Assert
            Assert.Equal("NEW", File.ReadAllText(tree.R("out/report.txt")));
            Assert.Equal(["report.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
        }
    }

    /// <summary>
    ///     Validates that disposing without a commit leaves the old content intact and removes the temporary file, and
    ///     that nothing is created for a new destination.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Dispose_WithoutCommit_DestinationIntactNoTemporaries()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("out/report.txt", "OLD");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        using (var stream = scope.OpenWriteAtomic("out/report.txt"))
        {
            stream.Write("HALF-WRITTEN"u8);
        }

        using (var created = scope.OpenWriteAtomic("out/new.txt"))
        {
            created.Write("NEVER"u8);
        }

        // Assert
        Assert.Equal("OLD", File.ReadAllText(tree.R("out/report.txt")));
        Assert.Equal(["report.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that a stream larger than its buffer, written in odd-sized pieces and one large piece, arrives
    ///     whole, and that the length reports the bytes written.
    /// </summary>
    [Fact]
    public async Task AtomicWriteStream_Write_LargeAndOddSizedPieces_ContentWhole()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Follow);
        var content = new byte[(256 * 1024) + 123];
        new Random(42).NextBytes(content);

        // Act
        await using (var stream = scope.OpenWriteAtomic("big.bin"))
        {
            await stream.WriteAsync(content.AsMemory(0, 1000), TestContext.Current.CancellationToken);
            await stream.WriteAsync(content, 1000, 100_000, TestContext.Current.CancellationToken);
            await stream.WriteAsync(content.AsMemory(101_000, 1), TestContext.Current.CancellationToken);
            await stream.WriteAsync(content.AsMemory(101_001), TestContext.Current.CancellationToken);
            Assert.Equal(content.Length, stream.Length);
            Assert.Equal(content.Length, stream.Position);
            stream.Commit();
        }

        // Assert
        Assert.Equal(content, await File.ReadAllBytesAsync(tree.R("big.bin"), TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Validates that a hard-linked destination of a streaming write is decided per level, as for a whole-file write
    ///     (refused with HardLinkRefused in the contained modes unless allowed, nothing opened; otherwise the name is
    ///     replaced at commit) and the outside file they name is never written.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_HardLinkAtDestination_PerModeAndAllowHardLinks()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: root/hl.txt is a second name of outside/secret.txt
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode, allowHardLinks: allow);

                // Act
                var opened = scope.TryWrite("hl.txt", stream => stream.Write("NEW"u8), out var decision);

                // Assert
                Assert.Equal(before, tree.OutsideSnapshot());
                if (mode == LinkMode.Follow || allow)
                {
                    Assert.True(opened, $"{mode}/allow={allow}");
                    Assert.Equal("NEW", File.ReadAllText(tree.R("hl.txt")));
                }
                else
                {
                    Assert.False(opened);
                    Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
                    Assert.Equal(TestTree.Secret, File.ReadAllText(tree.R("hl.txt")));
                }

                Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
            }
        }
    }

    /// <summary>
    ///     Validates that a streaming write through a link at Within pins the target when the stream is opened: the link
    ///     retargeted during the write changes nothing about where the commit goes, the new link target is untouched, and
    ///     the link stays; at Block the open is refused with LinkRefused and nothing is created.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_LinkRetargetedAfterOpen_CommitsToPinnedTarget()
    {
        // Arrange: root/latest -> root/real/v1.txt; root/real/v2.txt exists
        using var tree = new TestTree();
        tree.Write("real/v1.txt", "V1");
        tree.Write("real/v2.txt", "V2");
        tree.SymbolicLink("latest", tree.R("real/v1.txt"));
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var refused = block.TryOpenWriteAtomic("latest", out var refusedStream, out var refusedDecision);
        using (var stream = within.OpenWriteAtomic("latest"))
        {
            stream.Write("NEW"u8);
            File.Delete(tree.R("latest"));
            tree.SymbolicLink("latest", tree.R("real/v2.txt"));
            stream.Commit();
        }

        // Assert
        Assert.False(refused);
        Assert.Null(refusedStream);
        Assert.Equal(PathFault.LinkRefused, refusedDecision.Fault);
        Assert.Equal("NEW", File.ReadAllText(tree.R("real/v1.txt")));
        Assert.Equal("V2", File.ReadAllText(tree.R("real/v2.txt")));
        Assert.NotNull(new FileInfo(tree.R("latest")).LinkTarget);
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    ///     Validates that the stream is write-only and not seekable, that writing after the commit is refused, that a
    ///     second commit does nothing, and that committing a disposed stream is refused.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Contract_WriteOnlyNotSeekableCommitIdempotent()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Follow);
        var stream = scope.OpenWriteAtomic("a.txt");

        // Act and assert
        Assert.True(stream.CanWrite);
        Assert.False(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.Throws<NotSupportedException>(() => stream.Read(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<ArgumentNullException>(() => stream.Write(null!, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Write(new byte[2], 1, 2));
        stream.Write("X"u8);
        stream.Flush();
        stream.Commit();
        stream.Commit();
        Assert.False(stream.CanWrite);
        Assert.Throws<InvalidOperationException>(() => stream.Write("Y"u8));
        stream.Dispose();
        Assert.Equal("X", File.ReadAllText(tree.R("a.txt")));

        var discarded = scope.OpenWriteAtomic("b.txt");
        discarded.Dispose();
        Assert.Throws<ObjectDisposedException>(() => discarded.Write("Z"u8));
        Assert.Throws<ObjectDisposedException>(discarded.Commit);
        Assert.False(File.Exists(tree.R("b.txt")));
    }

    /// <summary>
    ///     Validates that a folder at the destination is refused with NotRegularFile and nothing is left behind, and that
    ///     missing folders on the way are created.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Open_FolderAtDestinationAndMissingFolders_RefusedAndCreated()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("dir");
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var refused = scope.TryOpenWriteAtomic("dir", out var none, out var decision);
        using (var created = scope.OpenWriteAtomic("new/deeper/file.txt"))
        {
            created.Write("C"u8);
            created.Commit();
        }

        // Assert
        Assert.False(refused);
        Assert.Null(none);
        Assert.Equal(PathFault.NotRegularFile, decision.Fault);
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        Assert.Equal("C", File.ReadAllText(tree.R("new/deeper/file.txt")));
    }

    /// <summary>
    ///     Validates that a callback that throws leaves the old content intact and propagates, and that a callback that
    ///     returns commits.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Write_CallbackThrows_OldContentIntact()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var failure = Assert.Throws<InvalidOperationException>(() => scope.Write("f.txt", stream =>
        {
            stream.Write("PARTIAL"u8);
            throw new InvalidOperationException("callback failed");
        }));

        // Assert
        Assert.Equal("callback failed", failure.Message);
        Assert.Equal("OLD", File.ReadAllText(tree.R("f.txt")));
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates that a failure while publishing (the replacement denied) removes the temporary file, keeps the
    ///     destination, and propagates.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_ReplaceFails_TemporaryRemovedDestinationKept()
    {
        // Arrange: the replacement step throws
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        primitives.Before = (operation, _) =>
        {
            if (operation == PrimitiveOperation.ReplaceName)
            {
                throw new IOException("injected failure");
            }
        };
        using var scope = tree.OpenScope(LinkMode.Follow, primitives);
        var stream = scope.OpenWriteAtomic("f.txt");
        stream.Write("NEW"u8);

        // Act
        var failure = Assert.Throws<IOException>(stream.Commit);
        stream.Dispose();

        // Assert
        Assert.Equal("injected failure", failure.Message);
        Assert.Equal("OLD", File.ReadAllText(tree.R("f.txt")));
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates that a durable commit whose folder flush fails after the replacement propagates the failure, with the
    ///     destination already holding the new content and no temporary file or handle left, and that the stream is then
    ///     discarded: it is not committed, a later commit and a write are refused, and disposing it does not throw.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_DurableFolderFlushFails_ThrowsDestinationReplacedDisposeQuiet()
    {
        // Arrange: an existing destination; every folder flush fails
        using var tree = new TestTree();
        tree.Write("out/report.txt", "OLD");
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
        using var scope = tree.OpenScope(LinkMode.Block, primitives);
        var stream = scope.OpenWriteAtomic("out/report.txt");
        stream.Write("NEW"u8);

        // Act
        var failure = Assert.Throws<IOException>(stream.Commit);
        var again = Record.Exception(stream.Commit);
        var write = Record.Exception(() => stream.Write("MORE"u8));
        var disposal = Record.Exception(stream.Dispose);

        // Assert: the replacement ran before the flush; the stream is discarded and nothing is left behind
        Assert.Equal("flush failed", failure.Message);
        Assert.False(stream.IsCommitted);
        Assert.IsType<ObjectDisposedException>(again);
        Assert.IsType<ObjectDisposedException>(write);
        Assert.Null(disposal);
        Assert.Equal("NEW", File.ReadAllText(tree.R("out/report.txt")));
        Assert.Equal(["report.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName));
        Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a commit refused after the replacement ran (the destination does not hold the written file) is a
    ///     terminal failure: it is not committed, every later commit reports the same refusal, writes are refused, and
    ///     disposal does not throw.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Commit_DestinationChangedAfterReplace_TerminalFailure()
    {
        // Arrange: opened names are not pinned, so the replacement is confirmed; the destination reports another identity
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipUnless((platform.Capabilities & PrimitiveCapabilities.HandleIdentity) != 0, "needs identities from handles");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            OverrideOpenedNamesPinned = false,
            MapStatChild = (_, metadata) => metadata is null ? null : metadata with { Identity = new FileIdentity(1, 1) },
        };
        using var scope = tree.OpenScope(LinkMode.Follow, primitives);
        var stream = scope.OpenWriteAtomic("f.txt");
        stream.Write("NEW"u8);

        // Act
        var first = Assert.ThrowsAny<Exception>(stream.Commit);
        var second = Assert.ThrowsAny<Exception>(stream.Commit);
        var write = Assert.Throws<InvalidOperationException>(() => stream.Write("X"u8));
        var disposal = Record.Exception(stream.Dispose);

        // Assert
        Assert.False(stream.IsCommitted);
        Assert.False(stream.CanWrite);
        Assert.Equal(first.GetType(), second.GetType());
        Assert.Equal(first.Message, second.Message);
        Assert.Contains("commit failed", write.Message, StringComparison.Ordinal);
        Assert.Null(disposal);
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates that a read-only scope refuses to open a streaming write and that no folder is created.
    /// </summary>
    [Fact]
    public void AtomicWriteStream_Open_ReadOnlyScope_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Follow, readOnly: true);

        // Act
        var opened = scope.TryOpenWriteAtomic("new/f.txt", out _, out var decision);

        // Assert
        Assert.False(opened);
        Assert.False(decision.IsAllowed);
        Assert.False(Directory.Exists(tree.R("new")));
    }

    /// <summary>
    ///     Validates that the permission bits of a replaced file are kept by a streaming commit (Linux and macOS).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AtomicWriteStream_Commit_ExistingFileModeKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        File.SetUnixFileMode(tree.R("f.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        scope.Write("f.txt", stream => stream.Write("NEW"u8));

        // Assert
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(tree.R("f.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
    }

    /// <summary>
    ///     Records the flushes and replacements of a commit, in order: "FlushFile", "ReplaceName", and "FlushFolder:" with
    ///     the real path of the flushed folder.
    /// </summary>
    /// <param name="primitives">The primitives to observe.</param>
    /// <returns>The list the steps are appended to.</returns>
    private static List<string> RecordFlushes(FaultInjectingPrimitives primitives)
    {
        var steps = new List<string>();
        primitives.Before = (operation, argument) =>
        {
            if (operation is PrimitiveOperation.FlushFile or PrimitiveOperation.ReplaceName)
            {
                steps.Add(operation.ToString());
            }
            else if (operation == PrimitiveOperation.FlushFolder)
            {
                steps.Add("FlushFolder:" + argument);
            }
        };
        return steps;
    }
}
