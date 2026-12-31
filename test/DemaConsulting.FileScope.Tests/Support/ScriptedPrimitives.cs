namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     A pure fake of the primitives that returns scripted facts, real paths, and capabilities, for testing decisions
///     without touching the file system.
/// </summary>
/// <remarks>
///     Handles are path-only; opening a root succeeds for every path registered as a folder (or scripted with facts)
///     and fails with <see cref="FileNotFoundException"/> otherwise.
/// </remarks>
internal sealed class ScriptedPrimitives : IFileSystemPrimitives
{
    /// <summary>
    ///     Gets or sets the capabilities reported.
    /// </summary>
    public PrimitiveCapabilities Capabilities { get; set; } = PrimitiveCapabilities.RaceSafe;

    /// <summary>
    ///     Gets or sets a value indicating whether hard-link real paths are ambiguous.
    /// </summary>
    public bool HardLinkPathsAmbiguous { get; set; }

    /// <summary>
    ///     Gets or sets the lexical rules.
    /// </summary>
    public PathRules Rules { get; set; } = PathRules.Current;

    /// <summary>
    ///     Gets or sets a value indicating whether opened names are pinned.
    /// </summary>
    public bool OpenedNamesPinned { get; set; }

    /// <summary>
    ///     Gets the number of folder synchronizations requested.
    /// </summary>
    public int Synchronizations { get; private set; }

    /// <summary>
    ///     Gets the number of file flushes requested.
    /// </summary>
    public int FileFlushes { get; private set; }

    /// <summary>
    ///     Gets the number of folder flushes requested.
    /// </summary>
    public int FolderFlushes { get; private set; }

    /// <summary>
    ///     Gets the scripted facts by path; a path without facts that is opened as a root is a local folder.
    /// </summary>
    public Dictionary<string, EntryFacts> Facts { get; } = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the scripted real paths by opened path; a path without one reports itself.
    /// </summary>
    public Dictionary<string, string?> RealPaths { get; } = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the paths that exist.
    /// </summary>
    public HashSet<string> Existing { get; } = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the scripted folder listings by folder path.
    /// </summary>
    public Dictionary<string, IReadOnlyList<DirectoryEntry>> Listings { get; } = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the facts of a local folder.
    /// </summary>
    public static EntryFacts Folder { get; } = new(EntryKind.Folder, 1, new FileIdentity(1, 1), FileSystemLocality.Local);

    /// <summary>
    ///     Gets or sets a value indicating whether the fake can be walked by names: <see cref="OpenChild"/> opens an entry
    ///     whose path is scripted (in <see cref="Facts"/> or <see cref="Existing"/>), reports a file as not a folder, and
    ///     a path that is not scripted as missing; and a folder or file that has the shared default identity reports an
    ///     identity of its own, derived from its path, so that two paths are two file-system objects. Off by default, where
    ///     every name is missing and every scripted folder is the one object.
    /// </summary>
    public bool Walkable { get; set; }

    /// <inheritdoc/>
    public FsHandle OpenRoot(string fullyQualifiedPath)
    {
        if (!Existing.Contains(fullyQualifiedPath) && !Facts.ContainsKey(fullyQualifiedPath))
        {
            throw new FileNotFoundException("Not scripted.", fullyQualifiedPath);
        }

        return new FsHandle(fullyQualifiedPath, null);
    }

    /// <inheritdoc/>
    public FsHandle ReopenDirectory(FsHandle folder) => new(folder.Path!, null);

    /// <inheritdoc/>
    public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent)
    {
        if (!Walkable)
        {
            return new ChildResult(null, ChildStatus.NotFound);
        }

        var separator = Rules.IsWindows ? '\\' : '/';
        var path = folder.Path!.EndsWith(separator) ? folder.Path + name : folder.Path + separator + name;
        if (!Existing.Contains(path) && !Facts.ContainsKey(path))
        {
            return new ChildResult(null, ChildStatus.NotFound);
        }

        return GetInfo(new FsHandle(path, null)).Kind == EntryKind.Folder || intent != OpenIntent.ReadFolder
            ? new ChildResult(new FsHandle(path, null), ChildStatus.Opened)
            : new ChildResult(null, ChildStatus.NotDirectory);
    }

    /// <inheritdoc/>
    public string? ReadLink(FsHandle folder, string name) => null;

    /// <inheritdoc/>
    public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) => KernelResult.Defer;

    /// <inheritdoc/>
    public EntryFacts GetInfo(FsHandle handle)
    {
        var facts = Facts.TryGetValue(handle.Path!, out var scripted) ? scripted : Folder;
        return Walkable && facts.Identity == Folder.Identity
            ? facts with { Identity = new FileIdentity(unchecked((ulong)StringComparer.Ordinal.GetHashCode(handle.Path!)), 7) }
            : facts;
    }

    /// <inheritdoc/>
    public FileSystemLocality GetLocality(FsHandle handle) => GetInfo(handle).Locality;

    /// <inheritdoc/>
    /// <remarks>Every scripted entry is on one mount.</remarks>
    public ulong? GetMountId(FsHandle handle) => 1;

    /// <inheritdoc/>
    public string? GetRealPath(FsHandle handle) => RealPaths.TryGetValue(handle.Path!, out var real) ? real : handle.Path;

    /// <inheritdoc/>
    public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder) =>
        Listings.TryGetValue(folder.Path!, out var entries) ? entries : [];

    /// <inheritdoc/>
    public void SynchronizeFolder(FsHandle folder) => Synchronizations++;

    /// <inheritdoc/>
    /// <remarks>The pure fake creates nothing: every name reports a missing folder.</remarks>
    public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions) => new(null, ChangeStatus.NotFound);

    /// <inheritdoc/>
    public ChangeStatus CreateFolder(FsHandle folder, string name) => ChangeStatus.NotFound;

    /// <inheritdoc/>
    public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName) =>
        throw new IOException("The scripted primitives replace nothing.");

    /// <inheritdoc/>
    public ChangeStatus MoveName(
        FsHandle sourceFolder,
        string sourceName,
        FsHandle destinationFolder,
        string destinationName,
        ChildMetadata expectedSource,
        ChildMetadata? replacing) =>
        throw new IOException("The scripted primitives move nothing.");

    /// <inheritdoc/>
    /// <remarks>The pure fake counts the flush; it has no storage.</remarks>
    public void FlushFile(FsHandle file) => FileFlushes++;

    /// <inheritdoc/>
    /// <remarks>The pure fake counts the flush; it has no storage.</remarks>
    public void FlushFolder(FsHandle folder) => FolderFlushes++;

    /// <inheritdoc/>
    public ChangeStatus DeleteChild(FsHandle folder, string name) => ChangeStatus.NotFound;

    /// <inheritdoc/>
    public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected) => ChangeStatus.NotFound;

    /// <inheritdoc/>
    public ChangeStatus DeleteTreeEntry(FsHandle folder, string name) => ChangeStatus.NotFound;

    /// <inheritdoc/>
    public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name) => ChangeStatus.NotFound;

    /// <inheritdoc/>
    public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected) => ChangeStatus.NotFound;

    /// <inheritdoc/>
    public UnixFileMode? GetPermissions(FsHandle handle) => null;

    /// <inheritdoc/>
    public void SetPermissions(FsHandle handle, UnixFileMode mode)
    {
        // The pure fake has no permissions to set
    }

    /// <inheritdoc/>
    /// <remarks>The pure fake holds no entries: every name is missing.</remarks>
    public ChildMetadata? StatChild(FsHandle folder, string name) => null;
}
