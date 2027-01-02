using System.Text;

namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Subsystem tests of the Resources subsystem: the location type, the classifier, the file-backed and in-memory
///     resolvers, and the decorators working together the way a host composes them.
/// </summary>
public class ResourcesSubsystemTests
{
    /// <summary>
    ///     Validates that a document held only in memory reads the files it references through an overlay over a contained
    ///     scope, and that the references inside what it reads resolve against the location where that was found, whether
    ///     it came from memory or from disk.
    /// </summary>
    [Fact]
    public void ResourcesSubsystem_OverlayMemoryOverScope_NestedReferencesResolveFromWhereFound()
    {
        // Arrange: chart.svg is on disk and links ../data/values.csv; the document is only in memory
        using var tree = new TestTree();
        tree.Write("docs/img/chart.svg", "svg: ../../data/values.csv");
        tree.Write("data/values.csv", "disk-values");
        using var scope = tree.OpenScope(LinkMode.Within);
        var memory = new MemoryResources().Add("docs/doc.md", "see img/chart.svg").Add("data/values.csv", "unsaved-values");
        var resources = memory.Overlay(scope).Recording();
        var document = ContentLocation.Parse("docs/doc.md");

        // Act
        using var chart = resources.Open("img/chart.svg", document);
        var nested = resources.TryReadAllBytes("../../data/values.csv", chart.Location, 1024, out var values, out _);

        // Assert
        Assert.Equal("docs/img/chart.svg", chart.Location.Path);
        Assert.Equal(tree.R("docs/img/chart.svg"), chart.Identity);
        Assert.True(nested);
        Assert.Equal("unsaved-values", Encoding.UTF8.GetString(values!));
        Assert.Equal(["docs/img/chart.svg", "memory:data/values.csv"], resources.Accesses.Select(a => a.Identity!.Replace(tree.Root + Path.DirectorySeparatorChar, string.Empty, StringComparison.Ordinal).Replace('\\', '/')).ToList());
    }

    /// <summary>
    ///     Validates that two spellings of one file, through a link inside the roots, have one identity, so a host that
    ///     detects cycles and includes a file once by identity treats them as one.
    /// </summary>
    [Fact]
    public void ResourcesSubsystem_TwoSpellingsOfOneFile_OneIdentity()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("alias", tree.R("real"));
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        using var direct = scope.Open("real/f.txt");
        using var viaLink = scope.Open("alias/../alias/f.txt");
        using var dotted = scope.Open("./real//f.txt");

        // Assert
        Assert.Equal(direct.Identity, viaLink.Identity);
        Assert.Equal(direct.Identity, dotted.Identity);
        Assert.NotEqual(direct.Location, viaLink.Location);
        Assert.Equal(direct.Location, dotted.Location);
    }

    /// <summary>
    ///     Validates that the decorators compose in any order over a scope: limits, a host predicate, search folders, and
    ///     recording each apply to what the layer below opened, and none of them weakens the scope.
    /// </summary>
    [Fact]
    public void ResourcesSubsystem_DecoratorsOverScope_ComposeWithoutWeakeningTheScope()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/small.txt", "ok");
        tree.Write("shared/big.txt", new string('x', 50));
        tree.Write("shared/secret.key", "key");
        using var scope = tree.OpenScope(LinkMode.Block);
        var recording = scope
            .WithSearchFolders([ContentLocation.Parse("shared")])
            .Filter(info => info.Location.Extension == ".key" ? "keys are never read" : null)
            .WithLimits(new ResourceLimits(MaxBytes: 10, MaxCount: 5))
            .Recording();
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var small = recording.TryOpen("small.txt", referrer, out var smallResource, out _);
        var big = recording.TryOpen("big.txt", referrer, out _, out var bigDecision);
        var secret = recording.TryOpen("secret.key", referrer, out _, out var secretDecision);
        var outside = recording.TryOpen("../../outside/f.txt", referrer, out _, out var outsideDecision);
        var remote = recording.TryOpen("https://example.com/a.txt", referrer, out _, out var remoteDecision);

        // Assert
        Assert.True(small);
        smallResource!.Dispose();
        Assert.False(big);
        Assert.Equal(PathFault.TooLarge, bigDecision.Fault);
        Assert.False(secret);
        Assert.Equal(PathFault.Denied, secretDecision.Fault);
        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
        Assert.False(remote);
        Assert.Equal(PathFault.RemoteRefused, remoteDecision.Fault);
        Assert.Equal(5, recording.Accesses.Count);
    }

    /// <summary>
    ///     Validates that a custom host resolver composes with the standard ones and with the classifier: a resolver that
    ///     reuses the location type for referrer-relative resolution is layered under memory and limited like any other.
    /// </summary>
    [Fact]
    public void ResourcesSubsystem_HostResolver_ComposesWithTheStandardOnes()
    {
        // Arrange: a host resolver that serves one generated resource and refuses what the classifier refuses
        var host = new DelegateResolver(
            (string reference, ContentLocation referrer, out Resource? resource, out PathDecision decision) =>
            {
                resource = null;
                if (!referrer.TryResolve(reference, out var target, out decision))
                {
                    return false;
                }

                if (target.Path != "generated/report.txt")
                {
                    decision = new PathDecision(false, PathFault.NotFound, reference, "no such report", null);
                    return false;
                }

                resource = new Resource(new MemoryStream("report"u8.ToArray()), target, "host:report");
                return true;
            });
        var memory = new MemoryResources().Add("docs/a.txt", "a");
        var composed = memory.Overlay(host).WithLimits(new ResourceLimits(MaxCount: 2));
        var referrer = ContentLocation.Parse("generated/index.md");

        // Act
        var report = composed.TryReadAllBytes("report.txt", referrer, 100, out var bytes, out _);
        var remote = composed.TryOpen("https://x/y", referrer, out _, out var remoteDecision);
        var miss = composed.TryOpen("nothing.txt", referrer, out _, out var missDecision);

        // Assert
        Assert.True(report);
        Assert.Equal("report", Encoding.UTF8.GetString(bytes!));
        Assert.False(remote);
        Assert.Equal(PathFault.RemoteRefused, remoteDecision.Fault);
        Assert.False(miss);
        Assert.Equal(PathFault.NotFound, missDecision.Fault);
    }

    /// <summary>
    ///     Validates that an overlay of memory over a scope whose base folder is on another volume than its files reads a
    ///     rooted file through the scope (memory declines a rooted form), gives it a location that its own references
    ///     resolve against, and reads the nested reference from where the file was found, not from the base folder. Skipped,
    ///     with the reason, where the machine has no second volume.
    /// </summary>
    [Fact]
    public void ResourcesSubsystem_ScopeBaseOnAnotherVolume_OverlayReadsTheFileAndItsNestedReferences()
    {
        // Arrange: chart.svg links ../../data/values.csv; a wrong file of that name lies next to the base folder
        CrossVolume.Require();
        using var tree = new TestTree();
        tree.Write("docs/img/chart.svg", "svg: ../../data/values.csv");
        tree.Write("data/values.csv", "disk-values");
        var baseFolder = CrossVolume.CreateBaseFolder();
        try
        {
            Directory.CreateDirectory(Path.Join(baseFolder, "data"));
            File.WriteAllText(Path.Join(baseFolder, "data", "values.csv"), "WRONG");
            using var scope = tree.OpenScope(LinkMode.Within, baseDirectory: baseFolder);
            var resources = new MemoryResources().Add("unrelated.txt", "memory").Overlay(scope).Recording();

            // Act
            using var chart = resources.Open(tree.R("docs/img/chart.svg"));
            var nested = resources.TryReadAllBytes("../../data/values.csv", chart.Location, 1024, out var values, out var decision);

            // Assert
            Assert.Equal(tree.R("docs/img/chart.svg"), chart.Identity);
            Assert.Equal("chart.svg", chart.Location.Name);
            Assert.True(nested, decision.ToString());
            Assert.Equal("disk-values", Encoding.UTF8.GetString(values!));
            Assert.Equal([tree.R("docs/img/chart.svg"), tree.R("data/values.csv")], resources.Accesses.Select(a => a.Identity!));
        }
        finally
        {
            Directory.Delete(baseFolder, recursive: true);
        }
    }

    /// <summary>
    ///     Validates that an overlay, limits, a filter, recording, and a scope are safe to use from many threads at once and
    ///     return the right content with the right accounting.
    /// </summary>
    [Fact]
    public void ResourcesSubsystem_ConcurrentOverlayUse_ConsistentResults()
    {
        // Arrange
        using var tree = new TestTree();
        for (var i = 0; i < 6; i++)
        {
            tree.Write($"docs/d{i}.txt", $"disk-{i}");
        }

        using var scope = tree.OpenScope(LinkMode.Within);
        var memory = new MemoryResources().Add("docs/m0.txt", "mem-0").Add("docs/m1.txt", "mem-1");
        var recording = memory.Overlay(scope).Filter(_ => null).WithLimits(new ResourceLimits(MaxCount: 8)).Recording();
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        Parallel.For(0, 400, i =>
        {
            var (reference, expected) = i % 2 == 0 ? ($"m{i / 2 % 2}.txt", $"mem-{i / 2 % 2}") : ($"d{i % 6}.txt", $"disk-{i % 6}");
            if (!recording.TryReadAllBytes(reference, referrer, 100, out var bytes, out var decision))
            {
                failures.Add($"{reference}: {decision.Fault}");
            }
            else if (Encoding.UTF8.GetString(bytes) != expected)
            {
                failures.Add($"{reference}: wrong content");
            }
        });

        // Assert
        Assert.Empty(failures);
        Assert.Equal(400, recording.Accesses.Count);
        Assert.Equal(400, recording.Accesses.Count(a => a.Decision.IsAllowed));
    }

    /// <summary>
    ///     Validates that the fault values added for the resolver are appended after the last shipped value and keep their
    ///     numbers, so an existing consumer that stores or compares fault numbers is not affected.
    /// </summary>
    [Fact]
    public void ResourcesSubsystem_PathFault_NewValuesAreAppendedAfterTheShippedOnes()
    {
        // Arrange / Act / Assert
        Assert.Equal(27, (int)PathFault.NotEmpty);
        Assert.Equal(28, (int)PathFault.RemoteRefused);
        Assert.Equal(29, (int)PathFault.TooLarge);
        Assert.Equal(30, (int)PathFault.TooMany);
        Assert.Equal(31, (int)PathFault.Hidden);
        Assert.Equal(32, Enum.GetValues<PathFault>().Length);
    }
}
