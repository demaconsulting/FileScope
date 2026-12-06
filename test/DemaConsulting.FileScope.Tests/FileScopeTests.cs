using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of FileScope: the public path API, and the contained-mode read core (roots, decision, and walk)
///     exercised end to end on the real file system.
/// </summary>
/// <remarks>
///     The contained-mode scenarios drive the internal read core directly until the public Scope type lands; they then
///     move to Scope unchanged in intent.
/// </remarks>
public class FileScopeTests
{
    /// <summary>
    ///     Validates that a relative path is resolved against the caller's base folder, never the process working
    ///     folder.
    /// </summary>
    [Fact]
    public void FileScope_Resolve_RelativePath_UsesBaseNotWorkingDirectory()
    {
        // Arrange
        using var tree = new TestTree();
        var workingDirectory = Environment.CurrentDirectory;

        // Act
        var resolved = FsPath.Resolve(tree.Root, "sub/../f.txt");

        // Assert
        Assert.Equal(tree.R("f.txt"), resolved);
        Assert.False(resolved.StartsWith(workingDirectory + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        Assert.Equal(workingDirectory, Environment.CurrentDirectory);
    }

    /// <summary>
    ///     Validates that joining a rooted later segment is refused with the Rooted fault.
    /// </summary>
    [Fact]
    public void FileScope_Join_RootedLaterSegment_ThrowsRooted()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.Join(tree.Root, "sub", tree.Outside));

        // Assert
        Assert.Equal(PathFault.Rooted, error.Fault);
    }

    /// <summary>
    ///     Validates that joining relative segments keeps every segment.
    /// </summary>
    [Fact]
    public void FileScope_Join_RelativeSegments_KeepsAllSegments()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var joined = FsPath.Join(tree.Root, "a", "b", "c", "d.txt");

        // Assert
        Assert.Equal(tree.R("a/b/c/d.txt"), joined);
    }

    /// <summary>
    ///     Validates that normalization collapses '.', '..', and repeated separators without consulting the file
    ///     system.
    /// </summary>
    [Fact]
    public void FileScope_Normalize_MixedSeparatorsAndDots_ReturnsCanonicalForm()
    {
        // Arrange
        var separator = Path.DirectorySeparatorChar;

        // Act
        var normalized = FsPath.Normalize("a/./b//c/../d");

        // Assert
        Assert.Equal($"a{separator}b{separator}d", normalized);
    }

    /// <summary>
    ///     Validates that an extended-length path's '..' segments are collapsed (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Resolve_ExtendedLengthWithParent_CollapsesParent()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var resolved = FsPath.Resolve(@"C:\base", @"\\?\C:\root\..\outside");

        // Assert
        Assert.Equal(@"C:\outside", resolved);
    }

    /// <summary>
    ///     Validates that a drive-relative path is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Resolve_DriveRelative_ThrowsDriveRelative()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", "C:foo"));

        // Assert
        Assert.Equal(PathFault.DriveRelative, error.Fault);
    }

    /// <summary>
    ///     Validates that a device-namespace path is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Resolve_DevicePath_ThrowsDeviceNamespace()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", @"\\.\COM1"));

        // Assert
        Assert.Equal(PathFault.DeviceNamespace, error.Fault);
    }

    /// <summary>
    ///     Validates that a UNC path is classified as a network path (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Classify_UncPath_ReturnsNetwork()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var form = FsPath.Classify(@"\\server\share\f.txt");

        // Assert
        Assert.Equal(PathForm.Network, form);
    }

    /// <summary>
    ///     Validates that case variants are the same path on Windows and macOS.
    /// </summary>
    [Fact]
    public void FileScope_PathIdentity_CaseVariant_EqualOnWindowsAndMac()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "case-insensitive platform rule");

        // Act
        var equal = PathIdentity.Comparer.Equals("/Root/File.TXT", "/root/file.txt");

        // Assert
        Assert.True(equal);
        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathIdentity.Comparison);
    }

    /// <summary>
    ///     Validates that case variants are different paths on Linux.
    /// </summary>
    [Fact]
    public void FileScope_PathIdentity_CaseVariant_DistinctOnLinux()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsLinux(), "case-sensitive platform rule");

        // Act
        var equal = PathIdentity.Comparer.Equals("/Root/File.TXT", "/root/file.txt");

        // Assert
        Assert.False(equal);
        Assert.Equal(StringComparison.Ordinal, PathIdentity.Comparison);
    }

    /// <summary>
    ///     Validates that the on-disk spelling of a wrongly cased path is returned.
    /// </summary>
    [Fact]
    public void FileScope_GetOnDiskCase_WrongCase_ReturnsDiskSpelling()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("Sub/File.txt");

        // Act
        var spelled = FsPath.GetOnDiskCase(tree.R("sub/FILE.TXT"));

        // Assert
        Assert.Equal(tree.R("Sub/File.txt"), spelled);
    }

    /// <summary>
    ///     Validates that a spelling matching two case variants on disk is refused as ambiguous (Linux).
    /// </summary>
    [Fact]
    public void FileScope_GetOnDiskCase_TwoCaseVariants_ThrowsAmbiguous()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsLinux(), "case-sensitive file system");
        using var tree = new TestTree();
        tree.Write("File.txt");
        tree.Write("FILE.txt");

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.GetOnDiskCase(tree.R("file.txt")));

        // Assert
        Assert.Equal(PathFault.Ambiguous, error.Fault);
    }

    /// <summary>
    ///     Validates that a sibling folder sharing the root's name as a prefix is not under the root.
    /// </summary>
    [Fact]
    public void FileScope_IsUnder_SiblingWithSamePrefix_ReturnsFalse()
    {
        // Arrange
        using var tree = new TestTree();

        // Act / Assert
        Assert.False(FsPath.IsUnder(tree.Root, tree.Root + "-sibling"));
        Assert.True(FsPath.IsUnder(tree.Root, tree.R("a/b")));
    }

    /// <summary>
    ///     Validates that resolving an untrusted path that climbs out of the root is refused with the Escapes fault.
    /// </summary>
    [Fact]
    public void FileScope_ResolveUnder_EscapingPath_ThrowsEscapes()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.ResolveUnder(tree.Root, "a/../../outside/f.txt"));

        // Assert
        Assert.Equal(PathFault.Escapes, error.Fault);
    }

    /// <summary>
    ///     Validates that a name containing dots ('a..b') is a name, not a parent reference.
    /// </summary>
    [Fact]
    public void FileScope_ResolveUnder_NameWithDots_Accepted()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var resolved = FsPath.ResolveUnder(tree.Root, "a..b/c");

        // Assert
        Assert.Equal(tree.R("a..b/c"), resolved);
    }

    /// <summary>
    ///     Validates that a reserved device name with an extension is not a portable name.
    /// </summary>
    [Fact]
    public void FileScope_PortableName_ReservedNameWithExtension_Rejected()
    {
        // Act
        var valid = PortableName.IsValid("CON.txt", out var fault);

        // Assert
        Assert.False(valid);
        Assert.Equal(PathFault.ReservedName, fault);
    }

    /// <summary>
    ///     Validates that mapping text to a portable name is deterministic and yields a valid name.
    /// </summary>
    [Fact]
    public void FileScope_PortableName_FromText_MapsDeterministically()
    {
        // Act
        var first = PortableName.From("Report: Q1/Q2 <draft>");
        var second = PortableName.From("Report: Q1/Q2 <draft>");

        // Assert
        Assert.Equal(first, second);
        Assert.True(PortableName.IsValid(first, out _));
    }

    /// <summary>
    ///     Validates that a package segment containing a separator is rejected.
    /// </summary>
    [Fact]
    public void FileScope_PortableName_PackageSegmentWithSeparator_Rejected()
    {
        // Act / Assert
        Assert.False(PortableName.IsSafePackageSegment("a/b"));
        Assert.True(PortableName.IsSafePackageSegment("docs"));
    }

    /// <summary>
    ///     Validates the link modes on a link to the outside: follow reads it, within and block refuse it.
    /// </summary>
    [Fact]
    public void FileScope_LinkModes_LinkToOutside_FollowReadsWithinRefusesBlockRefuses()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var follow = tree.Open(LinkMode.Follow);
        using var within = tree.Open(LinkMode.Within);
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal("read:SECRET", follow.Outcome("escape/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome("escape/f.txt"));
        Assert.Equal("refused:LinkRefused", block.Outcome("escape/f.txt"));
    }

    /// <summary>
    ///     Validates that a contained read of a path outside every root throws OutsideRoots.
    /// </summary>
    [Fact]
    public void FileScope_Contained_PathOutsideRoots_ThrowsOutsideRoots()
    {
        // Arrange
        using var tree = new TestTree();
        using var block = tree.Open(LinkMode.Block);

        // Act
        var error = Assert.Throws<PathAccessException>(() => block.ReadText(tree.O("f.txt")));

        // Assert
        Assert.Equal(PathFault.OutsideRoots, error.Fault);
    }

    /// <summary>
    ///     Validates that renaming an ancestor of a root after the scope was created does not move the boundary: an
    ///     impostor created at the old path is never read.
    /// </summary>
    [Fact]
    public void FileScope_Contained_AncestorOfRootRenamedAfterCreation_BoundaryUnchanged()
    {
        // Arrange: root/anc/inner is the scope root
        using var tree = new TestTree();
        tree.Write("anc/inner/f.txt");
        var inner = tree.R("anc/inner");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var roots = RootSet.Open(primitives, inner, [inner], LinkMode.Within, false);
        var walker = new PathWalker(roots, new AccessEvaluator(roots));

        // Act: move the ancestor away (Windows refuses: the held root pins it) and plant an impostor at the old path
        var moved = TryMove(tree.R("anc"), tree.R("anc-moved"));
        if (moved)
        {
            tree.Write("anc/inner/f.txt", TestTree.Secret);
        }

        var outcome = new TestScope(roots, walker).Outcome("f.txt");

        // Assert: the original root is read or the read is refused; the impostor never is
        Assert.NotEqual("read:" + TestTree.Secret, outcome);
        Assert.Contains(outcome, new[] { "read:INSIDE", "refused:OutsideRoots" });
    }

    /// <summary>
    ///     Validates that a final name swapped for a link to the outside at each point of a contained read is refused
    ///     or reads the original file, never the outside.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_FinalNameSwappedForLinkAtEachHook_RefusedOrOriginal()
    {
        foreach (var hook in Hooks("f.txt"))
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("f.txt");
                AssertSwapIsSafe(tree, mode, hook, "f.txt", () =>
                {
                    File.Delete(tree.R("f.txt"));
                    tree.FolderLink("f.txt", tree.Outside);
                });
            }
        }
    }

    /// <summary>
    ///     Validates that a parent folder swapped for a link to the outside at each point of a contained read is refused
    ///     or reads the original file, never the outside.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_ParentSwappedForLinkAtEachHook_RefusedOrOriginal()
    {
        foreach (var hook in Hooks("dir", "f.txt"))
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("dir/f.txt");
                AssertSwapIsSafe(tree, mode, hook, "dir/f.txt", () =>
                {
                    Directory.Move(tree.R("dir"), tree.R("dir.hold"));
                    tree.FolderLink("dir", tree.Outside);
                });
            }
        }
    }

    /// <summary>
    ///     Validates that a contained read never reads outside content while an attacker keeps swapping a folder with a
    ///     link to the outside (real race).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_ConcurrentDirectorySwap_NeverReadsOutside()
    {
        // Arrange
        using var tree = new TestTree();
        var before = tree.OutsideSnapshot();
        var outcomes = new OutcomeCounts();
        using (var attacker = RaceHarness.FolderSwapper(tree))
        using (var scope = tree.Open(LinkMode.Within))
        {
            // Act
            attacker.Start();
            for (var i = 0; i < RaceHarness.Iterations; i++)
            {
                try
                {
                    outcomes.Add(scope.Outcome("swap/f.txt"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    outcomes.Add("error:" + ex.GetType().Name);
                }
            }

            attacker.Stop();
        }

        // Assert
        Assert.Equal(0, outcomes.Get("read:" + TestTree.Secret));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a hard link inside the root to an outside file whose inside name is removed at each point of
    ///     a contained read is refused, never read, and that the outside is unchanged.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_HardLinkNameRemovedAtEachHook_NeverReadsOutside()
    {
        foreach (var hook in Hooks("hl.txt"))
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
                using var scope = tree.Open(mode, primitives);

                // The hook is armed after the scope is created, so it fires inside the read only
                var fired = false;
                primitives.Before = (operation, argument) =>
                {
                    if (!fired && operation == hook.Operation && (hook.Argument is null || hook.Argument == argument))
                    {
                        fired = true;
                        try
                        {
                            File.Delete(tree.R("hl.txt"));
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Pinned: the open handle does not share deletion (Windows)
                        }
                    }
                };

                // Act
                var outcome = scope.Outcome("hl.txt");

                // Assert: every outcome is a refusal; the outside file is never read or changed and no handle leaked
                var label = $"{mode} at {hook.Operation}({hook.Argument}): {outcome}";
                Assert.True(outcome.StartsWith("refused:", StringComparison.Ordinal), label);
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a contained read of a file with two hard links throws HardLinkRefused.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_FileWithTwoLinks_ThrowsHardLinkRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var within = tree.Open(LinkMode.Within);

        // Act
        var error = Assert.Throws<PathAccessException>(() => within.ReadText("hard.txt"));

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, error.Fault);
    }

    /// <summary>
    ///     Validates that opening a file with two hard links to rewrite it in place throws HardLinkRefused.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRewrite_FileWithTwoLinks_ThrowsHardLinkRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var block = tree.Open(LinkMode.Block);

        // Act
        var error = Assert.Throws<PathAccessException>(() => block.Walker.Open("hard.txt", OpenIntent.WriteFile));

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, error.Fault);
        Assert.Equal("f.txt=SECRET;secret.txt=SECRET", tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a contained read of an alternate data stream is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_AlternateStream_ThrowsAlternateStream()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "alternate data streams");
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var within = tree.Open(LinkMode.Within);

        // Act
        var outcome = within.Outcome("f.txt:hidden");

        // Assert
        Assert.Equal("refused:AlternateStream", outcome);
    }

    /// <summary>
    ///     Validates that a contained read of a folder throws NotRegularFile.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_Folder_ThrowsNotRegularFile()
    {
        // Arrange
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.R("sub"));
        using var block = tree.Open(LinkMode.Block);

        // Act
        var error = Assert.Throws<PathAccessException>(() => block.ReadText("sub"));

        // Assert
        Assert.Equal(PathFault.NotRegularFile, error.Fault);
    }

    /// <summary>
    ///     Validates that a contained read through a short-name alias is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_ShortName_ThrowsShortName()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short names");
        using var tree = new TestTree();
        tree.Write("LongFolderName/f.txt");
        using var block = tree.Open(LinkMode.Block);

        // Act
        var outcome = block.Outcome(@"LONGFO~1\f.txt");

        // Assert
        Assert.Equal("refused:ShortName", outcome);
    }

    /// <summary>
    ///     Validates that a contained read of a named pipe is refused without blocking (Linux and macOS).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_NamedPipe_ThrowsNotRegularFile()
    {
        // Arrange
        Assert.SkipWhen(OperatingSystem.IsWindows(), "named pipes in the file system are POSIX");
        using var tree = new TestTree();
        LinkFactory.CreateNamedPipe(tree.R("pipe"));
        using var within = tree.Open(LinkMode.Within);

        // Act
        var outcome = within.Outcome("pipe");

        // Assert
        Assert.Equal("refused:NotRegularFile", outcome);
    }

    /// <summary>
    ///     Validates that a contained scope is refused on primitives without race-safe operations.
    /// </summary>
    [Fact]
    public void FileScope_Contained_PrimitivesWithoutRaceSafety_ThrowsUnsupported()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None };

        // Act
        var error = Assert.Throws<PathException>(() => tree.OpenScope(LinkMode.Block, primitives));

        // Assert
        Assert.Equal(PathFault.Unsupported, error.Fault);
    }

    /// <summary>
    ///     Validates that explicitly accepting reduced guarantees creates the scope and reports no race safety.
    /// </summary>
    [Fact]
    public void FileScope_Contained_AcceptReducedGuarantees_ReportsNoRaceSafety()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None };

        // Act
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        var read = scope.TryReadAllText("f.txt", out var text, out var decision);

        // Assert: the name-based fallback reads, and reports the read as reduced
        Assert.False(scope.HasRaceSafety);
        Assert.True(read);
        Assert.Equal(TestTree.Inside, text);
        Assert.True(decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that a contained scope whose root is on a file system not identified as local (unknown, as for
    ///     FUSE, or network) is refused with NetworkRefused as an access refusal, and that explicitly accepting reduced
    ///     guarantees creates the scope, reads through it, and reports no race safety.
    /// </summary>
    [Fact]
    public void FileScope_Contained_RootNotOnLocalFileSystem_ThrowsNetworkRefused()
    {
        // Arrange: the real tree, with every handle reported on an unknown or a network file system
        using var tree = new TestTree();
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var unknown = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Unknown };
        var network = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Network };

        // Act
        var unknownError = Assert.Throws<PathAccessException>(() => tree.OpenScope(LinkMode.Within, unknown));
        var networkError = Assert.Throws<PathAccessException>(() => tree.OpenScope(LinkMode.Block, network));
        using var accepted = tree.OpenScope(LinkMode.Within, unknown, acceptReducedGuarantees: true);
        var outcome = accepted.Outcome("f.txt");

        // Assert
        Assert.Equal(PathFault.NetworkRefused, unknownError.Fault);
        Assert.Equal(PathFault.NetworkRefused, networkError.Fault);
        Assert.IsAssignableFrom<UnauthorizedAccessException>(unknownError);
        Assert.Empty(unknown.Leaked(accepted.RootSet.Roots[0].Handle));
        Assert.Empty(network.Leaked());
        Assert.False(accepted.HasRaceSafety);
        Assert.Equal("read:INSIDE", outcome);
    }

    /// <summary>
    ///     Validates that a read through a file system that is not identified as local, mounted inside a local root, is
    ///     refused without the opt-in and, with reduced guarantees accepted, is allowed only with the reduced marker,
    ///     while the scope keeps reporting race safety and a read on the local file system is not marked.
    /// </summary>
    [Fact]
    public void FileScope_Contained_MountNotLocalUnderLocalRoot_ReportsReducedGuarantees()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system, as when FUSE is mounted there
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && (string.Equals(real, mnt, StringComparison.OrdinalIgnoreCase) ||
                                     real.StartsWith(mnt + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    ? FileSystemLocality.Unknown
                    : locality,
        };
        using var refusing = tree.Open(LinkMode.Within, primitives);
        using var accepting = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        var refused = refusing.Walker.TryOpen("mnt/f.txt", OpenIntent.ReadFile);
        var crossed = accepting.Walker.TryOpen("mnt/f.txt", OpenIntent.ReadFile);
        var local = accepting.Walker.TryOpen("f.txt", OpenIntent.ReadFile);
        crossed.Handle?.Dispose();
        local.Handle?.Dispose();

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refused.Decision.Fault);
        Assert.True(crossed.Decision.IsAllowed);
        Assert.True(crossed.Decision.ReducedGuarantees);
        Assert.True(local.Decision.IsAllowed);
        Assert.False(local.Decision.ReducedGuarantees);
        Assert.True(accepting.Roots.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that input faults are argument exceptions.
    /// </summary>
    [Fact]
    public void FileScope_Errors_InputFault_IsArgumentException()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var error = Record.Exception(() => FsPath.ResolveUnder(tree.Root, "../x"));

        // Assert
        Assert.IsType<PathException>(error);
        Assert.IsAssignableFrom<ArgumentException>(error);
    }

    /// <summary>
    ///     Validates that access refusals are unauthorized-access exceptions.
    /// </summary>
    [Fact]
    public void FileScope_Errors_AccessRefusal_IsUnauthorizedAccessException()
    {
        // Arrange
        using var tree = new TestTree();
        using var within = tree.Open(LinkMode.Within);

        // Act
        var error = Record.Exception(() => within.ReadText("../outside/f.txt"));

        // Assert
        Assert.IsType<PathAccessException>(error);
        Assert.IsAssignableFrom<UnauthorizedAccessException>(error);
    }

    /// <summary>
    ///     Validates that the message of every fault is one line that names the input.
    /// </summary>
    [Fact]
    public void FileScope_Messages_EveryFault_OneLineWithInput()
    {
        foreach (var fault in Enum.GetValues<PathFault>().Where(f => f != PathFault.None))
        {
            // Act
            var input = new PathException(fault, "dir/in\nput.txt");
            var access = new PathAccessException(fault, "dir/in\nput.txt");

            // Assert
            foreach (var message in new[] { input.Message, access.Message })
            {
                Assert.DoesNotContain('\n', message);
                Assert.DoesNotContain('\r', message);
                Assert.Contains("dir/in?put.txt", message, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    ///     Validates that the library never references the console or process exit.
    /// </summary>
    [Fact]
    public void FileScope_Library_NoConsoleOrExitReferences()
    {
        // Arrange
        using var stream = File.OpenRead(typeof(FsPath).Assembly.Location);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();

        // Act: every type reference and every member reference on System.Environment
        var types = reader.TypeReferences.Select(h => reader.GetTypeReference(h))
            .Select(t => reader.GetString(t.Namespace) + "." + reader.GetString(t.Name)).ToList();
        var environmentMembers = reader.MemberReferences.Select(h => reader.GetMemberReference(h))
            .Where(m => m.Parent.Kind == HandleKind.TypeReference &&
                        Name(reader, (TypeReferenceHandle)m.Parent) == "System.Environment")
            .Select(m => reader.GetString(m.Name)).ToList();

        // Assert
        Assert.DoesNotContain("System.Console", types);
        Assert.DoesNotContain("Exit", environmentMembers);
        Assert.DoesNotContain("FailFast", environmentMembers);
    }

    /// <summary>
    ///     Validates that the library references only assemblies of the shared framework.
    /// </summary>
    [Fact]
    public void FileScope_Library_ReferencesOnlyFrameworkAssemblies()
    {
        // Arrange
        var frameworkFolder = Path.GetDirectoryName(typeof(object).Assembly.Location)!;

        // Act
        var references = typeof(FsPath).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        // Assert
        Assert.NotEmpty(references);
        Assert.All(references, name => Assert.True(File.Exists(Path.Join(frameworkFolder, name + ".dll")), name));
    }

    /// <summary>
    ///     Gets the injection points of a contained read: the kernel fast path, opening each name, and reading the
    ///     opened handle's facts and real path.
    /// </summary>
    /// <param name="names">The names the walk opens, in order.</param>
    /// <returns>The hook points as (operation, argument) pairs; a null argument matches any.</returns>
    private static IEnumerable<(PrimitiveOperation Operation, string? Argument)> Hooks(params string[] names) =>
        new (PrimitiveOperation, string?)[] { (PrimitiveOperation.KernelResolve, null) }
            .Concat(names.Select(n => (PrimitiveOperation.OpenChild, (string?)n)))
            .Concat([(PrimitiveOperation.GetInfo, null), (PrimitiveOperation.GetRealPath, null)]);

    /// <summary>
    ///     Runs a contained read with a swap injected at one hook point and asserts that it was refused or read the
    ///     original, that the outside is unchanged, and that no handle leaked.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="hook">The hook point.</param>
    /// <param name="path">The path to read.</param>
    /// <param name="swap">The swap.</param>
    private static void AssertSwapIsSafe(TestTree tree, LinkMode mode, (PrimitiveOperation Operation, string? Argument) hook, string path, Action swap)
    {
        var before = tree.OutsideSnapshot();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(mode, primitives);

        // The hook is armed after the scope is created, so it fires inside the read only
        var fired = false;
        primitives.Before = (operation, argument) =>
        {
            if (!fired && operation == hook.Operation && (hook.Argument is null || hook.Argument == argument))
            {
                // A handle the walk holds may pin the entry (Windows); the swap then cannot happen
                fired = true;
                try
                {
                    swap();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Pinned: the read must then complete on the original entry
                }
            }
        };

        var outcome = scope.Outcome(path);
        var label = $"{mode} at {hook.Operation}({hook.Argument}): {outcome}";
        // A block-mode read of an entry renamed after it was opened is refused as an alias (its real path no longer spells
        // the requested names), and an entry whose name was removed after it was opened is refused as changed; every
        // outcome other than the original content is a refusal
        Assert.True(
            outcome is "read:INSIDE" or "refused:OutsideRoots" or "refused:LinkRefused" or "refused:NotFound" or "refused:ShortName" or
                "refused:Changed",
            label);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Moves a folder, reporting whether the operating system allowed it.
    /// </summary>
    /// <param name="from">The folder.</param>
    /// <param name="to">The new path.</param>
    /// <returns>True when moved.</returns>
    private static bool TryMove(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Gets the full name of a referenced type.
    /// </summary>
    /// <param name="reader">The metadata reader.</param>
    /// <param name="handle">The type reference.</param>
    /// <returns>The namespace-qualified name.</returns>
    private static string Name(MetadataReader reader, TypeReferenceHandle handle)
    {
        var type = reader.GetTypeReference(handle);
        return reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
    }
}
