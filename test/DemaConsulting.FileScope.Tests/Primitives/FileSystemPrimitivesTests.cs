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
    ///     Validates that the race-safe read composite is the five operations a contained read needs, including the
    ///     real path of a handle without which containment of an opened entry cannot be verified and the mount of a
    ///     handle without which a mount inside a root cannot be detected.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_Capabilities_RaceSafeRead_IsCompositeOfReadOperations()
    {
        // Act / Assert
        Assert.Equal(
            PrimitiveCapabilities.NoFollowOpen | PrimitiveCapabilities.HandleRealPath | PrimitiveCapabilities.HandleIdentity |
            PrimitiveCapabilities.HandleEnumeration | PrimitiveCapabilities.HandleMount,
            PrimitiveCapabilities.RaceSafeRead);
        Assert.Equal(PrimitiveCapabilities.RaceSafeRead, PrimitiveCapabilities.RaceSafe & PrimitiveCapabilities.RaceSafeRead);
    }

    /// <summary>
    ///     Validates that the race-safe composite a contained scope needs is the race-safe reads plus relative creation,
    ///     replacement, and deletion.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_Capabilities_RaceSafe_IsCompositeOfReadAndWriteOperations()
    {
        // Act / Assert
        Assert.Equal(
            PrimitiveCapabilities.RaceSafeRead | PrimitiveCapabilities.RelativeCreate | PrimitiveCapabilities.RelativeReplace |
            PrimitiveCapabilities.RelativeDelete,
            PrimitiveCapabilities.RaceSafe);
    }

    /// <summary>
    ///     Validates that writing through a created file's handle writes the content of the entry the handle refers to,
    ///     and that a write stream takes ownership of the handle.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_FsHandle_WriteAndOpenWriteStream_WriteOpenedEntry()
    {
        // Arrange: two new files created relative to the root
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        var first = primitives.CreateFile(root, "a.txt", CreatePermissions.Default).Handle!;
        var second = primitives.CreateFile(root, "b.txt", CreatePermissions.Default).Handle!;

        // Act
        using (first)
        {
            first.Write("FIRST"u8);
        }

        using (var stream = second.OpenWriteStream())
        {
            stream.Write("SECOND"u8);
        }

        // Assert
        Assert.Equal("FIRST", File.ReadAllText(tree.R("a.txt")));
        Assert.Equal("SECOND", File.ReadAllText(tree.R("b.txt")));
        Assert.True(second.IsDisposed);
        Assert.Throws<InvalidOperationException>(() => new FsHandle(tree.Root, null).Write("X"u8));
        Assert.Throws<InvalidOperationException>(() => new FsHandle(tree.Root, null).OpenWriteStream());
    }

    /// <summary>
    ///     Validates the shared file flush of every implementation: a written file is flushed through its native handle
    ///     and keeps its content, a handle without a native file handle is refused with InvalidOperationException, and a
    ///     null handle with ArgumentNullException.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_FlushToDisk_FileAndNoNativeHandle_FlushedOrRefused()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using (var file = primitives.CreateFile(root, "a.txt", CreatePermissions.Default).Handle!)
        {
            file.Write("FLUSHED"u8);

            // Act
            FileSystemPrimitives.FlushToDisk(file);
        }

        // Assert
        Assert.Equal("FLUSHED", File.ReadAllText(tree.R("a.txt")));
        Assert.Throws<InvalidOperationException>(() => FileSystemPrimitives.FlushToDisk(new FsHandle(tree.Root, null)));
        Assert.Throws<ArgumentNullException>(() => FileSystemPrimitives.FlushToDisk(null!));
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

    /// <summary>
    ///     Validates that a step that fails on a newly opened handle closes the handle and rethrows the failure.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_FsHandle_CloseOnFailure_StepThrows_ClosesAndRethrows()
    {
        // Arrange: a newly opened file handle and a classification step that fails
        using var tree = new TestTree();
        tree.Write("f.txt");
        var path = tree.R("f.txt");
        var handle = new FsHandle(path, File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var failure = new IOException("classification failed");

        // Act
        var thrown = Assert.Throws<IOException>(() => handle.CloseOnFailure<int>(_ => throw failure));

        // Assert: the same exception reaches the caller and the native handle is closed, not left to finalization
        Assert.Same(failure, thrown);
        Assert.True(handle.IsDisposed);
        Assert.True(handle.Native!.IsClosed);
    }

    /// <summary>
    ///     Validates that a step that succeeds returns its result and leaves the handle open.
    /// </summary>
    [Fact]
    public void FileSystemPrimitives_FsHandle_CloseOnFailure_StepSucceeds_KeepsHandleOpen()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var path = tree.R("f.txt");
        using var handle = new FsHandle(path, File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));

        // Act
        var result = handle.CloseOnFailure(opened => opened.Path);

        // Assert: the step's result is returned and the handle is still usable
        Assert.Equal(path, result);
        Assert.False(handle.IsDisposed);
        Assert.False(handle.Native!.IsClosed);
    }
}
