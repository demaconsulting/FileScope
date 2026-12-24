using System.Text;

namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Unit tests of the ResourceResolverExtensions unit: the convenience forms and the overlay, limit, recording, filter,
///     search-folder, and cancellation decorators, over memory, over scopes, and over host resolvers.
/// </summary>
public class ResourceResolverExtensionsTests
{
    /// <summary>
    ///     Validates that the overlay answers from the top layer first and falls through to the layer below for what the top
    ///     layer does not have, including a scope that is confined.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Overlay_MemoryOverScope_TopWinsAndBelowSupplies()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/data.csv", "disk");
        tree.Write("docs/only-disk.csv", "disk-only");
        using var scope = tree.OpenScope(LinkMode.Within);
        var memory = new MemoryResources().Add("docs/data.csv", "memory").Add("docs/doc.md", "unsaved");
        var layered = memory.Overlay(scope);
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var top = layered.TryReadAllBytes("data.csv", referrer, 100, out var topBytes, out _);
        var below = layered.TryReadAllBytes("only-disk.csv", referrer, 100, out var belowBytes, out _);
        var unsaved = layered.TryOpen("doc.md", referrer, out var document, out _);
        document?.Dispose();

        // Assert
        Assert.True(top && below && unsaved);
        Assert.Equal("memory", Encoding.UTF8.GetString(topBytes!));
        Assert.Equal("disk-only", Encoding.UTF8.GetString(belowBytes!));
        Assert.Equal("memory:docs/doc.md", document!.Identity);
        Assert.False(layered.TryOpen("missing.csv", referrer, out _, out var miss));
        Assert.Equal(PathFault.NotFound, miss.Fault);
    }

    /// <summary>
    ///     Validates that an overlay does not weaken the scope below it: a path outside the roots is still refused, and
    ///     remote, network, device, and stream references are refused before either layer reads anything.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Overlay_DoesNotWeakenTheScope()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.txt");
        using var scope = tree.OpenScope(LinkMode.Within);
        var below = new DelegateResolver.OpenFunc(scope.TryOpen);
        var counting = new DelegateResolver(below);
        var layered = new MemoryResources().Add("docs/m.txt", "m").Overlay(counting);
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var outside = layered.TryOpen("../../outside/f.txt", referrer, out _, out var outsideDecision);
        var callsAfterOutside = counting.Calls;
        var refused = new[] { "https://x/y.csv", @"\\srv\s\y.csv", @"\\.\COM1", "a.txt:s", "a\u0001b" }
            .Select(reference => layered.TryOpen(reference, referrer, out _, out var decision) ? PathFault.None : decision.Fault)
            .ToList();

        // Assert
        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
        Assert.Equal(1, callsAfterOutside);
        Assert.Equal(
            [PathFault.RemoteRefused, PathFault.NetworkRefused, PathFault.DeviceNamespace, PathFault.AlternateStream, PathFault.InvalidName],
            refused);
        Assert.Equal(1, counting.Calls);
    }

    /// <summary>
    ///     Validates that a rooted reference and a reference above the root, which memory has no namespace for, fall through
    ///     to the scope that decides them: a trusted scope allows them, a contained scope refuses them.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Overlay_RootedAndEscaping_FallThroughToTheScope()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.txt");
        using var trusted = tree.OpenScope(LinkMode.Follow);
        using var contained = tree.OpenScope(LinkMode.Within);
        var memory = new MemoryResources().Add("docs/m.txt", "m");
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var trustedAbsolute = memory.Overlay(trusted).TryOpen(tree.R("docs/a.txt"), referrer, out var absolute, out _);
        var trustedParent = memory.Overlay(trusted).TryOpen("../../outside/f.txt", referrer, out var parent, out _);
        var containedAbsolute = memory.Overlay(contained).TryOpen(tree.O("f.txt"), referrer, out _, out var absoluteDecision);
        var containedParent = memory.Overlay(contained).TryOpen("../../outside/f.txt", referrer, out _, out var parentDecision);
        var containedInside = memory.Overlay(contained).TryOpen(tree.R("docs/a.txt"), referrer, out var inside, out _);

        // Assert
        Assert.True(trustedAbsolute && trustedParent && containedInside);
        absolute!.Dispose();
        parent!.Dispose();
        inside!.Dispose();
        Assert.False(containedAbsolute);
        Assert.Equal(PathFault.OutsideRoots, absoluteDecision.Fault);
        Assert.False(containedParent);
        Assert.Equal(PathFault.OutsideRoots, parentDecision.Fault);
    }

    /// <summary>
    ///     Validates that a Rooted or Escapes refusal of a resolver that owns those forms (a host policy, a scope) is final:
    ///     the layer below is never called, however the refusing resolver is wrapped or placed.
    /// </summary>
    /// <param name="fault">The refusal of the top resolver.</param>
    [Theory]
    [InlineData(PathFault.Rooted)]
    [InlineData(PathFault.Escapes)]
    public void ResourceResolverExtensions_Overlay_TopResolverRefusesRootedOrEscapes_IsFinalAndBelowNotCalled(PathFault fault)
    {
        // Arrange: every shape that a refusing resolver can take in an overlay, each with its own counted layer below
        var shapes = new (string Name, Func<IResourceResolver, IResourceResolver> Build)[]
        {
            ("direct", refusing => refusing),
            ("recording", refusing => refusing.Recording()),
            ("limits", refusing => refusing.WithLimits(new ResourceLimits())),
            ("filter", refusing => refusing.Filter(_ => null)),
            ("search folders", refusing => refusing.WithSearchFolders([ContentLocation.Parse("docs")])),
            ("cancellation", refusing => refusing.WithCancellation(CancellationToken.None)),
            ("beneath memory", refusing => new MemoryResources().Overlay(refusing)),
            ("memory and refusing, recorded", refusing => new MemoryResources().Overlay(refusing).Recording()),
        };

        foreach (var (name, build) in shapes)
        {
            var refusing = DelegateResolver.Refusing(fault);
            var below = DelegateResolver.Serving(() => new MemoryStream([1]));
            var layered = build(refusing).Overlay(below);

            // Act
            var opened = layered.TryOpen("/abs/a.txt", ContentLocation.Parse("docs/doc.md"), out var resource, out var decision);

            // Assert
            Assert.False(opened, name);
            Assert.Null(resource);
            Assert.Equal(fault, decision.Fault);
            Assert.Equal(0, below.Calls);
        }
    }

    /// <summary>
    ///     Validates that a refusing resolver in the middle of an overlay ends the search too: memory on top passes the form
    ///     on, the host resolver refuses it, and the scope at the bottom is not called.
    /// </summary>
    /// <param name="fault">The refusal of the middle resolver.</param>
    [Theory]
    [InlineData(PathFault.Rooted)]
    [InlineData(PathFault.Escapes)]
    public void ResourceResolverExtensions_Overlay_MiddleResolverRefuses_IsFinalAndBottomNotCalled(PathFault fault)
    {
        // Arrange
        var middle = DelegateResolver.Refusing(fault);
        var bottom = DelegateResolver.Serving(() => new MemoryStream([1]));
        var layered = new MemoryResources().Add("a.txt", "a").Overlay(middle).Overlay(bottom);

        // Act
        var opened = layered.TryOpen("/abs/a.txt", ContentLocation.Root, out _, out var decision);

        // Assert: memory is asked first and passes the form on; the middle resolver's refusal is final
        Assert.False(opened);
        Assert.Equal(fault, decision.Fault);
        Assert.Equal(1, middle.Calls);
        Assert.Equal(0, bottom.Calls);
    }

    /// <summary>
    ///     Validates that an overlay of resolvers that all own their forms is itself a refusing layer, so an outer overlay
    ///     cannot pass its Rooted refusal on, while an overlay of memory layers alone still passes it on.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Overlay_DeclarationOfAnOverlay_AllLayersMustDecline()
    {
        // Arrange
        var refusing = DelegateResolver.Refusing(PathFault.Rooted);
        var belowOfRefusing = DelegateResolver.Serving(() => new MemoryStream([1]));
        var belowOfMemory = DelegateResolver.Serving(() => new MemoryStream([1]));
        var mixed = new MemoryResources().Overlay(refusing).Recording();
        var memoryOnly = new MemoryResources().Overlay(new MemoryResources()).Recording();

        // Act
        var mixedOpened = mixed.Overlay(belowOfRefusing).TryOpen("/abs/a.txt", default, out _, out var mixedDecision);
        var memoryOpened = memoryOnly.Overlay(belowOfMemory).TryOpen("/abs/a.txt", default, out var served, out _);
        served?.Dispose();

        // Assert
        Assert.False(mixedOpened);
        Assert.Equal(PathFault.Rooted, mixedDecision.Fault);
        Assert.Equal(0, belowOfRefusing.Calls);
        Assert.True(memoryOpened);
        Assert.Equal(1, belowOfMemory.Calls);
    }

    /// <summary>
    ///     Validates that memory, alone or wrapped by any decorator, still passes an absolute path and a path above its root
    ///     to the scope below, which alone judges them: a trusted scope opens them, a contained scope refuses them with
    ///     OutsideRoots, and the scope is called exactly once for each.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Overlay_MemoryLayerOnTop_AbsoluteAndParentJudgedByTheLowerScope()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.txt");
        using var trusted = tree.OpenScope(LinkMode.Follow);
        using var contained = tree.OpenScope(LinkMode.Within);
        var shapes = new (string Name, Func<MemoryResources, IResourceResolver> Build)[]
        {
            ("memory", memory => memory),
            ("recording", memory => memory.Recording()),
            ("limits", memory => memory.WithLimits(new ResourceLimits())),
            ("filter", memory => memory.Filter(_ => null)),
            ("search folders", memory => memory.WithSearchFolders([ContentLocation.Parse("docs")])),
            ("cancellation", memory => memory.WithCancellation(CancellationToken.None)),
            ("memory overlay", memory => memory.Overlay(new MemoryResources())),
        };
        var referrer = ContentLocation.Parse("docs/doc.md");

        foreach (var (name, build) in shapes)
        {
            var trustedBelow = new DelegateResolver(trusted.TryOpen);
            var containedBelow = new DelegateResolver(contained.TryOpen);

            // Act
            var trustedAbsolute = build(new MemoryResources()).Overlay(trustedBelow).TryOpen(tree.R("docs/a.txt"), referrer, out var absolute, out _);
            var trustedParent = build(new MemoryResources()).Overlay(trustedBelow).TryOpen("../../outside/f.txt", referrer, out var parent, out _);
            var containedAbsolute = build(new MemoryResources()).Overlay(containedBelow).TryOpen(tree.O("f.txt"), referrer, out _, out var absoluteDecision);
            var containedParent = build(new MemoryResources()).Overlay(containedBelow).TryOpen("../../outside/f.txt", referrer, out _, out var parentDecision);

            // Assert
            Assert.True(trustedAbsolute && trustedParent, name);
            absolute!.Dispose();
            parent!.Dispose();
            Assert.Equal(2, trustedBelow.Calls);
            Assert.False(containedAbsolute || containedParent, name);
            Assert.Equal(PathFault.OutsideRoots, absoluteDecision.Fault);
            Assert.Equal(PathFault.OutsideRoots, parentDecision.Fault);
            Assert.Equal(2, containedBelow.Calls);
        }
    }

    /// <summary>
    ///     Validates that any other refusal in a layer is final: the layer below is not asked, so a denial can never be
    ///     bypassed through another layer.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Overlay_RefusalInTopLayer_IsFinal()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "a");
        var denied = memory.Filter(_ => "no");
        var below = new DelegateResolver(DelegateResolver.Serving(() => new MemoryStream([1])).TryOpen);
        var layered = denied.Overlay(below);

        // Act
        var opened = layered.TryOpen("a.txt", default, out _, out var decision);
        var missing = layered.TryOpen("b.txt", default, out var other, out _);

        // Assert: the denied file is final; the miss falls through
        Assert.False(opened);
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Equal(1, below.Calls);
        Assert.True(missing);
        other!.Dispose();
    }

    /// <summary>
    ///     Validates that a hidden entry masks the layers below and reads as NotFound, and that Remove uncovers the layer
    ///     below again; also when overlays are chained, so one overlay with several layers.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Overlay_Hidden_MasksEveryLayerBelowAndReadsAsNotFound()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/data.csv", "disk");
        using var scope = tree.OpenScope(LinkMode.Within);
        var top = new MemoryResources();
        var middle = new MemoryResources().Add("docs/data.csv", "middle");
        var layered = top.Overlay(middle).Overlay(scope);
        var nested = top.Overlay(middle.Overlay(scope));
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        top.Hide("docs/data.csv");
        var chained = layered.TryOpen("data.csv", referrer, out _, out var chainedDecision);
        var inner = nested.TryOpen("data.csv", referrer, out _, out var nestedDecision);
        top.Remove("docs/data.csv");
        var uncovered = layered.TryReadAllBytes("data.csv", referrer, 100, out var bytes, out _);

        // Assert
        Assert.False(chained);
        Assert.Equal(PathFault.NotFound, chainedDecision.Fault);
        Assert.False(inner);
        Assert.Equal(PathFault.NotFound, nestedDecision.Fault);
        Assert.True(uncovered);
        Assert.Equal("middle", Encoding.UTF8.GetString(bytes!));
    }

    /// <summary>
    ///     Validates the null checks of the combinators and conveniences.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_NullArguments_Throw()
    {
        // Arrange
        var memory = new MemoryResources();

        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => memory.Overlay(null!));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.Overlay(null!, memory));
        Assert.Throws<ArgumentNullException>(() => memory.WithLimits(null!));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.WithLimits(null!, new ResourceLimits()));
        Assert.Throws<ArgumentNullException>(() => memory.Filter(null!));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.Filter(null!, _ => null));
        Assert.Throws<ArgumentNullException>(() => memory.WithSearchFolders(null!));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.WithSearchFolders(null!, []));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.Recording(null!));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.WithCancellation(null!, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.TryOpen(null!, "a", out _, out _));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.Open(null!, "a"));
        Assert.Throws<ArgumentNullException>(() => ResourceResolverExtensions.TryReadAllBytes(null!, "a", default, 1, out _, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => memory.TryReadAllBytes("a", default, -1, out _, out _));
    }

    /// <summary>
    ///     Validates that the size limit refuses a resource of known length before any byte is read, and allows one at the
    ///     limit.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithLimits_KnownLength_TooLargeBeforeReading()
    {
        // Arrange
        var memory = new MemoryResources().Add("big.bin", new byte[10]).Add("ok.bin", new byte[5]);
        var limited = memory.WithLimits(new ResourceLimits(MaxBytes: 5));

        // Act
        var big = limited.TryOpen("big.bin", default, out var bigResource, out var bigDecision);
        var ok = limited.TryOpen("ok.bin", default, out var okResource, out _);

        // Assert
        Assert.False(big);
        Assert.Null(bigResource);
        Assert.Equal(PathFault.TooLarge, bigDecision.Fault);
        Assert.Contains("10", bigDecision.Hint);
        Assert.True(ok);
        okResource!.Dispose();
    }

    /// <summary>
    ///     Validates that a stream of unknown length is bounded: an endless stream is refused after at most the limit plus
    ///     one chunk is read and disposed, and a short one is served from memory with its length.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithLimits_UnknownLength_BoundedAndBuffered()
    {
        // Arrange
        var endless = new ProbeStream(null);
        var short1 = new ProbeStream("abc"u8.ToArray());
        var limits = new ResourceLimits(MaxBytes: 100);

        // Act
        var endlessResult = DelegateResolver.Serving(() => endless).WithLimits(limits).TryOpen("x", default, out var none, out var endlessDecision);
        var shortResult = DelegateResolver.Serving(() => short1).WithLimits(limits).TryOpen("x", default, out var served, out _);

        // Assert
        Assert.False(endlessResult);
        Assert.Null(none);
        Assert.Equal(PathFault.TooLarge, endlessDecision.Fault);
        Assert.True(endless.Disposed);
        Assert.InRange(endless.BytesRead, 101, 100 + 8192);
        Assert.True(shortResult);
        Assert.True(short1.Disposed);
        Assert.Equal(3, served!.Length);
        Assert.True(served.Stream.CanSeek);
        using var reader = new StreamReader(served.Stream);
        Assert.Equal("abc", reader.ReadToEnd());
        served.Dispose();
    }

    /// <summary>
    ///     Validates that the limit decorator disposes the opened resource on every exceptional path: a stream that throws
    ///     while it is buffered, and a stream or owner that throws while it is disposed, all release the owner and let the
    ///     exception reach the caller.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithLimits_ThrowingStreamOrOwner_DisposesTheOriginal()
    {
        // Arrange: each case is a resource, its limits, and what the caller sees
        var limits = new ResourceLimits(MaxBytes: 100);
        var cases = new (string Name, Func<(ProbeStream Stream, OwnerProbe Owner)> Make, ResourceLimits Limits)[]
        {
            ("read throws while buffering", () => (new ProbeStream([1, 2, 3]) { ThrowOnRead = true }, new OwnerProbe()), limits),
            ("stream dispose throws after buffering", () => (new ProbeStream([1, 2, 3]) { ThrowOnDispose = true }, new OwnerProbe()), limits),
            ("owner dispose throws after buffering", () => (new ProbeStream([1, 2, 3]), new OwnerProbe { ThrowOnDispose = true }), limits),
            ("stream dispose throws after the count refusal", () => (new ProbeStream([1]) { ThrowOnDispose = true }, new OwnerProbe()), new ResourceLimits(MaxCount: 0)),
            ("owner dispose throws after the size refusal", () => (new ProbeStream(null), new OwnerProbe { ThrowOnDispose = true }), new ResourceLimits(MaxBytes: 5)),
        };

        foreach (var (name, make, caseLimits) in cases)
        {
            var (stream, owner) = make();
            var resolver = DelegateResolver.ServingResource(() => new Resource(stream, ContentLocation.Root, "id", owner: owner)).WithLimits(caseLimits);

            // Act
            var error = Record.Exception(() => resolver.TryOpen("x", default, out _, out _));

            // Assert
            Assert.IsType<IOException>(error);
            Assert.True(stream.Disposed, name);
            Assert.True(owner.Disposed, name);
        }
    }

    /// <summary>
    ///     Validates that the limit decorator releases the stream and the owner of a resource that it refuses, and hands
    ///     the caller a resource that owns them when it allows one.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithLimits_RefusedAndAllowed_OwnerReleasedExactlyWhenNotHandedOut()
    {
        // Arrange
        var refusedOwner = new OwnerProbe();
        var allowedOwner = new OwnerProbe();
        var refused = DelegateResolver.ServingResource(() => new Resource(new MemoryStream(new byte[10]), ContentLocation.Root, "a", owner: refusedOwner))
            .WithLimits(new ResourceLimits(MaxBytes: 5));
        var allowed = DelegateResolver.ServingResource(() => new Resource(new MemoryStream(new byte[3]), ContentLocation.Root, "b", owner: allowedOwner))
            .WithLimits(new ResourceLimits(MaxBytes: 5));

        // Act
        var refusedOpened = refused.TryOpen("x", default, out _, out var decision);
        var allowedOpened = allowed.TryOpen("x", default, out var resource, out _);

        // Assert
        Assert.False(refusedOpened);
        Assert.Equal(PathFault.TooLarge, decision.Fault);
        Assert.Equal(1, refusedOwner.Disposals);
        Assert.True(allowedOpened);
        Assert.Equal(0, allowedOwner.Disposals);
        resource!.Dispose();
        Assert.Equal(1, allowedOwner.Disposals);
    }

    /// <summary>
    ///     Validates that the count limit counts distinct identities only: a repeat is free, a miss is free, and the next
    ///     distinct resource is refused with TooMany.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithLimits_Count_DistinctIdentitiesOnly()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "a").Add("b.txt", "b").Add("c.txt", "c");
        var limited = memory.WithLimits(new ResourceLimits(MaxCount: 2));

        // Act
        var first = limited.TryOpen("a.txt", default, out var a, out _);
        var repeat = limited.TryOpen(@".\a.txt", default, out var again, out _);
        var miss = limited.TryOpen("missing.txt", default, out _, out var missDecision);
        var second = limited.TryOpen("b.txt", default, out var b, out _);
        var third = limited.TryOpen("c.txt", default, out var c, out var thirdDecision);
        var repeatAfter = limited.TryOpen("b.txt", default, out var bAgain, out _);

        // Assert
        Assert.True(first && repeat && second && repeatAfter);
        Assert.False(miss);
        Assert.Equal(PathFault.NotFound, missDecision.Fault);
        Assert.False(third);
        Assert.Null(c);
        Assert.Equal(PathFault.TooMany, thirdDecision.Fault);
        a!.Dispose();
        again!.Dispose();
        b!.Dispose();
        bAgain!.Dispose();
    }

    /// <summary>
    ///     Validates that a limit of zero resources refuses the first resource, that a negative limit is refused when the
    ///     decorator is created, and that a refusal below is passed on untouched.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithLimits_EdgeValues()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "a");

        // Act
        var zero = memory.WithLimits(new ResourceLimits(MaxCount: 0)).TryOpen("a.txt", default, out _, out var zeroDecision);
        var passThrough = memory.WithLimits(new ResourceLimits()).TryOpen("https://x/y", default, out _, out var remote);

        // Assert
        Assert.False(zero);
        Assert.Equal(PathFault.TooMany, zeroDecision.Fault);
        Assert.False(passThrough);
        Assert.Equal(PathFault.RemoteRefused, remote.Fault);
        Assert.Throws<ArgumentOutOfRangeException>(() => memory.WithLimits(new ResourceLimits(MaxBytes: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => memory.WithLimits(new ResourceLimits(MaxCount: -1)));
        Assert.Equal(16L * 1024 * 1024, new ResourceLimits().MaxBytes);
        Assert.Null(new ResourceLimits().MaxCount);
    }

    /// <summary>
    ///     Validates that the bounded read refuses content over the limit, for a known and an unknown length, and returns
    ///     content at the limit.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_TryReadAllBytes_OverTheLimit_TooLarge()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.bin", new byte[10]);
        var unknown = DelegateResolver.Serving(() => new ProbeStream(new byte[10]));

        // Act
        var atLimit = memory.TryReadAllBytes("a.bin", default, 10, out var bytes, out _);
        var over = memory.TryReadAllBytes("a.bin", default, 9, out var none, out var decision);
        var unknownOver = unknown.TryReadAllBytes("x", default, 9, out _, out var unknownDecision);
        var unknownAt = unknown.TryReadAllBytes("x", default, 10, out var unknownBytes, out _);
        var missing = memory.TryReadAllBytes("nope", default, 10, out _, out var missDecision);

        // Assert
        Assert.True(atLimit);
        Assert.Equal(10, bytes!.Length);
        Assert.False(over);
        Assert.Null(none);
        Assert.Equal(PathFault.TooLarge, decision.Fault);
        Assert.Equal(PathFault.TooLarge, unknownDecision.Fault);
        Assert.False(unknownOver);
        Assert.True(unknownAt);
        Assert.Equal(10, unknownBytes!.Length);
        Assert.False(missing);
        Assert.Equal(PathFault.NotFound, missDecision.Fault);
    }

    /// <summary>
    ///     Validates that the recording decorator records every call, allowed or refused, with the location and identity of
    ///     what was opened, and that the list is a snapshot in call order.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Recording_RecordsEveryCallInOrder()
    {
        // Arrange
        var memory = new MemoryResources().Add("docs/a.txt", "a");
        var recording = memory.Recording();
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        recording.TryOpen("a.txt", referrer, out var resource, out _);
        resource!.Dispose();
        var snapshot = recording.Accesses;
        recording.TryOpen("missing.txt", referrer, out _, out _);
        recording.TryOpen("https://x/y", referrer, out _, out _);

        // Assert
        Assert.Single(snapshot);
        Assert.Equal(3, recording.Accesses.Count);
        var first = recording.Accesses[0];
        Assert.Equal("a.txt", first.Reference);
        Assert.Equal(referrer, first.Referrer);
        Assert.Equal("docs/a.txt", first.Location!.Value.Path);
        Assert.Equal("memory:docs/a.txt", first.Identity);
        Assert.True(first.Decision.IsAllowed);
        Assert.Equal(PathFault.NotFound, recording.Accesses[1].Decision.Fault);
        Assert.Null(recording.Accesses[1].Location);
        Assert.Null(recording.Accesses[1].Identity);
        Assert.Equal(PathFault.RemoteRefused, recording.Accesses[2].Decision.Fault);
    }

    /// <summary>
    ///     Validates that a recording over an overlay shows which layer supplied each resource, and that concurrent calls
    ///     are all recorded.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Recording_OverOverlay_ShowsSupplyingLayer_ThreadSafe()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "disk");
        using var scope = tree.OpenScope(LinkMode.Within);
        var recording = new MemoryResources().Add("m.txt", "m").Overlay(scope).Recording();

        // Act
        Parallel.For(0, 100, i =>
        {
            var reference = i % 2 == 0 ? "m.txt" : "a.txt";
            Assert.True(recording.TryOpen(reference, default, out var resource, out _));
            resource.Dispose();
        });

        // Assert
        Assert.Equal(100, recording.Accesses.Count);
        Assert.Equal(50, recording.Accesses.Count(a => a.Identity!.StartsWith("memory:", StringComparison.Ordinal)));
        Assert.Equal(50, recording.Accesses.Count(a => a.Identity == tree.R("a.txt")));
    }

    /// <summary>
    ///     Validates that the host predicate sees the opened resource of memory and of disk, refuses with Denied and the
    ///     reason as the hint, disposes a refused resource unread, and allows what it returns null for.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Filter_DeniesWithReasonAndDisposes()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/x.secret.csv", "disk");
        tree.Write("docs/ok.csv", "disk");
        using var scope = tree.OpenScope(LinkMode.Within);
        var seen = new List<ResourceInfo>();
        var filtered = new MemoryResources().Add("docs/m.secret.csv", "m").Overlay(scope).Filter(info =>
        {
            seen.Add(info);
            return info.Location.Name.EndsWith(".secret.csv", StringComparison.Ordinal) ? "secret files are never read" : null;
        });
        var referrer = ContentLocation.Parse("docs/doc.md");
        var stream = new ProbeStream([1]);
        var tracked = DelegateResolver.Serving(() => stream).Filter(_ => "nope");

        // Act
        var memoryDenied = filtered.TryOpen("m.secret.csv", referrer, out _, out var memoryDecision);
        var diskDenied = filtered.TryOpen("x.secret.csv", referrer, out _, out var diskDecision);
        var allowed = filtered.TryOpen("ok.csv", referrer, out var ok, out _);
        var trackedResult = tracked.TryOpen("x", default, out _, out _);

        // Assert
        Assert.False(memoryDenied);
        Assert.Equal(PathFault.Denied, memoryDecision.Fault);
        Assert.Equal("secret files are never read", memoryDecision.Hint);
        Assert.Contains("secret files are never read", memoryDecision.Message);
        Assert.False(diskDenied);
        Assert.Equal(PathFault.Denied, diskDecision.Fault);
        Assert.True(allowed);
        ok!.Dispose();
        Assert.Equal(3, seen.Count);
        Assert.Equal("memory:docs/m.secret.csv", seen[0].Identity);
        Assert.Equal("m.secret.csv", seen[0].Reference);
        Assert.Equal(referrer, seen[0].Referrer);
        Assert.Equal(tree.R("docs/x.secret.csv"), seen[1].Identity);
        Assert.Equal(4, seen[1].Length);
        Assert.False(trackedResult);
        Assert.True(stream.Disposed);
        Assert.Equal(0, stream.BytesRead);
    }

    /// <summary>
    ///     Validates that a predicate that throws propagates its exception and still disposes the resource, and that a miss
    ///     never reaches the predicate.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Filter_ThrowingPredicate_PropagatesAndDisposes()
    {
        // Arrange
        var stream = new ProbeStream([1]);
        var throwing = DelegateResolver.Serving(() => stream).Filter(_ => throw new InvalidOperationException("boom"));
        var calls = 0;
        var counting = new MemoryResources().Filter(_ =>
        {
            calls++;
            return null;
        });

        // Act / Assert
        Assert.Equal("boom", Assert.Throws<InvalidOperationException>(() => throwing.TryOpen("x", default, out _, out _)).Message);
        Assert.True(stream.Disposed);
        Assert.False(counting.TryOpen("missing", default, out _, out _));
        Assert.Equal(0, calls);
    }

    /// <summary>
    ///     Validates that search folders are tried in order after a miss relative to the referrer, that the found location
    ///     is the folder's, and that the original miss is returned when every folder misses.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithSearchFolders_MissThenFoldersInOrder()
    {
        // Arrange
        var memory = new MemoryResources().Add("docs/own.txt", "own").Add("lib/shared.txt", "lib").Add("other/shared.txt", "other").Add("other/only-other.txt", "o");
        var searching = memory.WithSearchFolders([ContentLocation.Parse("lib"), ContentLocation.Parse("other")]);
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var own = searching.TryOpen("own.txt", referrer, out var ownResource, out _);
        var shared = searching.TryOpen("shared.txt", referrer, out var sharedResource, out _);
        var later = searching.TryOpen("only-other.txt", referrer, out var laterResource, out _);
        var none = searching.TryOpen("nothing.txt", referrer, out _, out var miss);
        var rooted = searching.TryOpen("/shared.txt", referrer, out _, out var rootedDecision);

        // Assert
        Assert.True(own && shared && later);
        Assert.Equal("docs/own.txt", ownResource!.Location.Path);
        Assert.Equal("lib/shared.txt", sharedResource!.Location.Path);
        Assert.Equal("other/only-other.txt", laterResource!.Location.Path);
        ownResource.Dispose();
        sharedResource.Dispose();
        laterResource.Dispose();
        Assert.False(none);
        Assert.Equal(PathFault.NotFound, miss.Fault);
        Assert.False(rooted);
        Assert.Equal(PathFault.Rooted, rootedDecision.Fault);
    }

    /// <summary>
    ///     Validates that a refusal in a search folder ends the search, and that a refusal for the reference itself is not
    ///     searched past.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithSearchFolders_RefusalEndsTheSearch()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("later/a.txt", "later");
        using var scope = tree.OpenScope(LinkMode.Within);
        var recording = scope.Recording();
        var searching = recording.WithSearchFolders([ContentLocation.Parse("../outside"), ContentLocation.Parse("later")]);

        // Act
        var refused = searching.TryOpen("a.txt", ContentLocation.Parse("docs/doc.md"), out _, out var decision);
        var callsAfterRefusal = recording.Accesses.Count;
        var remote = searching.TryOpen("https://x/a.txt", ContentLocation.Root, out _, out var remoteDecision);

        // Assert
        Assert.False(refused);
        Assert.Equal(PathFault.OutsideRoots, decision.Fault);
        Assert.Equal(2, callsAfterRefusal);
        Assert.False(remote);
        Assert.Equal(PathFault.RemoteRefused, remoteDecision.Fault);
        Assert.Equal(3, recording.Accesses.Count);
    }

    /// <summary>
    ///     Validates that the cancellation decorator throws before each call once the token is canceled, without calling the
    ///     wrapped resolver, and passes calls through before.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_WithCancellation_ThrowsOnceCanceled()
    {
        // Arrange
        using var source = new CancellationTokenSource();
        var inner = new DelegateResolver(DelegateResolver.Serving(() => new MemoryStream([1])).TryOpen);
        var guarded = inner.WithCancellation(source.Token);

        // Act
        var before = guarded.TryOpen("x", default, out var resource, out _);
        resource!.Dispose();
        source.Cancel();

        // Assert
        Assert.True(before);
        Assert.Throws<OperationCanceledException>(() => guarded.TryOpen("x", default, out _, out _));
        Assert.Equal(1, inner.Calls);
    }

    /// <summary>
    ///     Validates the throwing form: a miss is FileNotFoundException, an input refusal is PathException, an access
    ///     refusal is PathAccessException, and an allowed reference returns the resource.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_Open_ThrowsTheExceptionOfTheRefusal()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "a").Add("big.txt", new byte[10]).Hide("hidden.txt");

        // Act
        using var opened = memory.Open("a.txt");

        // Assert
        Assert.Equal("memory:a.txt", opened.Identity);
        Assert.Throws<FileNotFoundException>(() => memory.Open("missing.txt"));
        Assert.Throws<FileNotFoundException>(() => memory.Open("hidden.txt"));
        Assert.Equal(PathFault.RemoteRefused, Assert.Throws<PathException>(() => memory.Open("https://x/y")).Fault);
        Assert.Equal(PathFault.Rooted, Assert.Throws<PathException>(() => memory.Open("/a.txt")).Fault);
        Assert.Equal(PathFault.TooLarge, Assert.Throws<PathAccessException>(() => memory.WithLimits(new ResourceLimits(MaxBytes: 5)).Open("big.txt")).Fault);
        Assert.Equal(PathFault.NetworkRefused, Assert.Throws<PathAccessException>(() => memory.Open(@"\\srv\s\a")).Fault);
    }

    /// <summary>
    ///     Validates that a miss is recognized for NotFound and Hidden only, and for refusals only.
    /// </summary>
    [Fact]
    public void ResourceResolverExtensions_IsMissing_OnlyForNotFoundAndHiddenRefusals()
    {
        // Arrange / Act / Assert
        Assert.True(new PathDecision(false, PathFault.NotFound, "x", "m", null).IsMissing());
        Assert.True(new PathDecision(false, PathFault.Hidden, "x", "m", null).IsMissing());
        Assert.False(new PathDecision(false, PathFault.Denied, "x", "m", null).IsMissing());
        Assert.False(new PathDecision(false, PathFault.OutsideRoots, "x", "m", null).IsMissing());
        Assert.False(new PathDecision(true, PathFault.NotFound, "x", string.Empty, null).IsMissing());
    }
}
