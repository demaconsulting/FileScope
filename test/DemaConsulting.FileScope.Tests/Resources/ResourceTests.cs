using System.Text;

namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Unit tests of the Resource unit: an opened resource's stream, location, identity, length, and disposal.
/// </summary>
public class ResourceTests
{
    /// <summary>
    ///     Validates that the members report what the resource was created with, and that the length of a seekable stream
    ///     is taken from the stream when none is given.
    /// </summary>
    [Fact]
    public void Resource_Create_ReportsMembersAndInfersLength()
    {
        // Arrange
        var location = ContentLocation.Parse("docs/a.txt");
        using var stream = new MemoryStream("hello"u8.ToArray());

        // Act
        using var inferred = new Resource(stream, location, "id:1");
        using var explicitLength = new Resource(stream, location, "id:2", length: 99, reducedGuarantees: true);

        // Assert
        Assert.Same(stream, inferred.Stream);
        Assert.Equal(location, inferred.Location);
        Assert.Equal("id:1", inferred.Identity);
        Assert.Equal(5, inferred.Length);
        Assert.False(inferred.ReducedGuarantees);
        Assert.Equal(99, explicitLength.Length);
        Assert.True(explicitLength.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that the length of a stream that cannot seek is unknown unless it is given.
    /// </summary>
    [Fact]
    public void Resource_Create_NonSeekableStream_LengthUnknownUnlessGiven()
    {
        // Arrange
        using var stream = new ProbeStream("abc"u8.ToArray());

        // Act
        using var unknown = new Resource(stream, ContentLocation.Root, "id");
        using var known = new Resource(stream, ContentLocation.Root, "id", length: 3);

        // Assert
        Assert.Null(unknown.Length);
        Assert.Equal(3, known.Length);
    }

    /// <summary>
    ///     Validates that disposing the resource disposes the stream and the owner, and that a second disposal is harmless.
    /// </summary>
    [Fact]
    public void Resource_Dispose_DisposesStreamAndOwner()
    {
        // Arrange
        var stream = new ProbeStream([1]);
        var owner = new OwnerProbe();
        using var resource = new Resource(stream, ContentLocation.Root, "id", owner: owner);

        // Act
        resource.Dispose();
        resource.Dispose();

        // Assert
        Assert.True(stream.Disposed);
        Assert.True(owner.Disposed);
    }

    /// <summary>
    ///     Validates that the owner is disposed even when disposing the stream throws, and that the stream's exception is
    ///     the one that propagates.
    /// </summary>
    [Fact]
    public void Resource_Dispose_StreamThrows_OwnerStillDisposed()
    {
        // Arrange
        var stream = new ProbeStream([1]) { ThrowOnDispose = true };
        var owner = new OwnerProbe();
        using var resource = new Resource(stream, ContentLocation.Root, "id", owner: owner);

        // Act
        var error = Assert.Throws<IOException>(resource.Dispose);

        // Assert
        Assert.Contains("stream", error.Message, StringComparison.Ordinal);
        Assert.True(stream.Disposed);
        Assert.True(owner.Disposed);
    }

    /// <summary>
    ///     Validates that a throwing owner propagates its exception after the stream was disposed, and that the resource
    ///     is not disposed a second time.
    /// </summary>
    [Fact]
    public void Resource_Dispose_OwnerThrows_PropagatesAfterStreamDisposedAndOnlyOnce()
    {
        // Arrange
        var stream = new ProbeStream([1]);
        var owner = new OwnerProbe { ThrowOnDispose = true };
        using var resource = new Resource(stream, ContentLocation.Root, "id", owner: owner);

        // Act
        var error = Assert.Throws<IOException>(resource.Dispose);
        resource.Dispose();

        // Assert
        Assert.Contains("owner", error.Message, StringComparison.Ordinal);
        Assert.True(stream.Disposed);
        Assert.Equal(1, owner.Disposals);
    }

    /// <summary>
    ///     Validates that disposing a resource twice releases the owner once.
    /// </summary>
    [Fact]
    public void Resource_Dispose_Twice_ReleasesOwnerOnce()
    {
        // Arrange
        var owner = new OwnerProbe();
        using var resource = new Resource(new MemoryStream(), ContentLocation.Root, "id", owner: owner);

        // Act
        resource.Dispose();
        resource.Dispose();

        // Assert
        Assert.Equal(1, owner.Disposals);
    }

    /// <summary>
    ///     Validates that a missing stream or identity is refused.
    /// </summary>
    [Fact]
    public void Resource_Create_NullArguments_Throw()
    {
        // Arrange
        using var stream = new MemoryStream();

        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => new Resource(null!, ContentLocation.Root, "id"));
        Assert.Throws<ArgumentNullException>(() => new Resource(stream, ContentLocation.Root, null!));
    }

    /// <summary>
    ///     Validates that the resource of a scope owns the handle behind its stream: the stream reads the file, and the
    ///     identity of an opened memory resource differs from the identity of a file.
    /// </summary>
    [Fact]
    public void Resource_FromScopeAndMemory_IdentitiesDiffer()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "file");
        using var scope = tree.OpenScope(LinkMode.Within);
        var memory = new MemoryResources().Add("a.txt", "memory");

        // Act
        using var fromFile = scope.Open("a.txt");
        using var fromMemory = memory.Open("a.txt");

        // Assert
        Assert.NotEqual(fromFile.Identity, fromMemory.Identity);
        using var reader = new StreamReader(fromFile.Stream, Encoding.UTF8);
        Assert.Equal("file", reader.ReadToEnd());
    }
}
