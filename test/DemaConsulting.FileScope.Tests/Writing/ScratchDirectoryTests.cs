namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Unit tests of the ScratchDirectory unit: unique scratch folders under the system temporary folder that are deleted
///     without following links.
/// </summary>
/// <remarks>
///     The tests share one collection, which never runs in parallel with other collections, because they change the
///     process-wide <c>DEMA_KEEP_TEMP</c> environment variable.
/// </remarks>
[Collection(KeepTempEnvironment.Name)]
public class ScratchDirectoryTests
{
    /// <summary>
    ///     Validates that each scratch folder is new, unique, empty, under the system temporary folder, and named with
    ///     the prefix.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Create_TwoFolders_UniqueEmptyUnderTemporaryFolder()
    {
        // Act
        using var first = ScratchDirectory.Create("fs-test-");
        using var second = ScratchDirectory.Create("fs-test-");

        // Assert
        Assert.NotEqual(first.Path, second.Path);
        Assert.True(Directory.Exists(first.Path));
        Assert.Empty(Directory.GetFileSystemEntries(first.Path));
        Assert.StartsWith("fs-test-", Path.GetFileName(first.Path), StringComparison.Ordinal);
        Assert.True(FsPath.IsUnder(Path.GetTempPath(), first.Path));
    }

    /// <summary>
    ///     Validates that the scratch folder offers a scope and relative paths rooted at it: files written through the
    ///     scope land inside, and a path that escapes is refused.
    /// </summary>
    [Fact]
    public void ScratchDirectory_ScopeAndPathOf_WorkspaceRootedAtFolder()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        scratch.Scope.WriteAllText("docs/a.txt", "A");
        scratch.Scope.Write("docs/b.bin", stream => stream.Write("B"u8));
        var escape = Assert.Throws<PathException>(() => scratch.PathOf("../outside.txt"));

        // Assert
        Assert.Same(scratch.Scope, scratch.Scope);
        Assert.Equal(FsPath.Normalize(scratch.Path), scratch.Scope.BaseDirectory);
        Assert.Equal("A", File.ReadAllText(scratch.PathOf("docs/a.txt")));
        Assert.Equal("B", File.ReadAllText(scratch.PathOf("docs/b.bin")));
        Assert.Equal(PathFault.Escapes, escape.Fault);
    }

    /// <summary>
    ///     Validates that Write creates a file with its missing folders from bytes, replaces an existing file, and returns
    ///     the full path.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Write_BytesAndNestedPath_FileCreatedFullPathReturned()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        var path = scratch.Write("a/b/data.bin", [1, 2, 3]);
        var again = scratch.Write("a/b/data.bin", [9]);

        // Assert
        Assert.Equal(scratch.PathOf("a/b/data.bin"), path);
        Assert.Equal(path, again);
        Assert.Equal([9], File.ReadAllBytes(path));
        Assert.Equal(["data.bin"], Directory.GetFileSystemEntries(scratch.PathOf("a/b")).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that WriteText writes UTF-8 without a byte-order mark, exactly the text given, and returns the full
    ///     path.
    /// </summary>
    [Fact]
    public void ScratchDirectory_WriteText_Utf8NoBom_ContentExactAndFullPathReturned()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        var path = scratch.WriteText("docs/t.txt", "h\u00e9llo");
        var bytes = File.ReadAllBytes(path);

        // Assert
        Assert.Equal(scratch.PathOf("docs/t.txt"), path);
        Assert.Equal("h\u00e9llo"u8.ToArray(), bytes);
    }

    /// <summary>
    ///     Validates that CreateFolder creates a nested folder, succeeds when it exists, and returns the full path, and
    ///     that a file in the way is an IOException.
    /// </summary>
    [Fact]
    public void ScratchDirectory_CreateFolder_NestedAndRepeated_CreatedIdempotentFullPathReturned()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        var first = scratch.CreateFolder("x/y/z");
        var second = scratch.CreateFolder("x/y/z");

        // Assert
        Assert.Equal(scratch.PathOf("x/y/z"), first);
        Assert.Equal(first, second);
        Assert.True(Directory.Exists(first));
    }

    /// <summary>
    ///     Validates that creating a folder where a file is throws an IOException.
    /// </summary>
    [Fact]
    public void ScratchDirectory_CreateFolder_FileInTheWay_ThrowsIOException()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        scratch.WriteText("x", "FILE");

        // Act / Assert
        Assert.Throws<IOException>(() => scratch.CreateFolder("x"));
    }

    /// <summary>
    ///     Validates that a rooted or escaping path throws PathException from every helper before anything is written,
    ///     leaving the folder outside the workspace unchanged.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Helpers_EscapingOrRootedPath_ThrowsPathExceptionNothingWritten()
    {
        // Arrange: a sibling folder that an escaping path would reach
        using var scratch = ScratchDirectory.Create("fs-test-");
        var sibling = Path.GetDirectoryName(scratch.Path)!;
        var outside = FsPath.Join(sibling, "fs-escape-" + Guid.NewGuid().ToString("N"));
        var outsideText = FsPath.Join(sibling, "fs-escape-" + Guid.NewGuid().ToString("N") + ".txt");
        var rooted = FsPath.Join(outside, "r.txt");

        // Act
        var escapedBytes = Assert.Throws<PathException>(() => scratch.Write("../" + Path.GetFileName(outside), [1]));
        var escapedText = Assert.Throws<PathException>(() => scratch.WriteText("../" + Path.GetFileName(outsideText), "X"));
        var escapedFolder = Assert.Throws<PathException>(() => scratch.CreateFolder("../" + Path.GetFileName(outside)));
        var rootedText = Assert.Throws<PathException>(() => scratch.WriteText(rooted, "X"));

        // Assert
        Assert.All([escapedBytes, escapedText, escapedFolder], error => Assert.Equal(PathFault.Escapes, error.Fault));
        Assert.Equal(PathFault.Rooted, rootedText.Fault);
        Assert.False(Directory.Exists(outside));
        Assert.False(File.Exists(outside));
        Assert.False(File.Exists(outsideText));
        Assert.Throws<ArgumentNullException>(() => scratch.WriteText("a.txt", null!));
    }

    /// <summary>
    ///     Validates that a name with a colon resolves and is written on Linux and macOS and is refused as an alternate
    ///     stream on Windows (every operating system, each with its own expectation).
    /// </summary>
    [Fact]
    public void ScratchDirectory_NativePathOf_ColonName_ResolvedOnUnixRefusedOnWindows()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        if (OperatingSystem.IsWindows())
        {
            // Act / Assert
            var native = Assert.Throws<PathException>(() => scratch.NativePathOf("a.pdf:2"));
            var write = Assert.Throws<PathException>(() => scratch.WriteText("a.pdf:2", "X"));
            Assert.Equal(PathFault.AlternateStream, native.Fault);
            Assert.Equal(PathFault.AlternateStream, write.Fault);
            return;
        }

        // Act
        var resolved = scratch.NativePathOf("a.pdf:2");
        var written = scratch.WriteText("a.pdf:2", "X");

        // Assert
        Assert.Equal(FsPath.Join(scratch.Path, "a.pdf:2"), resolved);
        Assert.Equal(resolved, written);
        Assert.True(File.Exists(written));
    }

    /// <summary>
    ///     Validates that PathOf keeps the portable rules on every operating system: a colon name is refused even where
    ///     the platform would accept it.
    /// </summary>
    [Fact]
    public void ScratchDirectory_PathOf_ColonName_StillPortableRefused()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        var error = Assert.Throws<PathException>(() => scratch.PathOf("a.pdf:2"));

        // Assert
        Assert.Equal(PathFault.InvalidName, error.Fault);
    }

    /// <summary>
    ///     Validates that a prefix that is a path is refused.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Create_PrefixWithSeparator_ThrowsArgumentException()
    {
        // Act and assert
        Assert.Throws<ArgumentException>(() => ScratchDirectory.Create("a/b"));
    }

    /// <summary>
    ///     Validates that disposal removes the folder with its content, and that a folder link inside it is removed as
    ///     the link while its target keeps its files.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Dispose_TreeWithFolderLink_RemovedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        var scratch = ScratchDirectory.Create("fs-test-");
        var work = FsPath.Join(scratch.Path, "work");
        Directory.CreateDirectory(work);
        File.WriteAllText(FsPath.Join(work, "a.txt"), "A");
        TestTree.CreateFolderLink(FsPath.Join(scratch.Path, "link"), tree.Outside);
        var before = tree.OutsideSnapshot();

        // Act
        scratch.Dispose();

        // Assert
        Assert.False(Directory.Exists(scratch.Path));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that Delete removes the folder, that deleting it again succeeds, and that disposal afterwards does
    ///     nothing.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Delete_CalledTwiceThenDisposed_Succeeds()
    {
        // Arrange
        var scratch = ScratchDirectory.Create("fs-test-");
        File.WriteAllText(FsPath.Join(scratch.Path, "a.txt"), "A");

        // Act
        scratch.Delete();
        scratch.Delete();
        scratch.Dispose();

        // Assert
        Assert.False(Directory.Exists(scratch.Path));
    }

    /// <summary>
    ///     Validates that disposal never throws when the folder cannot be removed, and that Delete reports the failure.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Dispose_FolderHeldOpen_NeverThrows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows refuses to remove a folder that a process holds open");

        // Arrange: a file held open without delete sharing keeps its folder from being removed
        var scratch = ScratchDirectory.Create("fs-test-");
        using var held = new FileStream(FsPath.Join(scratch.Path, "held.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        // Act
        var failure = Record.Exception(scratch.Dispose);
        var reported = Record.Exception(scratch.Delete);

        // Assert
        Assert.Null(failure);
        Assert.NotNull(reported);
        held.Dispose();
        scratch.Delete();
        Assert.False(Directory.Exists(scratch.Path));
    }

    /// <summary>
    ///     Validates that DEMA_KEEP_TEMP=1 keeps the folder on disposal, and that an explicit Delete removes it anyway.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Dispose_KeepVariableSet_FolderKeptUntilDeleted()
    {
        // Arrange
        var previous = Environment.GetEnvironmentVariable("DEMA_KEEP_TEMP");
        var scratch = ScratchDirectory.Create("fs-test-");
        try
        {
            Environment.SetEnvironmentVariable("DEMA_KEEP_TEMP", "1");

            // Act
            scratch.Dispose();
            var keptByDispose = Directory.Exists(scratch.Path);
            scratch.Delete();

            // Assert
            Assert.True(keptByDispose);
            Assert.False(Directory.Exists(scratch.Path));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DEMA_KEEP_TEMP", previous);
            if (Directory.Exists(scratch.Path))
            {
                scratch.Delete();
            }
        }
    }

    /// <summary>
    ///     Validates that a hard link is created below the scratch folder as a second name of the file, with its folders,
    ///     and that the full path of the link is returned.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_HardLink_SameIdentityFullPathReturned()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        scratch.WriteText("a/in.txt", "A");

        // Act
        var created = scratch.TryCreateLink(LinkKind.HardLink, "b/c/hard.txt", "a/in.txt", out var full, out var reason);

        // Assert
        Assert.True(created, reason);
        Assert.Equal(string.Empty, reason);
        Assert.Equal(scratch.PathOf("b/c/hard.txt"), full);
        Assert.True(scratch.Scope.IsSameFile("a/in.txt", "b/c/hard.txt"));
    }

    /// <summary>
    ///     Validates that the folder-link kind of the system (a junction on Windows, a symbolic link elsewhere) resolves
    ///     to the target folder.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_FolderLinkKind_ResolvesToTargetFolder()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        var kind = OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder;
        Capability.RequireLink(scratch, kind);
        scratch.WriteText("real/f.txt", "F");

        // Act
        var created = scratch.TryCreateLink(kind, "via", "real", out var full, out var reason);

        // Assert
        Assert.True(created, reason);
        Assert.Equal(scratch.PathOf("via"), full);
        Assert.Equal("F", File.ReadAllText(FsPath.Join(full, "f.txt")));
        Assert.NotEqual(0, (int)(File.GetAttributes(full) & FileAttributes.ReparsePoint));
    }

    /// <summary>
    ///     Validates that symbolic links store the absolute or the relative target as chosen, and may dangle.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_SymbolicLinks_AbsoluteRelativeAndDanglingTargets()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        Capability.RequireLink(scratch, LinkKind.SymbolicLinkFile);
        Capability.RequireLink(scratch, LinkKind.SymbolicLinkFolder);
        scratch.WriteText("real/f.txt", "F");
        scratch.WriteText("real/d/g.txt", "G");

        // Act
        var absolute = scratch.TryCreateLink(LinkKind.SymbolicLinkFile, "links/af", "real/f.txt", out var af, out var r1);
        var relative = scratch.TryCreateLink(LinkKind.SymbolicLinkFile, "links/rf", "real/f.txt", relativeTarget: true, out var rf, out var r2);
        var folder = scratch.TryCreateLink(LinkKind.SymbolicLinkFolder, "links/rd", "real/d", relativeTarget: true, out var rd, out var r3);
        var dangling = scratch.TryCreateLink(LinkKind.SymbolicLinkFile, "links/gone", "real/missing.txt", out var gone, out var r4);
        var danglingFolder = scratch.TryCreateLink(LinkKind.SymbolicLinkFolder, "links/gone-folder", "real/missing-folder", out var goneDir, out var r5);

        // Assert
        Assert.True(absolute, r1);
        Assert.True(relative, r2);
        Assert.True(folder, r3);
        Assert.True(dangling, r4);
        Assert.True(danglingFolder, r5);
        Assert.Equal(scratch.PathOf("real/f.txt"), new FileInfo(af).LinkTarget);
        Assert.Equal(Path.GetRelativePath(scratch.PathOf("links"), scratch.PathOf("real/f.txt")), new FileInfo(rf).LinkTarget);
        Assert.Equal("G", File.ReadAllText(FsPath.Join(rd, "g.txt")));
        Assert.NotNull(new FileInfo(gone).LinkTarget);
        Assert.NotNull(new DirectoryInfo(goneDir).LinkTarget);
        Assert.True(new FileInfo(gone).Attributes.HasFlag(FileAttributes.ReparsePoint));
        Assert.False(File.Exists(scratch.PathOf("real/missing.txt")));
        Assert.ThrowsAny<IOException>(() => File.ReadAllBytes(gone));   // File.Exists would report the link itself
    }

    /// <summary>
    ///     Validates that an existing name and a missing hard-link target are refused with a reason, with the existing
    ///     entry untouched and no folder created for the refused link.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_ExistingNameOrMissingHardLinkTarget_FalseWithReason()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        scratch.WriteText("a.txt", "A");
        scratch.WriteText("taken.txt", "KEEP");
        var folderKind = OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder;
        scratch.CreateFolder("taken-folder");

        // Act
        var nameTaken = scratch.TryCreateLink(LinkKind.HardLink, "taken.txt", "a.txt", out var f1, out var r1);
        var folderTaken = scratch.TryCreateLink(folderKind, "taken-folder", "a.txt", out var f2, out var r2);
        var missing = scratch.TryCreateLink(LinkKind.HardLink, "new/h.txt", "missing.txt", out var f3, out var r3);
        var ofFolder = scratch.TryCreateLink(LinkKind.HardLink, "new/h.txt", "taken-folder", out var f4, out var r4);

        // Assert
        Assert.False(nameTaken);
        Assert.False(folderTaken);
        Assert.False(missing);
        Assert.False(ofFolder);
        Assert.All(new[] { f1, f2, f3, f4 }, f => Assert.Equal(string.Empty, f));
        Assert.Contains("exists", r1, StringComparison.Ordinal);
        Assert.Contains("exists", r2, StringComparison.Ordinal);
        Assert.NotEmpty(r3);
        Assert.NotEmpty(r4);
        Assert.Equal("KEEP", File.ReadAllText(scratch.PathOf("taken.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(scratch.PathOf("taken-folder")));
        Assert.False(Directory.Exists(scratch.PathOf("new")));
    }

    /// <summary>
    ///     Validates that a link or target that is rooted or leaves the scratch folder throws a PathException before
    ///     anything is created.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_EscapingOrRootedPath_ThrowsPathExceptionNothingCreated()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        scratch.WriteText("a.txt", "A");
        var rooted = FsPath.Join(scratch.Path, "rooted.txt");
        string full;
        string reason;

        // Act
        var escapingLink = Assert.Throws<PathException>(() => scratch.TryCreateLink(LinkKind.HardLink, "../x.txt", "a.txt", out full, out reason));
        var escapingTarget = Assert.Throws<PathException>(() => scratch.TryCreateLink(LinkKind.HardLink, "b.txt", "../a.txt", out full, out reason));
        var rootedLink = Assert.Throws<PathException>(() => scratch.TryCreateLink(LinkKind.HardLink, rooted, "a.txt", out full, out reason));
        var rootedTarget = Assert.Throws<PathException>(() => scratch.TryCreateLink(LinkKind.SymbolicLinkFile, "b.txt", rooted, relativeTarget: true, out full, out reason));

        // Assert
        Assert.Equal(PathFault.Escapes, escapingLink.Fault);
        Assert.Equal(PathFault.Escapes, escapingTarget.Fault);
        Assert.NotNull(rootedLink);
        Assert.NotNull(rootedTarget);
        Assert.Equal(["a.txt"], Directory.GetFileSystemEntries(scratch.Path).Select(Path.GetFileName));
        Assert.False(File.Exists(FsPath.Join(Path.GetDirectoryName(scratch.Path)!, "x.txt")));
    }

    /// <summary>
    ///     Validates that a link whose folder, or whose hard-link target's folder, is itself a link is refused with a
    ///     reason, because the link would leave the scratch folder.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_LinkAncestorIsLink_RefusedWithReason()
    {
        // Arrange: via is a folder link to real
        using var scratch = ScratchDirectory.Create("fs-test-");
        scratch.WriteText("real/f.txt", "F");
        TestTree.CreateFolderLink(scratch.PathOf("via"), scratch.PathOf("real"));

        // Act
        var inLink = scratch.TryCreateLink(LinkKind.HardLink, "via/h.txt", "real/f.txt", out var f1, out var r1);
        var targetInLink = scratch.TryCreateLink(LinkKind.HardLink, "h2.txt", "via/f.txt", out var f2, out var r2);

        // Assert
        Assert.False(inLink);
        Assert.False(targetInLink);
        Assert.Equal(string.Empty, f1);
        Assert.Equal(string.Empty, f2);
        Assert.Contains("is a link", r1, StringComparison.Ordinal);
        Assert.Contains("is a link", r2, StringComparison.Ordinal);
        Assert.False(File.Exists(scratch.PathOf("real/h.txt")));
        Assert.False(File.Exists(scratch.PathOf("h2.txt")));
    }

    /// <summary>
    ///     Validates that a symbolic link is refused, with a reason and nothing created, when its link or its target
    ///     lies below a folder link that leads outside the scratch folder, as for every other kind.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_SymbolicLinkBelowFolderLinkToOutside_RefusedWithReason()
    {
        // Arrange: via is a folder link to a folder outside the scratch folder
        using var scratch = ScratchDirectory.Create("fs-test-");
        using var outside = ScratchDirectory.Create("fs-outside-");
        outside.WriteText("secret.txt", "S");
        TestTree.CreateFolderLink(scratch.PathOf("via"), outside.Path);

        // Act
        var targetOutside = scratch.TryCreateLink(LinkKind.SymbolicLinkFile, "l.txt", "via/secret.txt", out var f1, out var r1);
        var linkOutside = scratch.TryCreateLink(LinkKind.SymbolicLinkFile, "via/l.txt", "a.txt", out var f3, out var r3);

        // Assert
        Assert.False(targetOutside);
        Assert.False(linkOutside);
        Assert.Equal(string.Empty, f1);
        Assert.Equal(string.Empty, f3);
        Assert.Contains("is a link", r1, StringComparison.Ordinal);
        Assert.Contains("is a link", r3, StringComparison.Ordinal);
        Assert.False(LinkCreator.EntryExists(scratch.PathOf("l.txt")));
        Assert.False(LinkCreator.EntryExists(outside.PathOf("l.txt")));
    }

    /// <summary>
    ///     Validates that a null path throws ArgumentNullException and an undefined kind throws
    ///     ArgumentOutOfRangeException, from every entry point that takes a kind.
    /// </summary>
    [Fact]
    public void ScratchDirectory_TryCreateLink_NullArgumentsOrUndefinedKind_Throws()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        var undefined = (LinkKind)99;
        string full;
        string reason;

        // Act and assert
        Assert.Throws<ArgumentNullException>(() => scratch.TryCreateLink(LinkKind.HardLink, null!, "a", out full, out reason));
        Assert.Throws<ArgumentNullException>(() => scratch.TryCreateLink(LinkKind.HardLink, "a", null!, out full, out reason));
        Assert.Throws<ArgumentOutOfRangeException>(() => scratch.TryCreateLink(undefined, "a", "b", out full, out reason));
        Assert.Throws<ArgumentOutOfRangeException>(() => scratch.TryCreateLink(undefined, "a", "b", relativeTarget: true, out full, out reason));
        Assert.Throws<ArgumentOutOfRangeException>(() => scratch.CanCreateLink(undefined, out reason));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScratchDirectory.IsLinkRequired(undefined));
    }

    /// <summary>
    ///     Validates that the probe reports hard links and the system's folder links as creatable, and leaves nothing in
    ///     the scratch folder.
    /// </summary>
    [Fact]
    public void ScratchDirectory_CanCreateLink_HardLinkAndFolderLink_TrueAndNoTraceLeft()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        var folderKind = OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder;

        // Act
        var hard = scratch.CanCreateLink(LinkKind.HardLink, out var hardReason);
        var folder = scratch.CanCreateLink(folderKind, out var folderReason);

        // Assert
        Assert.True(hard, hardReason);
        Assert.True(folder, folderReason);
        Assert.Equal(string.Empty, hardReason);
        Assert.Equal(string.Empty, folderReason);
        Assert.Empty(Directory.GetFileSystemEntries(scratch.Path));
    }

    /// <summary>
    ///     Validates that a junction is reported creatable on Windows and unsupported, with a reason, elsewhere.
    /// </summary>
    [Fact]
    public void ScratchDirectory_CanCreateLink_Junction_TrueOnWindowsFalseWithReasonElsewhere()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        var can = scratch.CanCreateLink(LinkKind.Junction, out var reason);

        // Assert
        Assert.Equal(OperatingSystem.IsWindows(), can);
        Assert.Equal(can, reason.Length == 0);
        Assert.Empty(Directory.GetFileSystemEntries(scratch.Path));
    }

    /// <summary>
    ///     Validates that the answer for a kind is the same when asked again and from another scratch folder, and is
    ///     remembered for the process: a scratch folder that is already deleted still answers from the cache.
    /// </summary>
    [Fact]
    public void ScratchDirectory_CanCreateLink_RepeatedAndSecondFolder_SameAnswerCached()
    {
        // Arrange
        using var first = ScratchDirectory.Create("fs-test-");
        var second = ScratchDirectory.Create("fs-test-");

        // Act
        var firstAnswer = first.CanCreateLink(LinkKind.HardLink, out var firstReason);
        var again = first.CanCreateLink(LinkKind.HardLink, out var againReason);
        second.Delete();
        var deleted = second.CanCreateLink(LinkKind.HardLink, out var deletedReason);

        // Assert
        Assert.Equal(firstAnswer, again);
        Assert.Equal(firstAnswer, deleted);
        Assert.Equal(firstReason, againReason);
        Assert.Equal(firstReason, deletedReason);
    }

    /// <summary>
    ///     Validates that a link is required only when the variable is exactly 1 and the system can create the kind.
    /// </summary>
    [Fact]
    public void ScratchDirectory_IsLinkRequired_VariableValues_RequiredOnlyWhenOneAndKindSupported()
    {
        // Act and assert
        foreach (var kind in Enum.GetValues<LinkKind>())
        {
            var supported = kind != LinkKind.Junction || OperatingSystem.IsWindows();
            Assert.Equal(supported, ScratchDirectory.IsLinkRequired(kind, "1"));
            Assert.False(ScratchDirectory.IsLinkRequired(kind, null));
            Assert.False(ScratchDirectory.IsLinkRequired(kind, string.Empty));
            Assert.False(ScratchDirectory.IsLinkRequired(kind, "0"));
            Assert.False(ScratchDirectory.IsLinkRequired(kind, "true"));
        }
    }

    /// <summary>
    ///     Validates that the public method reads the real variable and agrees with the pure overload (it never writes
    ///     the variable, so parallel tests are not disturbed).
    /// </summary>
    [Fact]
    public void ScratchDirectory_IsLinkRequired_Environment_MatchesInternalOverload()
    {
        // Act and assert
        var value = Environment.GetEnvironmentVariable(ScratchDirectory.RequireLinksVariable);
        Assert.Equal("FILESCOPE_REQUIRE_LINKS", ScratchDirectory.RequireLinksVariable);
        foreach (var kind in Enum.GetValues<LinkKind>())
        {
            Assert.Equal(ScratchDirectory.IsLinkRequired(kind, value), ScratchDirectory.IsLinkRequired(kind));
        }
    }

    /// <summary>
    ///     Validates that RequireLink returns normally for a kind the machine can create, and rejects an undefined kind.
    /// </summary>
    [Fact]
    public void ScratchDirectory_RequireLink_AvailableKind_ReturnsNormally()
    {
        // Arrange (a hard link needs no privilege on any system)
        using var scratch = ScratchDirectory.Create("fs-test-");
        var undefined = (LinkKind)99;

        // Act and assert
        scratch.RequireLink(LinkKind.HardLink);
        Assert.Throws<ArgumentOutOfRangeException>(() => scratch.RequireLink(undefined));
    }

    /// <summary>
    ///     Validates that an unavailable kind that the run does not require throws LinkUnavailableException with the
    ///     kind and the reason (the pure overload forces the unavailable answer and the variable value, so the
    ///     environment is never changed).
    /// </summary>
    [Fact]
    public void ScratchDirectory_RequireLink_UnavailableNotRequired_ThrowsLinkUnavailableWithKindAndReason()
    {
        // Act and assert
        foreach (var variable in new string?[] { null, string.Empty, "0" })
        {
            var ex = Assert.Throws<LinkUnavailableException>(
                () => ScratchDirectory.RequireLink(LinkKind.SymbolicLinkFile, false, "no privilege", variable));
            Assert.Equal(LinkKind.SymbolicLinkFile, ex.Kind);
            Assert.Equal("no privilege", ex.Reason);
            Assert.Contains("no privilege", ex.Message, StringComparison.Ordinal);
        }

        Assert.Throws<ArgumentNullException>(() => new LinkUnavailableException(LinkKind.HardLink, null!));
    }

    /// <summary>
    ///     Validates that an unavailable kind that the run requires throws a failure exception (not
    ///     LinkUnavailableException) with the reason, and that a kind the system never offers is still skipped.
    /// </summary>
    [Fact]
    public void ScratchDirectory_RequireLink_UnavailableAndRequired_ThrowsFailureWithReason()
    {
        // Act
        var ex = Assert.Throws<InvalidOperationException>(
            () => ScratchDirectory.RequireLink(LinkKind.HardLink, false, "no privilege", "1"));

        // Assert
        Assert.Contains("no privilege", ex.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(LinkKind.HardLink), ex.Message, StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Throws<LinkUnavailableException>(
                () => ScratchDirectory.RequireLink(LinkKind.Junction, false, "not Windows", "1"));
        }
    }
}
