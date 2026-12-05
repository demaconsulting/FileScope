namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the FileSystemPrimitives unit: platform selection, capabilities, and handles.
/// </summary>
public class FileSystemPrimitivesTests
{
    /// <summary>
    ///     Validates that the implementation of the current operating system is selected, once.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_ForCurrentPlatform_SelectsPlatformImplementationOnce()
    {
        // Act
        var first = FileSystemPrimitives.ForCurrentPlatform();
        var second = FileSystemPrimitives.ForCurrentPlatform();

        // Assert: one shared instance of the platform's type
        Assert.Same(first, second);
        if (OperatingSystem.IsWindows())
        {
            Assert.IsType<WindowsPrimitives>(first);
        }
        else if (OperatingSystem.IsLinux())
        {
            Assert.IsType<LinuxPrimitives>(first);
        }
        else if (OperatingSystem.IsMacOS())
        {
            Assert.IsType<MacPrimitives>(first);
        }
    }

    /// <summary>
    ///     Validates that the race-safe read composite is the three operations a contained read needs.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_Capabilities_RaceSafeRead_IsCompositeOfReadOperations()
    {
        // Act / Assert
        Assert.Equal(
            PrimitiveCapabilities.NoFollowOpen | PrimitiveCapabilities.HandleIdentity | PrimitiveCapabilities.HandleEnumeration,
            PrimitiveCapabilities.RaceSafeRead);
        Assert.Equal(PrimitiveCapabilities.RaceSafeRead, PrimitiveCapabilities.RaceSafe & PrimitiveCapabilities.RaceSafeRead);
    }

    /// <summary>
    ///     Validates that a read stream reads the entry the handle refers to, even after its name was moved.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_OpenReadStream_RenamedAfterOpen_ReadsOpenedEntry()
    {
        // Arrange: open root/f.txt, then try to move it and plant another file under the name
        using var tree = new TestTree();
        tree.Write("f.txt", "ORIGINAL");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        var handle = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        try
        {
            File.Move(tree.R("f.txt"), tree.R("moved.txt"));
            tree.Write("f.txt", "PLANTED");
        }
        catch (IOException)
        {
            // Windows pins the open file: the move is refused, which is equally safe
        }

        // Act
        using var stream = handle.OpenReadStream();
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();

        // Assert: the opened entry, never the planted one; the handle reports its ownership was transferred
        Assert.Equal("ORIGINAL", text);
        Assert.True(handle.IsDisposed);
    }

    /// <summary>
    ///     Validates that disposing a handle closes it and that a closed handle cannot be used.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_FsHandle_Disposed_CannotBeUsed()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        var root = primitives.OpenRoot(tree.Root);

        // Act
        root.Dispose();

        // Assert
        Assert.True(root.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => primitives.GetInfo(root));
    }
}
