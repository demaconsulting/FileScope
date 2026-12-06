namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Finds real mounts of the machine the tests run on, for tests that need a real mount crossing without the
///     privilege to create one.
/// </summary>
internal static class RealMounts
{
    /// <summary>
    ///     Finds a folder that is the root of a local file system mounted directly below a local folder on another
    ///     mount, such as '/System/Volumes/Data' on macOS or '/run' (tmpfs) below '/' on Linux.
    /// </summary>
    /// <remarks>
    ///     The candidate parents are '/System/Volumes' (macOS) and '/'; each folder child is opened relative to the
    ///     parent without following a link, and the first whose file system is local, whose mount differs from the
    ///     parent's, and whose real path is the parent joined with its name (not a firmlink) is returned. Nothing is
    ///     changed.
    /// </remarks>
    /// <param name="platform">The platform primitives.</param>
    /// <returns>The parent folder and the child's name, or <see langword="null"/> when none qualifies.</returns>
    public static (string Parent, string Name)? FindLocalMountBelowLocalFolder(IFileSystemPrimitives platform)
    {
        if ((platform.Capabilities & PrimitiveCapabilities.HandleMount) == 0)
        {
            return null;
        }

        foreach (var parent in new[] { "/System/Volumes", "/" })
        {
            var found = FindBelow(platform, parent);
            if (found is not null)
            {
                return (parent, found);
            }
        }

        return null;
    }

    /// <summary>
    ///     Finds a local mount directly below one local folder.
    /// </summary>
    /// <param name="platform">The platform primitives.</param>
    /// <param name="parent">The parent folder.</param>
    /// <returns>The child's name, or <see langword="null"/>.</returns>
    private static string? FindBelow(IFileSystemPrimitives platform, string parent)
    {
        if (!Directory.Exists(parent))
        {
            return null;
        }

        try
        {
            using var folder = platform.OpenRoot(parent);
            var parentMount = platform.GetMountId(folder);
            if (platform.GetLocality(folder) != FileSystemLocality.Local || parentMount is null)
            {
                return null;
            }

            foreach (var entry in platform.ListNames(folder).Where(e => e.Kind == EntryKind.Folder).OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                if (IsLocalMount(platform, folder, parent, entry.Name, parentMount.Value))
                {
                    return entry.Name;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A parent that cannot be read has no usable mount
        }

        return null;
    }

    /// <summary>
    ///     Decides whether a child of a folder is the root of a local file system on another mount.
    /// </summary>
    /// <param name="platform">The platform primitives.</param>
    /// <param name="folder">The open parent folder.</param>
    /// <param name="parent">The parent's path.</param>
    /// <param name="name">The child's name.</param>
    /// <param name="parentMount">The parent's mount.</param>
    /// <returns>True when the child qualifies.</returns>
    private static bool IsLocalMount(IFileSystemPrimitives platform, FsHandle folder, string parent, string name, ulong parentMount)
    {
        try
        {
            var child = platform.OpenChild(folder, name, OpenIntent.ReadFolder);
            if (child.Status != ChildStatus.Opened)
            {
                return false;
            }

            using var handle = child.Handle!;
            var expected = parent.EndsWith('/') ? parent + name : parent + "/" + name;
            return platform.GetLocality(handle) == FileSystemLocality.Local &&
                   platform.GetMountId(handle) is { } mount && mount != parentMount &&
                   string.Equals(platform.GetRealPath(handle), expected, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
