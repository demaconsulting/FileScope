using System.Text;

namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Unit tests of the ScopeResolution unit for a base folder on another volume than the file: the resolver reads what
///     <see cref="Scope.TryOpenRead"/> reads, decides by the roots and links exactly as for a file on its own volume, and
///     gives a location that the callers of a resolver can use. On Windows the second volume is a drive letter mapped with
///     <c>subst</c>; on Linux it is a second mount (<c>/dev/shm</c>), where the location is relative to the base folder and
///     these tests guard that the entry points agree. A machine with neither skips, with the reason.
/// </summary>
public class ScopeResolutionVolumeTests
{
    /// <summary>The link modes under test.</summary>
    public static readonly TheoryData<LinkMode> Modes = new() { LinkMode.Follow, LinkMode.Within, LinkMode.Block };

    /// <summary>
    ///     The directions under test: the base on the other volume everywhere, and the file on the other volume where a
    ///     path can be spelled on a second volume (Windows drive letters), so no platform gets a case it can only skip.
    /// </summary>
    public static readonly TheoryData<Direction> Directions = OperatingSystem.IsWindows()
        ? new() { Direction.BaseElsewhere, Direction.FileElsewhere }
        : new() { Direction.BaseElsewhere };

    /// <summary>Every link mode in every direction under test.</summary>
    public static readonly TheoryData<LinkMode, Direction> ModesAndDirections = Combine(Directions);

    /// <summary>The contained link modes in every direction under test.</summary>
    public static readonly TheoryData<LinkMode, Direction> ContainedAndDirections = Combine(Directions, contained: true);

    /// <summary>
    ///     Which of the two volumes holds the base folder of the scope.
    /// </summary>
    public enum Direction
    {
        /// <summary>The base folder is on the second volume and the files are named on the first.</summary>
        BaseElsewhere,

        /// <summary>The base folder is on the first volume and the files are named on the second.</summary>
        FileElsewhere,
    }

    /// <summary>
    ///     Validates the follow mode: a rooted file on another volume than the base folder is read by the resolver as
    ///     <see cref="Scope.TryOpenRead"/> reads it, with the real path as its identity, in both directions.
    /// </summary>
    /// <param name="direction">The direction.</param>
    [Theory]
    [MemberData(nameof(Directions))]
    public void ScopeResolution_TryOpen_OtherVolumeFollow_ReadsAsTryOpenReadDoes(Direction direction)
    {
        // Arrange
        using var world = new World(direction);
        world.Tree.Write("docs/build.log", "the log");
        using var scope = world.Open(LinkMode.Follow);
        var path = world.Named(world.Tree.R("docs/build.log"));

        // Act
        var opened = scope.TryOpen(path, ContentLocation.Root, out var resource, out var decision);
        var viaStream = scope.StreamOutcome(path);

        // Assert
        Assert.True(opened, decision.ToString());
        using (resource)
        {
            Assert.Equal(PathFault.None, decision.Fault);
            Assert.Equal(world.Tree.R("docs/build.log"), resource!.Identity);
            Assert.Equal(7, resource.Length);
            using var reader = new StreamReader(resource.Stream, Encoding.UTF8);
            Assert.Equal("the log", reader.ReadToEnd());
            Assert.Equal("read:the log", viaStream);
        }
    }

    /// <summary>
    ///     Validates what the resolver returns as the location of a file on another volume: on Windows the anchored path as
    ///     the caller wrote it (with '/' separators and the drive), never a link target and never the root; elsewhere the
    ///     path relative to the base folder. Either way the location is a usable referrer, has the name of the file, and is
    ///     not shown as the real path.
    /// </summary>
    /// <param name="direction">The direction.</param>
    [Theory]
    [MemberData(nameof(Directions))]
    public void ScopeResolution_TryOpen_OtherVolume_LocationIsTheAnchoredPathOnWindows(Direction direction)
    {
        // Arrange: the file is named through a link, so the location must stay the path as written
        using var world = new World(direction);
        world.Tree.Write("real/pic.png", "PNG");
        world.Tree.FolderLink("alias", world.Tree.R("real"));
        using var scope = world.Open(LinkMode.Follow);
        var written = world.Named(world.Tree.R("alias/pic.png"));

        // Act
        var opened = scope.TryOpen(written, ContentLocation.Parse("ignored/doc.md"), out var resource, out _);

        // Assert
        Assert.True(opened);
        using (resource)
        {
            var location = resource!.Location;
            Assert.Equal(world.Tree.R("real/pic.png"), resource.Identity);
            Assert.Equal("pic.png", location.Name);
            Assert.Equal(".png", location.Extension);
            Assert.False(location.IsRoot);
            Assert.Equal(OperatingSystem.IsWindows(), location.IsAnchored);
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(written.Replace('\\', '/'), location.Path);
                Assert.DoesNotContain("/real/", location.Path, StringComparison.Ordinal);
                Assert.False(ContentLocation.TryParse(location.Path, out _, out var refusal));
                Assert.Equal(PathFault.Rooted, refusal.Fault);
            }
            else
            {
                Assert.True(location.IsEscaping);
            }
        }
    }

    /// <summary>
    ///     Validates that a reference made by a file on another volume resolves next to it: the resolver reads the sibling
    ///     and the file of the parent folder by the anchored location of the referrer, and gives the same kind of location
    ///     back, so a nested reference chain stays on the file's own folders.
    /// </summary>
    /// <param name="direction">The direction.</param>
    [Theory]
    [MemberData(nameof(Directions))]
    public void ScopeResolution_TryOpen_OtherVolume_NestedReferencesResolveNextToTheFile(Direction direction)
    {
        // Arrange: docs/sub/a.md refers to b.txt beside it and to ../c.txt above it
        using var world = new World(direction);
        world.Tree.Write("docs/sub/a.md", "A");
        world.Tree.Write("docs/sub/b.txt", "B");
        world.Tree.Write("docs/c.txt", "C");
        world.Tree.Write("b.txt", "WRONG: the file of the base folder");
        using var scope = world.Open(LinkMode.Follow);
        Assert.True(scope.TryOpen(world.Named(world.Tree.R("docs/sub/a.md")), ContentLocation.Root, out var document, out _));
        using var owner = document;

        // Act
        var beside = scope.TryOpen("b.txt", document.Location, out var besideResource, out var besideDecision);
        var above = scope.TryOpen("../c.txt", document.Location, out var aboveResource, out var aboveDecision);

        // Assert
        Assert.True(beside, besideDecision.ToString());
        Assert.True(above, aboveDecision.ToString());
        using (besideResource)
        using (aboveResource)
        {
            Assert.Equal(world.Tree.R("docs/sub/b.txt"), besideResource!.Identity);
            Assert.Equal(world.Tree.R("docs/c.txt"), aboveResource!.Identity);
            Assert.Equal("b.txt", besideResource.Location.Name);
            Assert.Equal("c.txt", aboveResource.Location.Name);
            Assert.Equal(OperatingSystem.IsWindows(), besideResource.Location.IsAnchored);
            Assert.Equal(besideResource.Location.Folder, document.Location.Folder);
        }
    }

    /// <summary>
    ///     Validates that a '..' from a file on another drive stops at the drive root, as it does on the disk: it never
    ///     turns into a path of the base folder or of another volume, and a miss there is a miss (Windows).
    /// </summary>
    [Fact]
    public void ScopeResolution_TryOpen_OtherVolume_ParentSegmentsStopAtTheDriveRoot()
    {
        // Arrange
        CrossVolume.Require();
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only a drive has a root that a location is anchored at");
        using var world = new World(Direction.BaseElsewhere);
        world.Tree.Write("a.txt", "A");
        using var scope = world.Open(LinkMode.Follow);
        Assert.True(scope.TryOpen(world.Named(world.Tree.R("a.txt")), ContentLocation.Root, out var document, out _));
        using var owner = document;
        var far = string.Concat(Enumerable.Repeat("../", 80)) + "nothing-here.txt";

        // Act
        var opened = scope.TryOpen(far, document.Location, out var resource, out var decision);
        var anchored = ContentLocation.TryAnchor(world.Named(world.Tree.R("a.txt")), out var location);

        // Assert
        Assert.False(opened);
        Assert.Null(resource);
        Assert.Equal(PathFault.NotFound, decision.Fault);
        Assert.True(anchored);
        Assert.True(location.TryResolve(far, out var target, out _));
        Assert.Equal(location.Path[..3] + "nothing-here.txt", target.Path);
    }

    /// <summary>
    ///     Validates that a file on another volume is allowed in the within and block modes when it lies under a root, by
    ///     identity, and that the resolver and <see cref="Scope.TryOpenRead"/> agree, in both directions.
    /// </summary>
    /// <param name="mode">The link mode: within or block.</param>
    /// <param name="direction">The direction.</param>
    [Theory]
    [MemberData(nameof(ContainedAndDirections))]
    public void ScopeResolution_TryOpen_OtherVolumeUnderARoot_Allowed(LinkMode mode, Direction direction)
    {
        // Arrange
        using var world = new World(direction);
        world.Tree.Write("docs/a.txt", "inside");
        using var scope = world.Open(mode);
        var path = world.Named(world.Tree.R("docs/a.txt"));

        // Act
        var viaResolver = scope.ResolverOutcome(path);
        var viaStream = scope.StreamOutcome(path);
        var viaText = scope.Outcome(path);

        // Assert
        Assert.Equal("read:inside", viaResolver);
        Assert.Equal(viaResolver, viaStream);
        Assert.Equal(viaResolver, viaText);
    }

    /// <summary>
    ///     Validates that a file on another volume that lies under no root is refused with OutsideRoots (never with
    ///     Unsupported) in the within and block modes, allowed in the follow mode, and that both entry points agree.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="direction">The direction.</param>
    [Theory]
    [MemberData(nameof(ModesAndDirections))]
    public void ScopeResolution_TryOpen_OtherVolumeOutsideTheRoots_OutsideRootsNeverUnsupported(LinkMode mode, Direction direction)
    {
        // Arrange
        using var world = new World(direction);
        using var scope = world.Open(mode);
        var path = world.Named(world.Tree.O("f.txt"));
        var expected = mode == LinkMode.Follow ? "read:" + TestTree.Secret : "refused:" + PathFault.OutsideRoots;

        // Act
        var viaResolver = scope.ResolverOutcome(path);
        var viaStream = scope.StreamOutcome(path);

        // Assert
        Assert.Equal(expected, viaResolver);
        Assert.Equal(expected, viaStream);
    }

    /// <summary>
    ///     Validates the decision by identity on Windows, where one folder has a name on each drive: a root named on the
    ///     second drive contains the file named on the first and on the second, and a file outside it is outside under
    ///     either name, whatever drive the base folder is on. (A root named on the first drive and a file named through
    ///     the second is left out: a drive that shows a folder rather than a whole volume is refused there by the scope,
    ///     as by <see cref="Scope.TryOpenRead"/>, which is a known limit of the mapped drive and not of a volume.)
    /// </summary>
    /// <param name="mode">The link mode: within or block.</param>
    [Theory]
    [InlineData(LinkMode.Within)]
    [InlineData(LinkMode.Block)]
    public void ScopeResolution_TryOpen_RootAndFileSpelledOnDifferentDrives_DecidedByIdentity(LinkMode mode)
    {
        // Arrange: the root is named on the second drive; the base folder is on the first
        CrossVolume.RequireSpelling();
        using var tree = new TestTree();
        tree.Write("docs/a.txt", "inside");
        using var scope = tree.OpenScopeRoots(mode, [CrossVolume.Spell(tree.Root)], baseDirectory: tree.Root);

        // Act: the inside file by both names, the outside file by both names, each by both entry points
        var files = new[]
        {
            tree.R("docs/a.txt"), CrossVolume.Spell(tree.R("docs/a.txt")),
            tree.O("f.txt"), CrossVolume.Spell(tree.O("f.txt")),
        };
        var outcomes = files.Select(scope.ResolverOutcome).ToList();
        var viaStream = files.Select(scope.StreamOutcome).ToList();

        // Assert
        Assert.Equal(["read:inside", "read:inside", "refused:OutsideRoots", "refused:OutsideRoots"], outcomes);
        Assert.Equal(outcomes, viaStream);
    }

    /// <summary>
    ///     Validates a link on the way to a file on another volume: a link to the outside is followed in the follow mode,
    ///     refused with OutsideRoots in the within mode and with LinkRefused in the block mode, and a link that stays under
    ///     the root is followed in the within mode and refused in the block mode; both entry points agree.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="direction">The direction.</param>
    [Theory]
    [MemberData(nameof(ModesAndDirections))]
    public void ScopeResolution_TryOpen_OtherVolumeThroughALink_FollowedOrRefusedAsOnOneVolume(LinkMode mode, Direction direction)
    {
        // Arrange
        using var world = new World(direction);
        world.Tree.FolderLink("escape", world.Tree.Outside);
        world.Tree.Write("real/f.txt", "real");
        world.Tree.FolderLink("alias", world.Tree.R("real"));
        using var scope = world.Open(mode);
        var toOutside = world.Named(world.Tree.R("escape/f.txt"));
        var toInside = world.Named(world.Tree.R("alias/f.txt"));

        // Act
        var outside = new[] { scope.ResolverOutcome(toOutside), scope.StreamOutcome(toOutside) };
        var inside = new[] { scope.ResolverOutcome(toInside), scope.StreamOutcome(toInside) };

        // Assert
        var expectedOutside = mode switch
        {
            LinkMode.Follow => "read:" + TestTree.Secret,
            LinkMode.Within => "refused:" + PathFault.OutsideRoots,
            _ => "refused:" + PathFault.LinkRefused,
        };
        var expectedInside = mode == LinkMode.Block ? "refused:" + PathFault.LinkRefused : "read:real";
        Assert.All(outside, o => Assert.Equal(expectedOutside, o));
        Assert.All(inside, o => Assert.Equal(expectedInside, o));
    }

    /// <summary>
    ///     Validates that a mount inside a root is a crossing on another volume as on the first: refused with
    ///     MountCrossing in the within and block modes, read in the follow mode, by both entry points (a mount is injected
    ///     at a folder of the root, as the matrix does).
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public void ScopeResolution_TryOpen_OtherVolumeMountInsideARoot_MountCrossingWhereTheRulesSay(LinkMode mode)
    {
        // Arrange
        CrossVolume.Require();
        Assert.SkipWhen(FileSystemPrimitives.ForCurrentPlatform() is ManagedPrimitives, "a mount needs the native primitives");
        using var tree = new TestTree();
        tree.Write("bind/f.txt", "mounted");
        var baseFolder = CrossVolume.CreateBaseFolder();
        try
        {
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform()) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("bind")) };
            using var scope = tree.OpenScope(mode, primitives, baseDirectory: baseFolder);
            var path = tree.R("bind/f.txt");

            // Act
            var viaResolver = scope.ResolverOutcome(path);
            var viaStream = scope.StreamOutcome(path);

            // Assert
            var expected = mode == LinkMode.Follow ? "read:mounted" : "refused:" + PathFault.MountCrossing;
            Assert.Equal(expected, viaResolver);
            Assert.Equal(expected, viaStream);
        }
        finally
        {
            Directory.Delete(baseFolder, recursive: true);
        }
    }

    /// <summary>
    ///     Validates that a reference made by a file on another volume is decided by the roots as on one volume: the sibling
    ///     under the root is read and a reference out of the root is refused with OutsideRoots (Windows, where the
    ///     referrer is anchored).
    /// </summary>
    /// <param name="mode">The link mode: within or block.</param>
    [Theory]
    [InlineData(LinkMode.Within)]
    [InlineData(LinkMode.Block)]
    public void ScopeResolution_TryOpen_OtherVolumeNestedReference_DecidedByTheRoots(LinkMode mode)
    {
        // Arrange: the scope allows docs only
        CrossVolume.Require();
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only an anchored referrer reaches another volume by a nested reference");
        using var tree = new TestTree();
        tree.Write("docs/a.md", "A");
        tree.Write("docs/b.txt", "B");
        tree.Write("other/c.txt", "C");
        var baseFolder = CrossVolume.CreateBaseFolder();
        try
        {
            using var scope = tree.OpenScopeRoots(mode, [tree.R("docs")], baseDirectory: baseFolder);
            Assert.True(scope.TryOpen(tree.R("docs/a.md"), ContentLocation.Root, out var document, out _));
            using var owner = document;

            // Act
            var beside = scope.TryOpen("b.txt", document.Location, out var besideResource, out var besideDecision);
            var out1 = scope.TryOpen("../other/c.txt", document.Location, out var outResource, out var outDecision);

            // Assert
            Assert.True(beside, besideDecision.ToString());
            besideResource!.Dispose();
            Assert.False(out1);
            Assert.Null(outResource);
            Assert.Equal(PathFault.OutsideRoots, outDecision.Fault);
        }
        finally
        {
            Directory.Delete(baseFolder, recursive: true);
        }
    }

    /// <summary>
    ///     Combines the directions with the link modes.
    /// </summary>
    /// <param name="directions">The directions.</param>
    /// <param name="contained">True to leave out the follow mode.</param>
    /// <returns>Every pair.</returns>
    private static TheoryData<LinkMode, Direction> Combine(TheoryData<Direction> directions, bool contained = false)
    {
        var data = new TheoryData<LinkMode, Direction>();
        foreach (var direction in directions.Select(row => row.Data))
        {
            foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block }.Where(m => !contained || m != LinkMode.Follow))
            {
                data.Add(mode, direction);
            }
        }

        return data;
    }

    /// <summary>
    ///     The fixture of a test: a tree on the first volume, a scope whose base folder is on the second volume (or the
    ///     scope's base is the tree and the files are named on the second volume), and the naming of a file in either case.
    /// </summary>
    private sealed class World : IDisposable
    {
        /// <summary>The direction of the test.</summary>
        private readonly Direction _direction;

        /// <summary>The base folder on the second volume for the base-elsewhere direction, or null.</summary>
        private readonly string? _elsewhere;

        /// <summary>
        ///     Initializes a new instance of the <see cref="World"/> class, or skips the test when the machine has no
        ///     second volume for the direction.
        /// </summary>
        /// <param name="direction">The direction.</param>
        public World(Direction direction)
        {
            _direction = direction;
            if (direction == Direction.FileElsewhere)
            {
                CrossVolume.RequireSpelling();
            }
            else
            {
                CrossVolume.Require();
            }

            Tree = new TestTree();
            _elsewhere = direction == Direction.BaseElsewhere ? CrossVolume.CreateBaseFolder() : null;
        }

        /// <summary>Gets the tree, which is on the first volume.</summary>
        public TestTree Tree { get; }

        /// <summary>
        ///     Opens a scope in a link mode: the follow mode has no roots; a contained mode has the tree's root as its one
        ///     root, named on the same volume as the files are named (as a host names the roots and the files of one volume).
        /// </summary>
        /// <param name="mode">The link mode.</param>
        /// <returns>The scope; dispose it before the world.</returns>
        public Scope Open(LinkMode mode) => mode == LinkMode.Follow
            ? Tree.OpenScope(mode, baseDirectory: _elsewhere ?? Tree.Root)
            : Tree.OpenScopeRoots(mode, [Named(Tree.Root)], baseDirectory: _elsewhere ?? Tree.Root);

        /// <summary>
        ///     Names a file of the tree the way a reference names it in this direction: as it is, or on the second volume.
        /// </summary>
        /// <param name="realPath">The real path of the file.</param>
        /// <returns>The path to pass to the scope.</returns>
        public string Named(string realPath) => _direction == Direction.FileElsewhere ? CrossVolume.Spell(realPath) : realPath;

        /// <inheritdoc/>
        public void Dispose()
        {
            Tree.Dispose();
            if (_elsewhere is not null && Directory.Exists(_elsewhere))
            {
                Directory.Delete(_elsewhere, recursive: true);
            }
        }
    }
}
