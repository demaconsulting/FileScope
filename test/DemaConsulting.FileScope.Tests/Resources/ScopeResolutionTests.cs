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
        var scope = tree.OpenScope(LinkMode.Within);
        IResourceResolver resolver = scope;
        Assert.True(resolver.TryOpen("a.txt", ContentLocation.Root, out var resource, out _));
        resource.Dispose();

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
}
