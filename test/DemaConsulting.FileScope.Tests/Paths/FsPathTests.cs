namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Unit tests of the FsPath unit: join, resolve, normalize, classify, containment, on-disk case, and display form.
/// </summary>
public class FsPathTests
{
    /// <summary>
    ///     Validates that relative segments are joined with exactly one separator and never dropped.
    /// </summary>
    [Fact]
    public void FsPath_Join_RelativeSegments_JoinedWithOneSeparator()
    {
        // Act / Assert: under both rule sets, with and without a trailing separator on the base
        Assert.Equal(@"C:\base\a\b.txt", FsPath.Join(@"C:\base", ["a", "b.txt"], PathRules.Windows));
        Assert.Equal(@"C:\base\a", FsPath.Join(@"C:\base\", ["a"], PathRules.Windows));
        Assert.Equal("/base/a/b.txt", FsPath.Join("/base", ["a", "b.txt"], PathRules.Posix));
    }

    /// <summary>
    ///     Validates that a fully qualified later segment is refused with Rooted instead of replacing the base.
    /// </summary>
    [Fact]
    public void FsPath_Join_RootedSegment_ThrowsRooted()
    {
        // Act / Assert: a rooted segment under both rule sets
        Assert.Equal(PathFault.Rooted, Assert.Throws<PathException>(() => FsPath.Join(@"C:\base", [@"D:\x"], PathRules.Windows)).Fault);
        Assert.Equal(PathFault.Rooted, Assert.Throws<PathException>(() => FsPath.Join("/base", ["/etc/passwd"], PathRules.Posix)).Fault);
    }

    /// <summary>
    ///     Validates that drive-relative and root-relative later segments are refused with their own faults.
    /// </summary>
    [Fact]
    public void FsPath_Join_DriveOrRootRelativeSegment_ThrowsSpecificFault()
    {
        // Act / Assert
        Assert.Equal(PathFault.DriveRelative, Assert.Throws<PathException>(() => FsPath.Join(@"C:\base", ["D:x"], PathRules.Windows)).Fault);
        Assert.Equal(PathFault.RootRelative, Assert.Throws<PathException>(() => FsPath.Join(@"C:\base", [@"\x"], PathRules.Windows)).Fault);
    }

    /// <summary>
    ///     Validates that empty segments are skipped.
    /// </summary>
    [Fact]
    public void FsPath_Join_EmptySegment_Skipped()
    {
        // Act / Assert
        Assert.Equal("/a/b", FsPath.Join("/a", [string.Empty, "b"], PathRules.Posix));
    }

    /// <summary>
    ///     Validates that a relative path is joined to the caller's base and normalized.
    /// </summary>
    [Fact]
    public void FsPath_Resolve_RelativePath_JoinedToBase()
    {
        // Act / Assert: under both rule sets
        Assert.Equal(@"C:\base\b", FsPath.Resolve(@"C:\base", @"a\..\b", PathRules.Windows).Text);
        Assert.Equal("/base/b", FsPath.Resolve("/base", "a/../b", PathRules.Posix).Text);
    }

    /// <summary>
    ///     Validates that a fully qualified path ignores the base.
    /// </summary>
    [Fact]
    public void FsPath_Resolve_FullyQualifiedPath_IgnoresBase()
    {
        // Act / Assert
        Assert.Equal("/etc/x", FsPath.Resolve("/base", "/etc/./x", PathRules.Posix).Text);
        Assert.Equal(@"D:\x", FsPath.Resolve(@"C:\base", @"\\?\D:\y\..\x", PathRules.Windows).Text);
    }

    /// <summary>
    ///     Validates that a relative path with a base that is not fully qualified is refused, never resolved against
    ///     the working directory.
    /// </summary>
    [Fact]
    public void FsPath_Resolve_RelativeBase_ThrowsUnsupported()
    {
        // Act / Assert
        var ex = Assert.Throws<PathException>(() => FsPath.Resolve("relative", "x", PathRules.Posix));
        Assert.Equal(PathFault.Unsupported, ex.Fault);
    }

    /// <summary>
    ///     Validates that drive-relative and device paths are refused instead of resolved.
    /// </summary>
    [Fact]
    public void FsPath_Resolve_DriveRelativeOrDevice_Throws()
    {
        // Act / Assert
        Assert.Equal(PathFault.DriveRelative, Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", "D:x", PathRules.Windows)).Fault);
        Assert.Equal(PathFault.DeviceNamespace, Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", @"\\.\PhysicalDrive0", PathRules.Windows)).Fault);
    }

    /// <summary>
    ///     Validates that the public Normalize and Classify use the current platform's rules.
    /// </summary>
    [Fact]
    public void FsPath_NormalizeAndClassify_CurrentPlatform_UsePlatformRules()
    {
        // Act
        var normalized = FsPath.Normalize("a/./b/../c");
        var form = FsPath.Classify("/x");

        // Assert: the platform separator, and '/x' is root-relative only on Windows
        Assert.Equal("a" + Path.DirectorySeparatorChar + "c", normalized);
        Assert.Equal(OperatingSystem.IsWindows() ? PathForm.RootRelative : PathForm.FullyQualified, form);
    }

    /// <summary>
    ///     Validates that a sibling folder sharing the root's prefix is not under the root.
    /// </summary>
    [Fact]
    public void FsPath_IsUnder_SiblingPrefix_False()
    {
        // Act / Assert
        Assert.False(FsPath.IsUnderNormalized("/root", "/root-other/x", PathRules.Posix, IdentityRule.Ordinal));
        Assert.False(FsPath.IsUnderNormalized(@"C:\root", @"C:\root-other", PathRules.Windows, IdentityRule.IgnoreCase));
    }

    /// <summary>
    ///     Validates that the root itself and its descendants are under it, including below a volume root.
    /// </summary>
    [Fact]
    public void FsPath_IsUnder_RootChildAndVolumeRoot_True()
    {
        // Act / Assert
        Assert.True(FsPath.IsUnderNormalized("/root", "/root", PathRules.Posix, IdentityRule.Ordinal));
        Assert.True(FsPath.IsUnderNormalized("/root", "/root/a/b", PathRules.Posix, IdentityRule.Ordinal));
        Assert.True(FsPath.IsUnderNormalized(@"C:\", @"C:\x", PathRules.Windows, IdentityRule.IgnoreCase));
        Assert.True(FsPath.IsUnderNormalized("/", "/x", PathRules.Posix, IdentityRule.Ordinal));
    }

    /// <summary>
    ///     Validates that containment compares with the identity rule.
    /// </summary>
    [Fact]
    public void FsPath_IsUnder_CaseVariant_FollowsIdentityRule()
    {
        // Act / Assert: ignore case on Windows rules, exact on Linux rules
        Assert.True(FsPath.IsUnderNormalized(@"C:\Root", @"c:\root\x", PathRules.Windows, IdentityRule.IgnoreCase));
        Assert.False(FsPath.IsUnderNormalized("/Root", "/root/x", PathRules.Posix, IdentityRule.Ordinal));
    }

    /// <summary>
    ///     Validates that the public IsUnder normalizes both paths first.
    /// </summary>
    [Fact]
    public void FsPath_IsUnder_Unnormalized_NormalizedFirst()
    {
        // Arrange: a root and a path that escapes it only after normalization
        var root = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-root"));

        // Act / Assert
        Assert.True(FsPath.IsUnder(root, Path.Join(root, "a", "..", "b")));
        Assert.False(FsPath.IsUnder(root, Path.Join(root, "..", "fs-root-other")));
    }

    /// <summary>
    ///     Validates that names that merely contain '..' are ordinary names under a root.
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnder_DotsInName_Accepted()
    {
        // Act / Assert
        Assert.Equal("/root/a..b.txt", FsPath.ResolveUnder("/root", "a..b.txt", PathRules.Posix, checkReserved: false));
        Assert.Equal(@"C:\root\..data\x", FsPath.ResolveUnder(@"C:\root", "..data/x", PathRules.Windows, checkReserved: true));
    }

    /// <summary>
    ///     Validates that a relative path rising above the root is refused with Escapes.
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnder_Escape_ThrowsEscapes()
    {
        // Act / Assert
        var ex = Assert.Throws<PathException>(() => FsPath.ResolveUnder("/root", "a/../../x", PathRules.Posix, checkReserved: false));
        Assert.Equal(PathFault.Escapes, ex.Fault);
    }

    /// <summary>
    ///     Validates that non-relative input is refused with its form's fault.
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnder_NonRelative_ThrowsFormFault()
    {
        // Act / Assert
        Assert.Equal(PathFault.Rooted, Assert.Throws<PathException>(() => FsPath.ResolveUnder("/root", "/etc/x", PathRules.Posix, false)).Fault);
        Assert.Equal(PathFault.DeviceNamespace, Assert.Throws<PathException>(() => FsPath.ResolveUnder(@"C:\root", @"\\.\x", PathRules.Windows, true)).Fault);
    }

    /// <summary>
    ///     Validates that an invalid name segment is refused with InvalidName.
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnder_InvalidName_ThrowsInvalidName()
    {
        // Act / Assert: a stream name and a trailing dot
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => FsPath.ResolveUnder(@"C:\root", "name:stream", PathRules.Windows, true)).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => FsPath.ResolveUnder("/root", "a./b", PathRules.Posix, false)).Fault);
    }

    /// <summary>
    ///     Validates that reserved device names are refused only when the reserved-name rule applies.
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnder_ReservedName_DependsOnRule()
    {
        // Act / Assert: refused with the rule (Windows, macOS), accepted without it (Linux)
        Assert.Equal(PathFault.ReservedName, Assert.Throws<PathException>(() => FsPath.ResolveUnder(@"C:\root", "con.txt", PathRules.Windows, true)).Fault);
        Assert.Equal("/root/con.txt", FsPath.ResolveUnder("/root", "con.txt", PathRules.Posix, checkReserved: false));
    }

    /// <summary>
    ///     Validates that the native resolution places a nested relative path under the root and refuses rooted input and
    ///     an escape, as the portable resolution does (every operating system).
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnderNative_RelativeAndEscapes_ResolvedOrRefused()
    {
        // Arrange
        var root = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-root"));

        // Act
        var nested = FsPath.ResolveUnderNative(root, "a/b/c.txt");
        var rooted = Assert.Throws<PathException>(() => FsPath.ResolveUnderNative(root, Path.GetFullPath(Path.Join(root, "x"))));
        var escape = Assert.Throws<PathException>(() => FsPath.ResolveUnderNative(root, "a/../../x"));

        // Assert
        Assert.Equal(Path.Join(root, "a", "b", "c.txt"), nested);
        Assert.Equal(PathFault.Rooted, rooted.Fault);
        Assert.Equal(PathFault.Escapes, escape.Fault);
    }

    /// <summary>
    ///     Validates that on Linux and macOS the native resolution accepts a colon, a star, and a question mark in a name,
    ///     and that the portable resolution still refuses a colon name there (Linux and macOS only).
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnderNative_ColonStarQuestionNames_Accepted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the native rules accept these names on Linux and macOS only");

        // Arrange
        var root = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-root"));

        // Act / Assert
        Assert.Equal(Path.Join(root, "a.pdf:2"), FsPath.ResolveUnderNative(root, "a.pdf:2"));
        Assert.Equal(Path.Join(root, "a*b"), FsPath.ResolveUnderNative(root, "a*b"));
        Assert.Equal(Path.Join(root, "d", "a?"), FsPath.ResolveUnderNative(root, "d/a?"));
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => FsPath.ResolveUnder(root, "a.pdf:2")).Fault);
    }

    /// <summary>
    ///     Validates that on Windows the native resolution refuses a colon name as an alternate stream, a trailing dot
    ///     as an invalid name, and a reserved device name (Windows only).
    /// </summary>
    [Fact]
    public void FsPath_ResolveUnderNative_ColonName_RefusedAlternateStream()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the native rules refuse these names on Windows only");

        // Arrange
        var root = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-root"));

        // Act / Assert
        Assert.Equal(PathFault.AlternateStream, Assert.Throws<PathException>(() => FsPath.ResolveUnderNative(root, "a.pdf:2")).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => FsPath.ResolveUnderNative(root, "a./b")).Fault);
        Assert.Equal(PathFault.ReservedName, Assert.Throws<PathException>(() => FsPath.ResolveUnderNative(root, "CON")).Fault);
    }

    /// <summary>
    ///     Validates that the try form reports the same fault and message as the throwing form.
    /// </summary>
    [Fact]
    public void FsPath_TryResolveUnder_Escape_ReturnsDecision()
    {
        // Arrange
        var root = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-root"));
        var thrown = Assert.Throws<PathException>(() => FsPath.ResolveUnder(root, "../x"));

        // Act
        var ok = FsPath.TryResolveUnder(root, "../x", out var path, out var decision);

        // Assert
        Assert.False(ok);
        Assert.Null(path);
        Assert.Equal(PathFault.Escapes, decision.Fault);
        Assert.Equal(thrown.Message, decision.Message);
    }

    /// <summary>
    ///     Validates that the on-disk spelling of each segment is returned for a path written in the wrong case.
    /// </summary>
    [Fact]
    public void FsPath_GetOnDiskCase_WrongCase_ReturnsDiskSpelling()
    {
        // Arrange: a real file with mixed case
        using var tree = new TestTree();
        tree.Write("Docs/ReadMe.md");

        // Act
        var spelled = FsPath.GetOnDiskCase(Path.Join(tree.Root, "docs", "README.MD"));

        // Assert
        Assert.Equal(Path.Join(tree.Root, "Docs", "ReadMe.md"), spelled);
    }

    /// <summary>
    ///     Validates that a missing segment is reported as a missing file naming the input.
    /// </summary>
    [Fact]
    public void FsPath_GetOnDiskCase_Missing_ThrowsNotFound()
    {
        // Arrange
        using var tree = new TestTree();

        // Act / Assert
        var missing = Path.Join(tree.Root, "missing.txt");
        var ex = Assert.Throws<FileNotFoundException>(() => FsPath.GetOnDiskCase(missing));
        Assert.Equal(missing, ex.FileName);
    }

    /// <summary>
    ///     Validates that a segment matching two entries ignoring case (but neither exactly) is refused with Ambiguous.
    /// </summary>
    [Fact]
    public void FsPath_GetOnDiskCase_TwoInexactMatches_ThrowsAmbiguous()
    {
        // Arrange: a scripted folder listing two case variants
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.UnionWith(["/", "/data"]);
        primitives.Listings["/"] = [new DirectoryEntry("data", EntryKind.Folder)];
        primitives.Listings["/data"] = [new DirectoryEntry("FILE", EntryKind.File), new DirectoryEntry("file", EntryKind.File)];

        // Act / Assert: an exact match wins, an inexact one is ambiguous
        Assert.Equal("/data/file", FsPath.GetOnDiskCase("/data/file", primitives, PathRules.Posix));
        var ex = Assert.Throws<PathException>(() => FsPath.GetOnDiskCase("/data/File", primitives, PathRules.Posix));
        Assert.Equal(PathFault.Ambiguous, ex.Fault);
    }

    /// <summary>
    ///     Validates that a path that is not fully qualified is refused with Unsupported.
    /// </summary>
    [Fact]
    public void FsPath_GetOnDiskCase_RelativePath_ThrowsUnsupported()
    {
        // Act / Assert
        var ex = Assert.Throws<PathException>(() => FsPath.GetOnDiskCase("relative/x", new ScriptedPrimitives(), PathRules.Posix));
        Assert.Equal(PathFault.Unsupported, ex.Fault);
    }

    /// <summary>
    ///     Validates the forward-slash display form: converted under Windows rules, unchanged under POSIX rules.
    /// </summary>
    [Fact]
    public void FsPath_ToForwardSlashes_ByRules_ConvertsOnlyWindowsSeparators()
    {
        // Act / Assert
        Assert.Equal("C:/a/b", FsPath.ToForwardSlashes(@"C:\a\b", PathRules.Windows));
        Assert.Equal(@"a\b/c", FsPath.ToForwardSlashes(@"a\b/c", PathRules.Posix));
    }
}
