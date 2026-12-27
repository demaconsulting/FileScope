using System.Text;

namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Unit tests of the ScopeResolution unit through Scope.TryOpen: referrer-relative resolution, roots, link modes, hard
///     links, the real-path identity, and the refusals of references that are never local, over real temporary trees.
/// </summary>
public class ScopeResolutionTests
{
    /// <summary>The link modes under test.</summary>
    public static readonly TheoryData<LinkMode> Modes = new() { LinkMode.Follow, LinkMode.Within, LinkMode.Block };

    /// <summary>
    ///     Validates that a reference resolves against the folder of a referrer that does not exist on disk, in every link
    ///     mode, and reports the found location, the real-path identity, the length, and a readable stream.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_RelativeToLogicalReferrer_Opens(LinkMode mode)
    {
        // Arrange: the referrer docs/doc.md is never written
        using var tree = new TestTree();
        tree.Write("docs/img/a.txt", "picture");
        using var scope = tree.OpenScope(mode);
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var opened = scope.TryOpen("img/a.txt", referrer, out var resource, out var decision);

        // Assert
        Assert.True(opened);
        Assert.NotNull(resource);
        using (resource)
        {
            Assert.True(decision.IsAllowed);
            Assert.Equal("docs/img/a.txt", resource.Location.Path);
            Assert.Equal(tree.R("docs/img/a.txt"), resource.Identity);
            Assert.Equal(7, resource.Length);
            Assert.False(resource.ReducedGuarantees);
            using var reader = new StreamReader(resource.Stream, Encoding.UTF8);
            Assert.Equal("picture", reader.ReadToEnd());
        }
    }

    /// <summary>
    ///     Validates that a relative reference with the root referrer resolves against the base folder, never against the
    ///     process working directory, and that a missing file is NotFound.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_RootReferrer_UsesBaseFolderAndReportsMiss()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var found = scope.TryOpen("a.txt", out var resource, out _);
        var missing = scope.TryOpen("missing.txt", ContentLocation.Root, out var none, out var decision);

        // Assert
        Assert.True(found);
        resource!.Dispose();
        Assert.False(missing);
        Assert.Null(none);
        Assert.Equal(PathFault.NotFound, decision.Fault);
        Assert.True(decision.IsMissing());
    }

    /// <summary>
    ///     Validates the '..' rule: a reference that leaves the base folder is allowed in the follow mode and refused with
    ///     OutsideRoots in the within and block modes, as the scope's own relative paths are.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_AboveTheBaseFolder_FollowAllowedContainedRefused(LinkMode mode)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.txt");
        using var scope = tree.OpenScope(mode);

        // Act
        var fromRoot = scope.TryOpen("../outside/f.txt", ContentLocation.Root, out var first, out var firstDecision);
        var fromDocs = scope.TryOpen("../../outside/f.txt", ContentLocation.Parse("docs/doc.md"), out var second, out var secondDecision);
        var escapingReferrer = scope.TryOpen("f.txt", ContentLocation.Parse("../outside/doc.md"), out var third, out var thirdDecision);

        // Assert
        if (mode == LinkMode.Follow)
        {
            Assert.True(fromRoot && fromDocs && escapingReferrer);
            Assert.True(first!.Location.IsEscaping);
            Assert.Equal("../outside/f.txt", first.Location.Path);
            Assert.Equal(tree.O("f.txt"), first.Identity);
            first.Dispose();
            second!.Dispose();
            third!.Dispose();
        }
        else
        {
            Assert.False(fromRoot || fromDocs || escapingReferrer);
            Assert.Equal(PathFault.OutsideRoots, firstDecision.Fault);
            Assert.Equal(PathFault.OutsideRoots, secondDecision.Fault);
            Assert.Equal(PathFault.OutsideRoots, thirdDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a rooted reference ignores the referrer: it is allowed inside the roots in every mode, and
    ///     outside them only in the follow mode, as a path and as a local file: URI.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_RootedReference_DecidedByTheRoots(LinkMode mode)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.txt", "inside");
        using var scope = tree.OpenScope(mode);
        var referrer = ContentLocation.Parse("elsewhere/doc.md");
        var inside = tree.R("docs/a.txt");
        var outside = tree.O("f.txt");

        // Act
        var insidePath = scope.TryOpen(inside, referrer, out var insideResource, out _);
        var insideUri = scope.TryOpen(new Uri(inside).AbsoluteUri, referrer, out var uriResource, out _);
        var outsidePath = scope.TryOpen(outside, referrer, out var outsideResource, out var outsideDecision);
        var outsideUri = scope.TryOpen(new Uri(outside).AbsoluteUri, referrer, out var outsideUriResource, out var outsideUriDecision);

        // Assert
        Assert.True(insidePath && insideUri);
        Assert.Equal("docs/a.txt", insideResource!.Location.Path);
        Assert.Equal("docs/a.txt", uriResource!.Location.Path);
        insideResource.Dispose();
        uriResource.Dispose();
        if (mode == LinkMode.Follow)
        {
            Assert.True(outsidePath && outsideUri);
            Assert.Equal("../outside/f.txt", outsideResource!.Location.Path);
            outsideResource.Dispose();
            outsideUriResource!.Dispose();
        }
        else
        {
            Assert.False(outsidePath || outsideUri);
            Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
            Assert.Equal(PathFault.OutsideRoots, outsideUriDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that every reference that is never a local file is refused with its own fault in every mode, before
    ///     any file is touched.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_NeverLocalReferences_RefusedInEveryMode(LinkMode mode)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.Write("data.csv");
        using var scope = tree.OpenScope(mode);
        var expected = new (string Reference, PathFault Fault)[]
        {
            ("https://example.com/a.txt", PathFault.RemoteRefused),
            ("ftp://example.com/a.txt", PathFault.RemoteRefused),
            (@"\\server\share\a.txt", PathFault.NetworkRefused),
            ("//server/share/a.txt", PathFault.NetworkRefused),
            ("file://server/share/a.txt", PathFault.NetworkRefused),
            (@"\\.\COM1", PathFault.DeviceNamespace),
            (@"\\?\C:\a.txt", PathFault.DeviceNamespace),
            ("data.csv:stream", PathFault.AlternateStream),
            ("a.txt:$DATA", PathFault.AlternateStream),
            ("C:a.txt", PathFault.DriveRelative),
            ("a\u0001.txt", PathFault.InvalidName),
            ("a\ntxt", PathFault.InvalidName),
            (string.Empty, PathFault.InvalidName),
            ("data:text/plain,hi", PathFault.Unsupported),
        };

        // Act / Assert
        foreach (var (reference, fault) in expected)
        {
            Assert.False(scope.TryOpen(reference, ContentLocation.Root, out var resource, out var decision), reference);
            Assert.Null(resource);
            Assert.Equal(fault, decision.Fault);
            Assert.DoesNotContain('\n', decision.Message);
        }
    }

    /// <summary>
    ///     Validates that a name with a character that Windows cannot name is a refusal there and a miss elsewhere, never an
    ///     operating-system exception, so a document with such a reference cannot crash its reader.
    /// </summary>
    /// <param name="reference">The reference as written.</param>
    [Theory]
    [InlineData("a|b.txt")]
    [InlineData("a?b.txt")]
    [InlineData("a*b.txt")]
    [InlineData("a<b>.txt")]
    [InlineData("a\"b.txt")]
    [InlineData("dir/a?v=1")]
    public void ScopeResolution_TryOpen_CharactersWindowsCannotName_RefusedWithoutException(string reference)
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var opened = scope.TryOpen(reference, ContentLocation.Root, out var resource, out var decision);

        // Assert
        Assert.False(opened);
        Assert.Null(resource);
        Assert.Equal(OperatingSystem.IsWindows() ? PathFault.InvalidName : PathFault.NotFound, decision.Fault);
    }

    /// <summary>
    ///     Validates that a folder is not a resource: it is refused NotRegularFile, and so is the root.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_FolderAndRoot_NotRegularFile()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("docs");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var folder = scope.TryOpen("docs", out _, out var folderDecision);
        var root = scope.TryOpen(".", out _, out var rootDecision);

        // Assert
        Assert.False(folder);
        Assert.Equal(PathFault.NotRegularFile, folderDecision.Fault);
        Assert.False(root);
        Assert.Equal(PathFault.NotRegularFile, rootDecision.Fault);
    }

    /// <summary>
    ///     Validates that a folder link to the outside is followed in the follow mode, is refused with OutsideRoots in the
    ///     within mode (the link is followed but leaves the roots), and with LinkRefused, naming the link as written, in
    ///     the block mode.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_LinkToOutside_FollowAllowedContainedRefused(LinkMode mode)
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var scope = tree.OpenScope(mode);

        // Act
        var opened = scope.TryOpen("escape/f.txt", ContentLocation.Parse("doc.md"), out var resource, out var decision);

        // Assert
        if (mode == LinkMode.Follow)
        {
            Assert.True(opened);
            using (resource)
            {
                Assert.Equal("escape/f.txt", resource!.Location.Path);
                Assert.Equal(tree.O("f.txt"), resource.Identity);
            }
        }
        else if (mode == LinkMode.Within)
        {
            Assert.False(opened);
            Assert.Equal(PathFault.OutsideRoots, decision.Fault);
        }
        else
        {
            Assert.False(opened);
            Assert.Equal(PathFault.LinkRefused, decision.Fault);
            Assert.Equal("escape/f.txt", decision.Input);
            Assert.Equal("escape", decision.LinkPath);
        }
    }

    /// <summary>
    ///     Validates that a link that stays inside the roots is followed in the within mode and refused in the block mode,
    ///     that the location is the path as written and never the link target, and that the identity is the real path, so
    ///     the two spellings of one file have one identity.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_LinkInsideRoots_WithinFollowsBlockRefuses_IdentityIsRealPath()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt", "real");
        tree.FolderLink("alias", tree.R("real"));
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var viaAlias = within.TryOpen("alias/f.txt", out var alias, out _);
        var direct = within.TryOpen("real/f.txt", out var real, out _);
        var blocked = block.TryOpen("alias/f.txt", out _, out var blockDecision);

        // Assert
        Assert.True(viaAlias && direct);
        using (alias)
        using (real)
        {
            Assert.Equal("alias/f.txt", alias!.Location.Path);
            Assert.Equal("real/f.txt", real!.Location.Path);
            Assert.Equal(real.Identity, alias.Identity);
            Assert.Equal(tree.R("real/f.txt"), alias.Identity);
        }

        Assert.False(blocked);
        Assert.Equal(PathFault.LinkRefused, blockDecision.Fault);
    }

    /// <summary>
    ///     Validates that a symbolic link to a file outside the roots is refused in the contained modes and followed in the
    ///     follow mode (skipped when the machine cannot create symbolic links).
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_SymbolicFileLinkToOutside_ContainedRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.SymbolicLink("link.txt", tree.O("secret.txt"));
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var followed = follow.TryOpen("link.txt", out var resource, out _);
        var withinResult = within.TryOpen("link.txt", out _, out var withinDecision);
        var blockResult = block.TryOpen("link.txt", out _, out var blockDecision);

        // Assert
        Assert.True(followed);
        resource!.Dispose();
        Assert.False(withinResult);
        Assert.False(blockResult);
        Assert.Equal(PathFault.LinkRefused, blockDecision.Fault);
        Assert.Contains(withinDecision.Fault, new[] { PathFault.LinkRefused, PathFault.OutsideRoots });
    }

    /// <summary>
    ///     Validates that a file with more than one hard link is refused with HardLinkRefused in the contained modes, and
    ///     read in the follow mode.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_HardLink_ContainedRefused(LinkMode mode)
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var scope = tree.OpenScope(mode);

        // Act
        var opened = scope.TryOpen("hl.txt", out var resource, out var decision);

        // Assert
        if (mode == LinkMode.Follow)
        {
            Assert.True(opened);
            resource!.Dispose();
        }
        else
        {
            Assert.False(opened);
            Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a scope created to allow hard links opens a hard-linked file in a contained mode.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_HardLinkAllowedByScope_Opens()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var scope = tree.OpenScope(LinkMode.Block, allowHardLinks: true);

        // Act
        var opened = scope.TryOpen("hl.txt", out var resource, out _);

        // Assert
        Assert.True(opened);
        resource!.Dispose();
    }

    /// <summary>
    ///     Validates the contract of a disposed scope and of null arguments, and that the scope is usable as the interface.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_DisposedAndNull_Throw()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var scope = tree.OpenScope(LinkMode.Within);
        IResourceResolver resolver = scope;
        var opened = resolver.TryOpen("a.txt", ContentLocation.Root, out var resource, out _);
        using (resource)
        {
            Assert.True(opened);
        }

        // Act
        Assert.Throws<ArgumentNullException>(() => scope.TryOpen(null!, ContentLocation.Root, out _, out _));
        scope.Dispose();

        // Assert: a disposed scope throws for a reference it would refuse before any file access, too
        Assert.Throws<ObjectDisposedException>(() => scope.TryOpen("a.txt", ContentLocation.Root, out _, out _));
        Assert.Throws<ObjectDisposedException>(() => scope.TryOpen("https://x/y", ContentLocation.Root, out _, out _));
    }

    /// <summary>
    ///     Validates that a resource owns its file handle: disposing the resource releases the file, so it can be deleted.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_DisposingTheResource_ReleasesTheFile()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var scope = tree.OpenScope(LinkMode.Follow);
        scope.TryOpen("a.txt", out var resource, out _);

        // Act
        resource!.Dispose();
        File.Delete(tree.R("a.txt"));

        // Assert
        Assert.False(File.Exists(tree.R("a.txt")));
    }

    /// <summary>
    ///     Validates that concurrent resolutions through one scope all succeed with the right content.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_ConcurrentUse_NoFailures()
    {
        // Arrange
        using var tree = new TestTree();
        for (var i = 0; i < 8; i++)
        {
            tree.Write($"docs/{i}.txt", $"content-{i}");
        }

        using var scope = tree.OpenScope(LinkMode.Within);
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        Parallel.For(0, 200, i =>
        {
            var n = i % 8;
            if (!scope.TryOpen($"{n}.txt", referrer, out var resource, out var decision))
            {
                failures.Add(decision.Fault.ToString());
                return;
            }

            using (resource)
            {
                using var reader = new StreamReader(resource.Stream);
                if (reader.ReadToEnd() != $"content-{n}")
                {
                    failures.Add("torn " + n);
                }
            }
        });

        // Assert
        Assert.Empty(failures);
    }

    /// <summary>
    ///     Validates that a percent-encoded or rooted stream, device, network, or remote form is refused before any file is
    ///     touched, on every platform and in every mode: an escape cannot smuggle in what the plain form refuses.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_PercentEncodedStreamAndDeviceForms_RefusedInEveryMode(LinkMode mode)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var scope = tree.OpenScope(mode);
        var inside = new Uri(tree.R("f.txt")).AbsoluteUri;
        var expected = new (string Reference, PathFault Fault)[]
        {
            (inside + Uri.EscapeDataString(":hidden"), PathFault.AlternateStream),
            (inside + Uri.EscapeDataString("::$DATA"), PathFault.AlternateStream),
            (tree.R("f.txt") + ":hidden", PathFault.AlternateStream),
            (tree.R("f.txt") + "::$DATA", PathFault.AlternateStream),
            ("file:///" + Uri.EscapeDataString(@"\\.\COM1"), PathFault.DeviceNamespace),
            ("file:///" + Uri.EscapeDataString(@"\\?\C:\f.txt"), PathFault.DeviceNamespace),
            ("file:///" + Uri.EscapeDataString(@"\\server\share\f.txt"), PathFault.NetworkRefused),
            ("file:///" + Uri.EscapeDataString("//server/share/f.txt"), PathFault.NetworkRefused),
            ("file:///f%00.txt", PathFault.InvalidName),
            ("file:///f%0A.txt", PathFault.InvalidName),
            ("x://host/f.txt", PathFault.RemoteRefused),
        };

        // Act / Assert
        foreach (var (reference, fault) in expected)
        {
            Assert.False(scope.TryOpen(reference, ContentLocation.Root, out var resource, out var decision), reference);
            Assert.Null(resource);
            Assert.Equal(fault, decision.Fault);
            Assert.DoesNotContain('\n', decision.Message);
        }
    }

    /// <summary>
    ///     Validates on a file system that is sensitive to Unicode normalization (Windows and Linux) that the composed and
    ///     the decomposed spelling of a name are two files that each open on their own, and that a spelling with no file
    ///     is a miss rather than the other form.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_UnicodeNormalizationVariants_DistinctFilesOnWindowsAndLinux()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), "normalization-sensitive file systems");
        using var tree = new TestTree();
        tree.Write("caf\u00E9.txt", "composed");
        tree.Write("cafe\u0301.txt", "decomposed");
        tree.Write("only\u00E9.txt", "only composed");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var composed = Outcome(scope, "caf\u00E9.txt");
        var decomposed = Outcome(scope, "cafe\u0301.txt");
        var missing = Outcome(scope, "only" + "e\u0301.txt");

        // Assert
        Assert.Equal("read:composed", composed);
        Assert.Equal("read:decomposed", decomposed);
        Assert.Equal("refused:NotFound", missing);
    }

    /// <summary>
    ///     Validates on macOS, whose file systems may match names regardless of normalization, that the decomposed
    ///     spelling of a composed name either misses or opens that same file under the root, and never anything else.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_UnicodeNormalizationVariant_MacOS_MissOrTheSameFileUnderTheRoot()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");
        using var tree = new TestTree();
        tree.Write("caf\u00E9.txt", "composed");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var opened = scope.TryOpen("cafe\u0301.txt", ContentLocation.Root, out var resource, out var decision);

        // Assert
        if (opened)
        {
            using (resource)
            {
                Assert.Equal(tree.R("caf\u00E9.txt").Normalize(System.Text.NormalizationForm.FormC), resource!.Identity.Normalize(System.Text.NormalizationForm.FormC));
            }
        }
        else
        {
            Assert.Equal(PathFault.NotFound, decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a case variant of a name or of the root opens the file exactly when the folder ignores case
    ///     (Windows and, by default, macOS) and is a miss or a refusal where it does not (Linux), and that a case variant
    ///     of a path outside the roots is never read.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_CaseVariants_FollowTheFileSystemAndNeverLeaveTheRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/Readme.txt", "inside");
        var ignoresCase = tree.IgnoresCase();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var relative = Outcome(scope, "DOCS/README.TXT");
        var absolute = Outcome(scope, tree.R("docs/Readme.txt").ToUpperInvariant());
        var outside = Outcome(scope, tree.O("F.TXT"));

        // Assert
        Assert.Equal(ignoresCase ? "read:inside" : "refused:NotFound", relative);
        if (ignoresCase)
        {
            Assert.Equal("read:inside", absolute);
        }
        else
        {
            Assert.StartsWith("refused:", absolute, StringComparison.Ordinal);
        }

        Assert.StartsWith("refused:", outside, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates on Windows, where the operating system strips trailing dots and spaces from a name, that such a
    ///     spelling of a file or of the parent folder never reads anything outside the root: it is refused or it opens the
    ///     file under the root.
    /// </summary>
    /// <param name="mode">The contained link mode.</param>
    [Theory]
    [InlineData(LinkMode.Within)]
    [InlineData(LinkMode.Block)]
    public void ScopeResolution_TryOpen_TrailingDotsAndSpaces_Windows_NeverReadOutside(LinkMode mode)
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows strips trailing dots and spaces");
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("docs/g.txt");
        using var scope = tree.OpenScope(mode);
        var references = new[]
        {
            "f.txt.", "f.txt ", "f.txt. .", "f.txt...", "docs./g.txt", "docs /g.txt", ".. /outside/f.txt", "../outside./f.txt",
            "docs/.. /../outside/f.txt", "docs/.../g.txt",
        };

        // Act / Assert
        foreach (var reference in references)
        {
            var opened = scope.TryOpen(reference, ContentLocation.Root, out var resource, out var decision);
            if (opened)
            {
                using (resource)
                {
                    Assert.StartsWith(tree.Root + Path.DirectorySeparatorChar, resource!.Identity, StringComparison.OrdinalIgnoreCase);
                    using var reader = new StreamReader(resource.Stream);
                    Assert.NotEqual(TestTree.Secret, reader.ReadToEnd());
                }
            }
            else
            {
                Assert.NotEqual(PathFault.None, decision.Fault);
            }
        }
    }

    /// <summary>
    ///     Validates on Linux and macOS, where a trailing dot or space is an ordinary part of a name, that such a name is
    ///     its own file and never another one.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_TrailingDotsAndSpaces_LinuxAndMacOS_AreOrdinaryNames()
    {
        // Arrange
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows strips trailing dots and spaces");
        using var tree = new TestTree();
        tree.Write("f.txt", "plain");
        tree.Write("f.txt.", "dot");
        tree.Write("f.txt ", "space");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var plain = Outcome(scope, "f.txt");
        var dot = Outcome(scope, "f.txt.");
        var space = Outcome(scope, "f.txt ");
        var missing = Outcome(scope, "f.txt..");

        // Assert
        Assert.Equal("read:plain", plain);
        Assert.Equal("read:dot", dot);
        Assert.Equal("read:space", space);
        Assert.Equal("refused:NotFound", missing);
    }

    /// <summary>
    ///     Validates on a Windows volume that generates short names that a real 8.3 alias of a folder is refused with
    ///     ShortName in the block mode, and in the within mode is refused or opens the file under the root.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_RealShortNameAlias_Windows_RefusedOrUnderTheRoot()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short names are a Windows feature");
        using var tree = new TestTree();
        tree.Write("LongFolderName/f.txt");
        Assert.SkipUnless(Directory.Exists(tree.R("LONGFO~1")), "short-name generation is disabled on this volume");
        using var block = tree.OpenScope(LinkMode.Block);
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var blocked = Outcome(block, @"LONGFO~1\f.txt");
        var contained = Outcome(within, @"LONGFO~1\f.txt");
        var uri = Outcome(block, new Uri(tree.R(@"LONGFO~1\f.txt")).AbsoluteUri);

        // Assert
        Assert.Equal("refused:ShortName", blocked);
        Assert.Contains(contained, new[] { "read:INSIDE", "refused:ShortName" });
        Assert.Equal("refused:ShortName", uri);
    }

    /// <summary>
    ///     Validates on Linux and macOS, where a name of the short-name shape is an ordinary name, that it never opens
    ///     anything but an entry of that exact name under the root.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_ShortNameShape_LinuxAndMacOS_NeverAnAliasOutsideTheRoot()
    {
        // Arrange
        Assert.SkipWhen(OperatingSystem.IsWindows(), "short names are a Windows feature");
        using var tree = new TestTree();
        tree.Write("LongFolderName/f.txt");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var outcome = Outcome(scope, "LONGFO~1/f.txt");

        // Assert: nothing has that name, so the alias is a miss (or a refusal of the form), never the long folder's file
        Assert.NotEqual("read:INSIDE", outcome);
        Assert.StartsWith("refused:", outcome, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates for every hook point of a resolution that a final name or a parent folder swapped for a link to the
    ///     outside, and a hard-linked name removed, is refused or opens the original, never the outside, and that no handle
    ///     leaks (deterministic race injection through the primitives, on every platform).
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_SwapAtEachHook_RefusedOrOriginalAndNoLeak()
    {
        foreach (var hook in Hooks("dir", "f.txt", "hl.txt"))
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // The final name becomes a link to the outside
                using (var tree = new TestTree())
                {
                    tree.Write("f.txt");
                    AssertSwapIsSafe(tree, mode, hook, "f.txt", () =>
                    {
                        File.Delete(tree.R("f.txt"));
                        tree.FolderLink("f.txt", tree.Outside);
                    });
                }

                // The parent folder becomes a link to the outside
                using (var tree = new TestTree())
                {
                    tree.Write("dir/f.txt");
                    AssertSwapIsSafe(tree, mode, hook, "dir/f.txt", () =>
                    {
                        Directory.Move(tree.R("dir"), tree.R("dir.hold"));
                        tree.FolderLink("dir", tree.Outside);
                    });
                }

                // A hard link to an outside file loses its inside name
                using (var tree = new TestTree())
                {
                    tree.HardLink("hl.txt", tree.O("secret.txt"));
                    AssertSwapIsSafe(tree, mode, hook, "hl.txt", () => File.Delete(tree.R("hl.txt")), refusalOnly: true);
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker who keeps swapping a folder with a link to the outside, or keeps creating and
    ///     removing a hard link to an outside file, never makes a contained resolution read the outside (real race, on every
    ///     platform).
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_ConcurrentSwapAndHardLinkFlip_NeverReadsOutside()
    {
        foreach (var (name, build, reference) in new (string, Func<TestTree, Swapper>, string)[]
        {
            ("folder swap", RaceHarness.FolderSwapper, "swap/f.txt"),
            ("hard-link flip", RaceHarness.HardLinkFlipper, "hl.txt"),
        })
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                var before = tree.OutsideSnapshot();
                var outcomes = new OutcomeCounts();
                using (var attacker = build(tree))
                using (var scope = tree.OpenScope(mode))
                {
                    // Act
                    attacker.Start();
                    for (var i = 0; i < RaceHarness.Iterations; i++)
                    {
                        try
                        {
                            outcomes.Add(Outcome(scope, reference));
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            outcomes.Add("error:" + ex.GetType().Name);
                        }
                    }

                    attacker.Stop();
                    TestContext.Current.TestOutputHelper?.WriteLine($"{name} {mode}: {outcomes} {attacker}");
                }

                // Assert
                Assert.Equal(0, outcomes.Get("read:" + TestTree.Secret));
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates on Windows that a folder toggled between a plain folder and a junction to the outside, and a junction
    ///     whose target flips between inside and outside, never make a contained resolution read the outside (real race).
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_JunctionToggle_Windows_NeverReadsOutside()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only (junctions)");
        foreach (var build in new Func<TestTree, Swapper>[] { RaceHarness.JunctionToggler, RaceHarness.JunctionTargetFlipper })
        {
            // Arrange: the attacker builds root/swap itself
            using var tree = new TestTree();
            var before = tree.OutsideSnapshot();
            var outcomes = new OutcomeCounts();
            using (var attacker = build(tree))
            using (var scope = tree.OpenScope(LinkMode.Within))
            {
                // Act
                attacker.Start();
                for (var i = 0; i < RaceHarness.Iterations; i++)
                {
                    try
                    {
                        outcomes.Add(Outcome(scope, "swap/f.txt"));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        outcomes.Add("error:" + ex.GetType().Name);
                    }
                }

                attacker.Stop();
                TestContext.Current.TestOutputHelper?.WriteLine($"{outcomes} {attacker}");
            }

            // Assert
            Assert.Equal(0, outcomes.Get("read:" + TestTree.Secret));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Resolves a reference from the root and returns its text, or the refusal fault.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="reference">The reference as written.</param>
    /// <returns>"read:{text}" when opened, otherwise "refused:{fault}".</returns>
    private static string Outcome(Scope scope, string reference)
    {
        if (!scope.TryOpen(reference, ContentLocation.Root, out var resource, out var decision))
        {
            return "refused:" + decision.Fault;
        }

        using (resource)
        using (var reader = new StreamReader(resource.Stream))
        {
            return "read:" + reader.ReadToEnd();
        }
    }

    /// <summary>
    ///     Validates that a scope whose root is one file resolves only the reference that names that file (relative to the
    ///     base folder or a referrer, or absolute), and refuses a sibling reference as outside the roots.
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_FileRoot_ResolvesOnlyThatReference()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.txt", "ROOT-FILE");
        tree.Write("docs/b.txt", "CANARY");
        using var scope = tree.OpenScopeRoots(LinkMode.Block, ["docs/a.txt"]);

        // Act
        var exact = scope.TryOpen("docs/a.txt", ContentLocation.Root, out var resource, out var exactDecision);
        var relative = scope.TryOpen("a.txt", ContentLocation.Parse("docs/doc.md"), out var viaReferrer, out _);
        var sibling = scope.TryOpen("b.txt", ContentLocation.Parse("docs/doc.md"), out var none, out var siblingDecision);
        var prefix = scope.TryOpen("docs/a.txt.bak", ContentLocation.Root, out var prefixNone, out var prefixDecision);

        // Assert
        Assert.True(exact);
        Assert.True(relative);
        using (resource)
        using (viaReferrer)
        {
            using var reader = new StreamReader(resource!.Stream, Encoding.UTF8);
            Assert.Equal("ROOT-FILE", reader.ReadToEnd());
            Assert.True(exactDecision.IsAllowed);
            Assert.Equal(tree.R("docs/a.txt"), viaReferrer!.Identity);
        }

        Assert.False(sibling);
        Assert.Null(none);
        Assert.Equal(PathFault.OutsideRoots, siblingDecision.Fault);
        Assert.False(prefix);
        Assert.Null(prefixNone);
        Assert.Equal(PathFault.OutsideRoots, prefixDecision.Fault);
    }

    /// <summary>
    ///     Lists the points of a resolution where a swap is injected: the kernel resolve, the opening of each named child,
    ///     the facts, and the real path.
    /// </summary>
    /// <param name="names">The names that are opened as children.</param>
    /// <returns>The hook points.</returns>
    private static IEnumerable<(PrimitiveOperation Operation, string? Argument)> Hooks(params string[] names) =>
        new (PrimitiveOperation, string?)[] { (PrimitiveOperation.KernelResolve, null) }
            .Concat(names.Select<string, (PrimitiveOperation, string?)>(n => (PrimitiveOperation.OpenChild, n)))
            .Concat([(PrimitiveOperation.GetInfo, null), (PrimitiveOperation.GetRealPath, null)]);

    /// <summary>
    ///     Resolves a reference with a swap injected at one hook point and asserts that the outcome is a refusal or the
    ///     original content, that the outside is unchanged, and that no handle leaked.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="hook">The hook point.</param>
    /// <param name="reference">The reference to resolve.</param>
    /// <param name="swap">The swap.</param>
    /// <param name="refusalOnly">True when the only acceptable outcome is a refusal.</param>
    private static void AssertSwapIsSafe(TestTree tree, LinkMode mode, (PrimitiveOperation Operation, string? Argument) hook, string reference, Action swap, bool refusalOnly = false)
    {
        var before = tree.OutsideSnapshot();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.OpenScope(mode, primitives);

        // The hook is armed after the scope is created, so it fires inside the resolution only
        var fired = false;
        primitives.Before = (operation, argument) =>
        {
            if (!fired && operation == hook.Operation && (hook.Argument is null || hook.Argument == argument))
            {
                fired = true;
                try
                {
                    swap();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Pinned by a handle the walk holds (Windows): the resolution then completes on the original entry
                }
            }
        };

        var outcome = Outcome(scope, reference);
        var label = $"{mode} at {hook.Operation}({hook.Argument}) for {reference}: {outcome}";
        if (refusalOnly)
        {
            Assert.StartsWith("refused:", outcome, StringComparison.Ordinal);
        }
        else
        {
            Assert.True(
                outcome is "read:INSIDE" or "refused:OutsideRoots" or "refused:LinkRefused" or "refused:NotFound" or "refused:Changed",
                label);
        }

        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
    }
}
