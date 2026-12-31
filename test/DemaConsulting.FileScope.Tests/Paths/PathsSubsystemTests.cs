namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Subsystem tests of the Paths subsystem: its units working together through the public static API and the
///     internal rule-set overloads, so the Windows and POSIX rules are exercised on every operating system.
/// </summary>
public class PathsSubsystemTests
{
    /// <summary>
    ///     Validates that the native name contract refuses a name through the shared fault vocabulary: a name over the
    ///     limit is TooLong and any other violation InvalidName, each as a PathException carrying the input, the catalog
    ///     message of its fault, and a fix, so the policy and the primitives report one refusal for one rule.
    /// </summary>
    [Fact]
    public void PathsSubsystem_NativeComponent_RefusedNames_CarryCatalogFaultMessageAndHint()
    {
        // Arrange
        var overlong = new string('a', 256);

        // Act
        var tooLong = Assert.Throws<PathException>(() => NativeComponent.Require(overlong, PathRules.Windows, NameUse.Existing));
        var invalid = Assert.Throws<PathException>(() => NativeComponent.Require("a/b", PathRules.Posix, NameUse.Existing));
        var decision = PathDecision.Refuse(PathFault.TooLong, overlong);

        // Assert
        Assert.Equal(PathFault.TooLong, tooLong.Fault);
        Assert.Equal(overlong, tooLong.Input);
        Assert.Equal(decision.Message, tooLong.Message);
        Assert.Equal(PathFault.InvalidName, invalid.Fault);
        Assert.Contains("invalid name", invalid.Message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(invalid.Hint));
    }

    /// <summary>
    ///     Validates that relative resolution under native rules follows each platform's naming rules, under both rule
    ///     sets on every operating system: POSIX accepts a colon name that the portable rules refuse, Windows refuses it
    ///     as an alternate stream, and both refuse an escape.
    /// </summary>
    [Fact]
    public void PathsSubsystem_ResolveUnderNative_PlatformRules()
    {
        // Act / Assert: POSIX rules accept the names that Windows refuses
        Assert.Equal("/root/a.pdf:2", FsPath.ResolveUnder("/root", "a.pdf:2", PathRules.Posix, checkReserved: false, native: true));
        Assert.Equal(
            PathFault.InvalidName,
            Assert.Throws<PathException>(() => FsPath.ResolveUnder("/root", "a.pdf:2", PathRules.Posix, checkReserved: false)).Fault);

        // Assert: Windows rules refuse the stream name, the trailing dot, and the reserved name
        Assert.Equal(
            PathFault.AlternateStream,
            Assert.Throws<PathException>(() => FsPath.ResolveUnder(@"C:\root", "a.pdf:2", PathRules.Windows, checkReserved: true, native: true)).Fault);
        Assert.Equal(
            PathFault.InvalidName,
            Assert.Throws<PathException>(() => FsPath.ResolveUnder(@"C:\root", "a./b", PathRules.Windows, checkReserved: true, native: true)).Fault);
        Assert.Equal(
            PathFault.ReservedName,
            Assert.Throws<PathException>(() => FsPath.ResolveUnder(@"C:\root", "con.txt", PathRules.Windows, checkReserved: true, native: true)).Fault);

        // Assert: an escape is refused under both
        Assert.Equal(
            PathFault.Escapes,
            Assert.Throws<PathException>(() => FsPath.ResolveUnder("/root", "../x", PathRules.Posix, checkReserved: false, native: true)).Fault);
    }

    /// <summary>
    ///     Validates that a relative path is resolved against the caller's base, not the process working directory.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Resolve_RelativePath_UsesCallerBase()
    {
        // Arrange: a base that is not the working directory
        var baseDirectory = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-paths-base"));
        Assert.NotEqual(Environment.CurrentDirectory, baseDirectory);

        // Act
        var resolved = FsPath.Resolve(baseDirectory, Path.Join("docs", "a.md"));

        // Assert
        Assert.Equal(Path.Join(baseDirectory, "docs", "a.md"), resolved);
    }

    /// <summary>
    ///     Validates that joining keeps every segment and refuses a rooted later segment.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Join_RootedLaterSegment_Refused()
    {
        // Act / Assert
        Assert.Equal("/a/b", FsPath.Join("/a", ["b"], PathRules.Posix));
        Assert.Equal(PathFault.Rooted, Assert.Throws<PathException>(() => FsPath.Join("/a", ["/b"], PathRules.Posix)).Fault);
    }

    /// <summary>
    ///     Validates that normalization unifies separators, collapses '.' and '..', and keeps escaping '..'.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Normalize_MixedSeparators_Canonical()
    {
        // Act / Assert: under both rule sets
        Assert.Equal(@"..\a\c", PathNormalizer.Normalize(PathSyntax.Parse(@"..//a/./b\..\c", PathRules.Windows)));
        Assert.Equal("../a/c", PathNormalizer.Normalize(PathSyntax.Parse("..//a/./b/../c", PathRules.Posix)));
    }

    /// <summary>
    ///     Validates that extended-length paths are treated as their ordinary form with '..' collapsed.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Normalize_ExtendedLengthParent_Collapsed()
    {
        // Act / Assert: both spellings of the prefix
        Assert.Equal(@"C:\outside", PathNormalizer.Normalize(PathSyntax.Parse(@"\\?\C:\root\..\outside", PathRules.Windows)));
        Assert.Equal(@"C:\outside", PathNormalizer.Normalize(PathSyntax.Parse("//?/C:/root/../outside", PathRules.Windows)));
    }

    /// <summary>
    ///     Validates that device-namespace paths are classified and refused as inputs.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Classify_DevicePaths_DeviceNamespaceRefused()
    {
        // Act / Assert
        Assert.Equal(PathForm.DeviceNamespace, PathSyntax.Parse(@"\\.\PhysicalDrive0", PathRules.Windows).Form);
        Assert.Equal(PathForm.DeviceNamespace, PathSyntax.Parse(@"\\?\GLOBALROOT\Device\HarddiskVolume1", PathRules.Windows).Form);
        Assert.Equal(PathFault.DeviceNamespace, Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", @"\\.\COM1", PathRules.Windows)).Fault);
    }

    /// <summary>
    ///     Validates that drive-relative and root-relative paths are refused with their faults instead of resolved.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Resolve_DriveAndRootRelative_Refused()
    {
        // Act / Assert
        Assert.Equal(PathFault.DriveRelative, Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", "C:foo", PathRules.Windows)).Fault);
        Assert.Equal(PathFault.RootRelative, Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", @"\foo", PathRules.Windows)).Fault);
    }

    /// <summary>
    ///     Validates that both network spellings are classified as network paths.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Classify_UncForms_Network()
    {
        // Act / Assert
        Assert.Equal(PathForm.Network, PathSyntax.Parse(@"\\server\share\x", PathRules.Windows).Form);
        Assert.Equal(PathForm.Network, PathSyntax.Parse("//server/share/x", PathRules.Windows).Form);
        Assert.Equal(PathForm.Network, PathSyntax.Parse(@"\\?\UNC\server\share\x", PathRules.Windows).Form);
    }

    /// <summary>
    ///     Validates that alternate data streams and short-name aliases are detected lexically.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Parse_StreamAndShortName_HazardsDetected()
    {
        // Act
        var hazards = PathSyntax.Parse(@"PROGRA~1\file.txt:stream", PathRules.Windows).Hazards;

        // Assert
        Assert.True(hazards.HasFlag(PathHazards.AlternateStream));
        Assert.True(hazards.HasFlag(PathHazards.ShortName));
    }

    /// <summary>
    ///     Validates that the identity comparer follows the operating system and is used for containment.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Identity_CurrentPlatform_UsedForContainment()
    {
        // Arrange
        var root = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-Identity"));
        var variant = Path.Join(Path.GetDirectoryName(root)!, "FS-IDENTITY", "x");

        // Act / Assert: the case variant is under the root exactly where case is ignored
        Assert.Equal(!OperatingSystem.IsLinux(), PathIdentity.Comparer.Equals("A", "a"));
        Assert.Equal(!OperatingSystem.IsLinux(), FsPath.IsUnder(root, variant));
    }

    /// <summary>
    ///     Validates that the on-disk spelling is returned and an ambiguous spelling is refused.
    /// </summary>
    [Fact]
    public void PathsSubsystem_GetOnDiskCase_SpellingAndAmbiguity_Handled()
    {
        // Arrange: a real file, and a scripted folder with two case variants
        using var tree = new TestTree();
        tree.Write("Data.TXT");
        var scripted = new ScriptedPrimitives { Rules = PathRules.Posix };
        scripted.Existing.UnionWith(["/", "/d"]);
        scripted.Listings["/"] = [new DirectoryEntry("d", EntryKind.Folder)];
        scripted.Listings["/d"] = [new DirectoryEntry("FILE", EntryKind.File), new DirectoryEntry("file", EntryKind.File)];

        // Act / Assert: the disk spelling is returned; an inexact spelling of two variants is ambiguous
        Assert.Equal(Path.Join(tree.Root, "Data.TXT"), FsPath.GetOnDiskCase(Path.Join(tree.Root, "data.txt")));
        Assert.Equal(PathFault.Ambiguous, Assert.Throws<PathException>(() => FsPath.GetOnDiskCase("/d/File", scripted, PathRules.Posix)).Fault);
    }

    /// <summary>
    ///     Validates lexical containment with sibling prefixes and volume roots.
    /// </summary>
    [Fact]
    public void PathsSubsystem_IsUnder_SiblingAndVolumeRoot_Correct()
    {
        // Act / Assert
        Assert.False(FsPath.IsUnderNormalized(@"C:\root", @"C:\root-other\x", PathRules.Windows, IdentityRule.IgnoreCase));
        Assert.True(FsPath.IsUnderNormalized(@"C:\", @"C:\root", PathRules.Windows, IdentityRule.IgnoreCase));
        Assert.True(FsPath.IsUnderNormalized("/", "/root", PathRules.Posix, IdentityRule.Ordinal));
    }

    /// <summary>
    ///     Validates that untrusted relative paths are placed under a root or refused with the escape reason.
    /// </summary>
    [Fact]
    public void PathsSubsystem_ResolveUnder_EscapeRefusedDotsAccepted()
    {
        // Act / Assert
        Assert.Equal("/root/a..b.txt", FsPath.ResolveUnder("/root", "a..b.txt", PathRules.Posix, false));
        Assert.Equal(PathFault.Escapes, Assert.Throws<PathException>(() => FsPath.ResolveUnder("/root", "../x", PathRules.Posix, false)).Fault);
        Assert.Equal(PathFault.Rooted, Assert.Throws<PathException>(() => FsPath.ResolveUnder("/root", "/x", PathRules.Posix, false)).Fault);
    }

    /// <summary>
    ///     Validates that the portable rule refuses invalid, reserved, and over-long names.
    /// </summary>
    [Fact]
    public void PathsSubsystem_PortableName_InvalidNames_Refused()
    {
        // Act / Assert
        Assert.False(PortableName.IsValid("a:b", out var invalid));
        Assert.False(PortableName.IsValid("aux.md", out var reserved));
        Assert.False(PortableName.IsValid(new string('n', 256), out var tooLong));
        Assert.Equal((PathFault.InvalidName, PathFault.ReservedName, PathFault.TooLong), (invalid, reserved, tooLong));
    }

    /// <summary>
    ///     Validates that mapping is deterministic and collisions are reported.
    /// </summary>
    [Fact]
    public void PathsSubsystem_PortableName_MapAndCollisions_Deterministic()
    {
        // Act / Assert
        Assert.Equal(PortableName.From("A <b>"), PortableName.From("A <b>"));
        Assert.Single(PortableName.FindCollisions(["x/y", "x\\y"]));
    }

    /// <summary>
    ///     Validates that unsafe package segments are refused.
    /// </summary>
    [Fact]
    public void PathsSubsystem_PackageSegment_UnsafeRefused()
    {
        // Act / Assert
        Assert.True(PortableName.IsSafePackageSegment("Newtonsoft.Json"));
        Assert.False(PortableName.IsSafePackageSegment("../evil"));
    }

    /// <summary>
    ///     Validates that an input fault carries the fault, the input as written, a one-line message, and a hint.
    /// </summary>
    [Fact]
    public void PathsSubsystem_Faults_ExceptionCarriesFaultInputMessageHint()
    {
        // Act
        var ex = Assert.Throws<PathException>(() => FsPath.Join("/a", ["/etc"], PathRules.Posix));

        // Assert
        Assert.Equal(PathFault.Rooted, ex.Fault);
        Assert.Equal("/etc", ex.Input);
        Assert.Equal("Path '/etc' is rooted where a relative path is required; write a path relative to its base folder.", ex.Message);
        Assert.NotNull(ex.Hint);
    }

    /// <summary>
    ///     Validates that the subsystem names a refused link component in the caller's own text: the written prefix
    ///     through the link is found under both rule sets, and a link refusal built from it carries it in the decision,
    ///     the message, and the exception of the throwing form, which round-trips to the same decision.
    /// </summary>
    [Fact]
    public void PathsSubsystem_LinkComponent_DecisionAndException_CarryLinkPath()
    {
        // Arrange: the link is the second written segment of each path
        var posix = PathSyntax.PrefixThroughSegment("docs/./shared/a.md", 1, PathRules.Posix);
        var windows = PathSyntax.PrefixThroughSegment(@"C:\work\shared\a.md", 1, PathRules.Windows);

        // Act
        var decision = PathDecision.RefuseLink("docs/./shared/a.md", posix);
        var exception = Assert.IsType<PathAccessException>(decision.ToException());

        // Assert
        Assert.Equal("docs/./shared", posix);
        Assert.Equal(@"C:\work\shared", windows);
        Assert.Equal("docs/./shared", decision.LinkPath);
        Assert.Contains("the symbolic link or junction 'docs/./shared'", decision.Message, StringComparison.Ordinal);
        Assert.Equal("docs/./shared", exception.LinkPath);
        Assert.Equal(decision.Message, exception.Message);
        Assert.Equal(decision, exception.ToDecision());
    }
}
