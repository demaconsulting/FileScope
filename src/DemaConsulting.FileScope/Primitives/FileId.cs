namespace DemaConsulting.FileScope;

/// <summary>
///     The identity of a file-system entry: two paths with the same identity are the same file or folder, even when their
///     names differ (hard links, links, and junctions).
/// </summary>
/// <remarks>
///     On Windows the identity is the volume serial number and the file index; on Linux and macOS it is the device and
///     the inode. Paths with different names compare equal only by identity, so use it, not
///     <see cref="ScopedEntryInfo.FinalPath"/>, to detect two hard links of one file. An identity is only meaningful
///     while both files exist: a deleted file's identity may be reused by a new file.
/// </remarks>
/// <param name="Volume">The volume serial number (Windows) or device number (Linux and macOS).</param>
/// <param name="Index">The file index (Windows) or inode number (Linux and macOS) on that volume.</param>
public readonly record struct FileId(ulong Volume, UInt128 Index)
{
    /// <summary>
    ///     Reads the identity of the entry a fully qualified path names, following links, without a scope.
    /// </summary>
    /// <remarks>
    ///     For paths a scope decides, use <see cref="Scope.TryGetInfo"/> and <see cref="ScopedEntryInfo.FileId"/>, which
    ///     apply the scope's link mode and roots. This method follows every link, like a trusted scope.
    /// </remarks>
    /// <param name="path">The fully qualified path. Must not be null.</param>
    /// <param name="id">The identity when the entry exists and could be opened; otherwise the default value.</param>
    /// <returns>True when the identity was read; false when the entry does not exist or cannot be opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is not fully qualified.</exception>
    public static bool TryGet(string path, out FileId id)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (FsPath.Classify(path) is not (PathForm.FullyQualified or PathForm.ExtendedLength or PathForm.Network))
        {
            throw new ArgumentException($"The path '{path}' is not fully qualified.", nameof(path));
        }

        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        try
        {
            using var handle = primitives.OpenForFacts(FsPath.Normalize(path));
            id = primitives.GetInfo(handle).Identity.ToFileId();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            id = default;
            return false;
        }
    }

    /// <summary>
    ///     Decides whether two fully qualified paths name the same file or folder, following links.
    /// </summary>
    /// <remarks>
    ///     Two hard links of one file are the same file although their paths differ. A path that does not exist or cannot
    ///     be opened is never the same as another.
    /// </remarks>
    /// <param name="first">The first fully qualified path. Must not be null.</param>
    /// <param name="second">The second fully qualified path. Must not be null.</param>
    /// <returns>True when both exist and have the same identity.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a path is null.</exception>
    /// <exception cref="ArgumentException">Thrown when a path is not fully qualified.</exception>
    public static bool IsSameFile(string first, string second)
    {
        // Both paths are validated and read, so a malformed second path is reported even when the first is missing
        var firstFound = TryGet(first, out var a);
        var secondFound = TryGet(second, out var b);
        return firstFound && secondFound && a == b;
    }

    /// <summary>
    ///     Gets the identity as text: the volume and the index in hexadecimal.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => $"{Volume:x}:{Index:x}";
}

/// <summary>
///     Conversion of the internal identity of the primitives to the public <see cref="FileId"/>.
/// </summary>
internal static class FileIdentityExtensions
{
    /// <summary>
    ///     Converts an identity to its public form.
    /// </summary>
    /// <param name="identity">The identity.</param>
    /// <returns>The public identity.</returns>
    public static FileId ToFileId(this FileIdentity identity) => new(identity.Volume, identity.FileId);
}
