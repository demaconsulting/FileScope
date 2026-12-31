namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Unit tests of the LinkCreator unit: hard links, junctions, and symbolic links created with direct operating-system
///     calls, with every refusal reported as a reason.
/// </summary>
public class LinkCreatorTests
{
    /// <summary>
    ///     Validates that a hard link is a second name of the same file, on every operating system, and needs no
    ///     privilege.
    /// </summary>
    [Fact]
    public void LinkCreator_TryCreate_HardLink_SameFileIdentity()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        var existing = scratch.WriteText("a.txt", "A");
        var link = scratch.PathOf("h.txt");

        // Act
        var created = LinkCreator.TryCreate(LinkKind.HardLink, link, existing, relativeTarget: false, out var reason);

        // Assert
        Assert.True(created, reason);
        Assert.Equal(string.Empty, reason);
        Assert.True(scratch.Scope.IsSameFile("a.txt", "h.txt"));
        Assert.Equal("A", File.ReadAllText(link));
    }

    /// <summary>
    ///     Validates that a hard link to a missing file or to a folder is refused with a reason and leaves no entry.
    /// </summary>
    [Fact]
    public void LinkCreator_TryCreate_HardLinkToMissingFileOrFolder_FalseWithReasonNothingCreated()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        var folder = scratch.CreateFolder("d");
        var missingLink = scratch.PathOf("h1.txt");
        var folderLink = scratch.PathOf("h2.txt");

        // Act
        var missing = LinkCreator.TryCreate(LinkKind.HardLink, missingLink, scratch.PathOf("missing.txt"), false, out var missingReason);
        var ofFolder = LinkCreator.TryCreate(LinkKind.HardLink, folderLink, folder, false, out var folderReason);

        // Assert
        Assert.False(missing);
        Assert.False(ofFolder);
        Assert.NotEmpty(missingReason);
        Assert.NotEmpty(folderReason);
        Assert.False(LinkCreator.EntryExists(missingLink));
        Assert.False(LinkCreator.EntryExists(folderLink));
    }

    /// <summary>
    ///     Validates that a junction needs no privilege, is a reparse point, and resolves to its target folder.
    /// </summary>
    [Fact]
    public void LinkCreator_TryCreate_Junction_ResolvesToTargetWithoutPrivilege()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "junctions exist only on Windows");

        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        scratch.WriteText("real/f.txt", "F");
        var link = scratch.PathOf("j");
        var target = TestTree.RealPathOf(scratch.PathOf("real"));

        // Act
        var created = LinkCreator.TryCreate(LinkKind.Junction, link, target, relativeTarget: false, out var reason);

        // Assert
        Assert.True(created, reason);
        Assert.Equal(string.Empty, reason);
        Assert.NotEqual(0, (int)(File.GetAttributes(link) & FileAttributes.ReparsePoint));
        Assert.Equal("F", File.ReadAllText(Path.Join(link, "f.txt")));
        Assert.Equal(target, Directory.ResolveLinkTarget(link, returnFinalTarget: false)?.FullName);
    }

    /// <summary>
    ///     Validates that a junction target that does not fit the 16-bit length fields of a reparse buffer (which hold at
    ///     most 16 KiB) is refused with a reason, never cast to a wrapped length that would describe another target, and
    ///     that the folder stays an ordinary folder.
    /// </summary>
    [Fact]
    public void LinkCreator_TrySetJunction_OversizedTarget_RefusedNoWrap()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "junctions exist only on Windows");

        // Arrange: a target of 40,000 characters is 80,008 bytes of substitute name, which a 16-bit cast would wrap
        using var scratch = ScratchDirectory.Create("fs-test-");
        var folder = scratch.PathOf("j");
        Directory.CreateDirectory(folder);

        // Act
        var tooLong = LinkCreator.TrySetJunction(folder, @"C:\" + new string('a', 40_000), out var reason);
        var justTooLong = LinkCreator.TrySetJunction(folder, @"C:\" + new string('a', 8_300), out var justReason);

        // Assert
        Assert.False(tooLong);
        Assert.Contains("too long", reason, StringComparison.Ordinal);
        Assert.False(justTooLong);
        Assert.Contains("too long", justReason, StringComparison.Ordinal);
        Assert.Equal(0, (int)(File.GetAttributes(folder) & FileAttributes.ReparsePoint));
    }

    /// <summary>
    ///     Validates that a junction to a target that does not exist is created and dangles, as loop fixtures need.
    /// </summary>
    [Fact]
    public void LinkCreator_TryCreate_JunctionToMissingTarget_CreatedDangling()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "junctions exist only on Windows");

        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        var link = scratch.PathOf("j");

        // Act
        var created = LinkCreator.TryCreate(LinkKind.Junction, link, scratch.PathOf("missing"), false, out var reason);

        // Assert
        Assert.True(created, reason);
        Assert.NotEqual(0, (int)(File.GetAttributes(link) & FileAttributes.ReparsePoint));
        Assert.False(Directory.Exists(scratch.PathOf("missing")));
    }

    /// <summary>
    ///     Validates that a junction is refused with a reason on Linux and macOS, where none exist, and nothing is created.
    /// </summary>
    [Fact]
    public void LinkCreator_TryCreate_JunctionOnUnix_FalseWithReason()
    {
        Assert.SkipUnless(!OperatingSystem.IsWindows(), "junctions exist on Windows");

        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        var folder = scratch.CreateFolder("real");
        var link = scratch.PathOf("j");

        // Act
        var supported = LinkCreator.IsSupported(LinkKind.Junction, out var supportReason);
        var created = LinkCreator.TryCreate(LinkKind.Junction, link, folder, false, out var reason);

        // Assert
        Assert.False(supported);
        Assert.False(created);
        Assert.Contains("Windows", reason, StringComparison.Ordinal);
        Assert.Equal(reason, supportReason);
        Assert.False(LinkCreator.EntryExists(link));
    }

    /// <summary>
    ///     Validates that symbolic links to a file and to a folder store the absolute target, or the target relative to
    ///     the link's folder, and resolve to their targets.
    /// </summary>
    [Fact]
    public void LinkCreator_TryCreate_SymbolicLinkFileAndFolder_AbsoluteAndRelativeTargetsStored()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");
        Capability.RequireLink(scratch, LinkKind.SymbolicLinkFile);
        Capability.RequireLink(scratch, LinkKind.SymbolicLinkFolder);
        var file = scratch.WriteText("real/f.txt", "F");
        scratch.WriteText("real/d/g.txt", "G");
        var folder = scratch.PathOf("real/d");
        var links = scratch.CreateFolder("links");
        var relativeFile = Path.GetRelativePath(links, file);
        var relativeFolder = Path.GetRelativePath(links, folder);

        // Act
        var absoluteFileCreated = LinkCreator.TryCreate(LinkKind.SymbolicLinkFile, Path.Join(links, "af"), file, false, out var r1);
        var relativeFileCreated = LinkCreator.TryCreate(LinkKind.SymbolicLinkFile, Path.Join(links, "rf"), file, true, out var r2);
        var absoluteFolderCreated = LinkCreator.TryCreate(LinkKind.SymbolicLinkFolder, Path.Join(links, "ad"), folder, false, out var r3);
        var relativeFolderCreated = LinkCreator.TryCreate(LinkKind.SymbolicLinkFolder, Path.Join(links, "rd"), folder, true, out var r4);

        // Assert
        Assert.True(absoluteFileCreated, r1);
        Assert.True(relativeFileCreated, r2);
        Assert.True(absoluteFolderCreated, r3);
        Assert.True(relativeFolderCreated, r4);
        Assert.Equal(file, new FileInfo(Path.Join(links, "af")).LinkTarget);
        Assert.Equal(relativeFile, new FileInfo(Path.Join(links, "rf")).LinkTarget);
        Assert.Equal(folder, new DirectoryInfo(Path.Join(links, "ad")).LinkTarget);
        Assert.Equal(relativeFolder, new DirectoryInfo(Path.Join(links, "rd")).LinkTarget);
        Assert.Equal("F", File.ReadAllText(Path.Join(links, "rf")));
        Assert.Equal("G", File.ReadAllText(Path.Join(links, "rd", "g.txt")));
    }

    /// <summary>
    ///     Validates that an existing name, or a folder that does not exist for the link, is refused with a reason for
    ///     every kind the system offers, and that the existing entry is left as it was.
    /// </summary>
    [Fact]
    public void LinkCreator_TryCreate_LinkNameExistsOrParentMissing_FalseWithReasonNothingCreated()
    {
        foreach (var kind in Enum.GetValues<LinkKind>())
        {
            // Arrange: a file or folder holds the link name; the target exists
            using var scratch = ScratchDirectory.Create("fs-test-");
            var target = kind is LinkKind.HardLink or LinkKind.SymbolicLinkFile
                ? scratch.WriteText("target", "T")
                : scratch.CreateFolder("target");
            var taken = scratch.PathOf("taken");
            if (kind is LinkKind.HardLink or LinkKind.SymbolicLinkFile)
            {
                File.WriteAllText(taken, "KEEP");
            }
            else
            {
                Directory.CreateDirectory(taken);
            }

            var supported = LinkCreator.IsSupported(kind, out _);

            // Act
            var exists = LinkCreator.TryCreate(kind, taken, target, false, out var existsReason);
            var noParent = LinkCreator.TryCreate(kind, scratch.PathOf("missing/link"), target, false, out var parentReason);

            // Assert
            Assert.False(exists, kind.ToString());
            Assert.False(noParent, kind.ToString());
            Assert.NotEmpty(existsReason);
            Assert.NotEmpty(parentReason);
            Assert.False(Directory.Exists(scratch.PathOf("missing")), kind.ToString());
            if (supported)
            {
                Assert.Contains("exists", existsReason, StringComparison.Ordinal);
                if (kind is LinkKind.HardLink or LinkKind.SymbolicLinkFile)
                {
                    Assert.Equal("KEEP", File.ReadAllText(taken));
                }
                else
                {
                    Assert.Equal(0, (int)(File.GetAttributes(taken) & FileAttributes.ReparsePoint));
                    Assert.Empty(Directory.GetFileSystemEntries(taken));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a missing privilege, in either shape the base class library reports it, is described with Developer
    ///     Mode and an administrator, and that other failures keep their message.
    /// </summary>
    [Fact]
    public void LinkCreator_DescribeSymbolicLinkFailure_PrivilegeNotHeld_NamesDeveloperModeOrAdministrator()
    {
        // Arrange: ERROR_PRIVILEGE_NOT_HELD (1314) as a Windows error code in the exception, and as an access exception
        var asIoException = new IOException("A required privilege is not held.", unchecked((int)0x80070522));
        var asAccessException = new UnauthorizedAccessException("Access is denied.");
        var other = new IOException("The disk is full.", unchecked((int)0x80070070));

        // Act
        var io = LinkCreator.DescribeSymbolicLinkFailure(asIoException);
        var access = LinkCreator.DescribeSymbolicLinkFailure(asAccessException);
        var unrelated = LinkCreator.DescribeSymbolicLinkFailure(other);

        // Assert
        Assert.Contains("Developer Mode or an administrator", io, StringComparison.Ordinal);
        Assert.Contains("A required privilege is not held.", io, StringComparison.Ordinal);
        Assert.Contains("Developer Mode or an administrator", access, StringComparison.Ordinal);
        Assert.Equal("The disk is full.", unrelated);
    }

    /// <summary>
    ///     Validates that the guard finds the first link between the root and a path, ignores the root and the path
    ///     itself, and returns nothing when no folder between them is a link.
    /// </summary>
    [Fact]
    public void LinkCreator_FindLinkAncestor_LinkBetweenRootAndPath_ReturnsLinkNull_WhenNone()
    {
        // Arrange: via is a folder link to real
        using var scratch = ScratchDirectory.Create("fs-test-");
        scratch.CreateFolder("real");
        var via = scratch.PathOf("via");
        TestTree.CreateFolderLink(via, scratch.PathOf("real"));

        // Act
        var below = LinkCreator.FindLinkAncestor(scratch.Path, Path.Join(via, "deep", "x.txt"));
        var direct = LinkCreator.FindLinkAncestor(scratch.Path, Path.Join(via, "x.txt"));
        var linkItself = LinkCreator.FindLinkAncestor(scratch.Path, via);
        var plain = LinkCreator.FindLinkAncestor(scratch.Path, scratch.PathOf("real/deep/x.txt"));

        // Assert
        Assert.Equal(via, below);
        Assert.Equal(via, direct);
        Assert.Null(linkItself);
        Assert.Null(plain);
    }
}
