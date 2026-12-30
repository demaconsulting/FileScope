using System.Collections.Concurrent;

namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     The primitive operation a fault-injection hook runs around.
/// </summary>
internal enum PrimitiveOperation
{
    /// <summary>Opening a root by path.</summary>
    OpenRoot,

    /// <summary>Reopening a folder.</summary>
    ReopenDirectory,

    /// <summary>Opening a child of a folder.</summary>
    OpenChild,

    /// <summary>Reading a link target.</summary>
    ReadLink,

    /// <summary>The kernel fast path.</summary>
    KernelResolve,

    /// <summary>Reading handle facts.</summary>
    GetInfo,

    /// <summary>Classifying a handle's file system.</summary>
    GetLocality,

    /// <summary>Reading a handle's real path.</summary>
    GetRealPath,

    /// <summary>Listing a folder.</summary>
    ListNames,

    /// <summary>Waiting for name changes in progress in a folder.</summary>
    SynchronizeFolder,

    /// <summary>Creating a file exclusively in a folder.</summary>
    CreateFile,

    /// <summary>Creating a folder in a folder.</summary>
    CreateFolder,

    /// <summary>Replacing a name with another entry of the same folder.</summary>
    ReplaceName,

    /// <summary>Moving a name from one folder to another.</summary>
    MoveName,

    /// <summary>Removing a name from a folder.</summary>
    DeleteChild,

    /// <summary>Removing a name that still holds the entry a decision was made on.</summary>
    DeleteName,

    /// <summary>Reading the permission bits of a handle.</summary>
    GetPermissions,

    /// <summary>Setting the permission bits of a handle.</summary>
    SetPermissions,

    /// <summary>Reading the metadata of a name in a folder without opening it.</summary>
    StatChild,

    /// <summary>Reading the mount identifier of a handle.</summary>
    GetMountId,

    /// <summary>Removing an empty folder from a folder.</summary>
    DeleteEmptyFolder,

    /// <summary>Removing a name that still holds an opened and inspected file.</summary>
    DeleteOpened,

    /// <summary>Flushing an open file to storage.</summary>
    FlushFile,

    /// <summary>Flushing the entries of an open folder to storage.</summary>
    FlushFolder,
}

/// <summary>
///     Wraps real primitives with hooks before and after each operation and logs every handle it returns, so a test can
///     make a race happen at an exact point and prove which entries were opened.
/// </summary>
/// <remarks>
///     Deterministic race injection: a hook such as "before the final name is opened, replace it with a link to the
///     outside" runs on the calling thread at the exact point under test, instead of relying on timing. The handle log
///     records the real path of every handle returned, so a test can assert that an outside entry was never opened and
///     that no handle leaked.
/// </remarks>
internal sealed class FaultInjectingPrimitives : IFileSystemPrimitives
{
    /// <summary>The wrapped primitives.</summary>
    private readonly IFileSystemPrimitives _inner;

    /// <summary>The handles returned so far.</summary>
    private readonly ConcurrentQueue<FsHandle> _returned = new();

    /// <summary>
    ///     Initializes a new instance of the <see cref="FaultInjectingPrimitives"/> class.
    /// </summary>
    /// <param name="inner">The real primitives to wrap.</param>
    public FaultInjectingPrimitives(IFileSystemPrimitives inner) => _inner = inner;

    /// <summary>
    ///     Gets or sets the hook run before each operation with the operation and its name or path argument.
    /// </summary>
    public Action<PrimitiveOperation, string?>? Before { get; set; }

    /// <summary>
    ///     Gets or sets the hook run after each operation with the operation and its name or path argument.
    /// </summary>
    public Action<PrimitiveOperation, string?>? After { get; set; }

    /// <summary>
    ///     Gets or sets a function that replaces the file-system locality the wrapped primitives report for a handle
    ///     (in <see cref="GetLocality"/> and in the facts of <see cref="GetInfo"/>), given the handle's real path and
    ///     the reported locality, so a test can place any folder or file on a file system that is not local.
    /// </summary>
    public Func<string?, FileSystemLocality, FileSystemLocality>? MapLocality { get; set; }

    /// <summary>
    ///     Gets or sets a function that replaces the file-system identity the wrapped primitives report for a handle (in
    ///     <see cref="GetInfo"/>), given the handle's real path and the reported identity, so a test can make two
    ///     folders one file-system object, as a bind mount of a folder over another name would.
    /// </summary>
    public Func<string?, FileIdentity, FileIdentity>? MapIdentity { get; set; }

    /// <summary>
    ///     Returns an identity map that makes two folders one file-system object, as a bind mount of the second over a
    ///     name of the first would.
    /// </summary>
    /// <param name="first">The first folder, in its real spelling.</param>
    /// <param name="second">The second folder, in its real spelling.</param>
    /// <returns>The map for <see cref="MapIdentity"/>.</returns>
    public static Func<string?, FileIdentity, FileIdentity> OneObject(string first, string second) =>
        (real, identity) =>
            string.Equals(real, first, StringComparison.OrdinalIgnoreCase) || string.Equals(real, second, StringComparison.OrdinalIgnoreCase)
                ? new FileIdentity(0xB1AD, 0xB1AD)
                : identity;

    /// <summary>
    ///     Gets or sets a function that replaces the result of opening a child, given its name and the real result, so a
    ///     test can make the operating system deny an open; a replaced handle must be closed by the function.
    /// </summary>
    public Func<string, ChildResult, ChildResult>? MapOpenChild { get; set; }

    /// <summary>
    ///     Gets or sets a function that replaces the target the wrapped primitives read for a link, given the link's name
    ///     and the real target, so a test can make a link name a target that cannot be followed by names.
    /// </summary>
    public Func<string, string?, string?>? MapReadLink { get; set; }

    /// <summary>
    ///     Gets or sets a function that replaces the entries the wrapped primitives list for a folder, so a test can
    ///     mark an entry as classified on another file system.
    /// </summary>
    public Func<IReadOnlyList<DirectoryEntry>, IReadOnlyList<DirectoryEntry>>? MapEntries { get; set; }

    /// <summary>
    ///     Gets or sets a function that replaces the metadata the wrapped primitives report for a name in a folder, given
    ///     the name and the real metadata, so a test can report permission bits the platform would not let it set.
    /// </summary>
    public Func<string, ChildMetadata?, ChildMetadata?>? MapStatChild { get; set; }

    /// <summary>
    ///     Gets or sets a function that replaces the real path the wrapped primitives report for a handle (in
    ///     <see cref="GetRealPath"/> only; the logs keep the true path), so a test can report an entry as renamed after it
    ///     was opened (on Windows a held folder cannot be renamed, because handles are opened without
    ///     <c>FILE_SHARE_DELETE</c>).
    /// </summary>
    public Func<string?, string?>? MapRealPath { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether every tree-entry removal is denied by the operating system (reported as
    ///     <see cref="ChangeStatus.AccessDenied"/> without removing anything).
    /// </summary>
    public bool DenyDeleteTreeEntry { get; set; }

    /// <summary>
    ///     Gets or sets a function that decides, from the name, whether a single-entry removal is denied by the operating
    ///     system (reported as <see cref="ChangeStatus.AccessDenied"/> without removing anything), as <c>unlinkat</c> is
    ///     for a file another user owns in a sticky folder.
    /// </summary>
    public Func<string, bool>? DenyDeleteChild { get; set; }

    /// <summary>
    ///     Gets or sets the outcome that <see cref="MoveName"/> reports without moving anything, so a test can make the
    ///     operating system answer with any status (a lost race for the destination name, a cross-device move).
    /// </summary>
    public ChangeStatus? ForceMoveStatus { get; set; }

    /// <summary>
    ///     Gets or sets the outcome that <see cref="DeleteName"/> reports without removing anything, so a test can make the
    ///     operating system answer with any status (a name that no longer holds the entry that was decided on).
    /// </summary>
    public ChangeStatus? ForceDeleteNameStatus { get; set; }

    /// <summary>
    ///     Gets the metadata <see cref="MoveName"/> was given, in order: the entry decided on at the source and, when
    ///     replacing, the destination entry.
    /// </summary>
    public ConcurrentQueue<(ChildMetadata Source, ChildMetadata? Replacing)> MoveArguments { get; } = new();

    /// <summary>
    ///     Gets the names <see cref="DeleteName"/> was asked to remove, in order, with the metadata decided on.
    /// </summary>
    public ConcurrentQueue<(string Name, ChildMetadata Expected)> DeleteNameArguments { get; } = new();

    /// <summary>
    ///     Gets the moves requested of the wrapped primitives, in order: the source name, the destination name, and whether
    ///     the move may replace.
    /// </summary>
    public ConcurrentQueue<(string Source, string Destination, bool Replace)> MoveCalls { get; } = new();

    /// <summary>
    ///     Gets or sets a function that replaces the mount identifier the wrapped primitives report for a handle, given
    ///     the handle's real path and the reported identifier, so a test can place any folder or file on another mount
    ///     (a bind mount) on every operating system without privilege.
    /// </summary>
    public Func<string?, ulong?, ulong?>? MapMountId { get; set; }

    /// <summary>
    ///     Returns a mount map that places a folder and everything below it on another mount than its parent, as a bind
    ///     mount of an outside folder onto it would.
    /// </summary>
    /// <param name="folder">The folder, in its real spelling.</param>
    /// <returns>The map for <see cref="MapMountId"/>.</returns>
    public static Func<string?, ulong?, ulong?> OtherMountAt(string folder) =>
        (real, mount) =>
            real is not null &&
            (string.Equals(real, folder, StringComparison.OrdinalIgnoreCase) ||
             real.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                ? 0xB1AD000000000000UL ^ (mount ?? 0)
                : mount;

    /// <summary>
    ///     Gets the real paths of every handle returned, in order.
    /// </summary>
    public ConcurrentQueue<string> OpenedRealPaths { get; } = new();

    /// <summary>
    ///     Gets the real paths of every folder listed, in order.
    /// </summary>
    public ConcurrentQueue<string> ListedRealPaths { get; } = new();

    /// <summary>
    ///     Gets the permission bits passed to <see cref="SetPermissions"/>, in order.
    /// </summary>
    public ConcurrentQueue<UnixFileMode> PermissionsSet { get; } = new();

    /// <inheritdoc/>
    public PrimitiveCapabilities Capabilities => _inner.Capabilities;

    /// <inheritdoc/>
    public bool HardLinkPathsAmbiguous => _inner.HardLinkPathsAmbiguous;

    /// <inheritdoc/>
    public PathRules Rules => _inner.Rules;

    /// <inheritdoc/>
    public bool OpenedNamesPinned => OverrideOpenedNamesPinned ?? _inner.OpenedNamesPinned;

    /// <inheritdoc/>
    public bool PinsOpenedName(OpenIntent intent) => OverrideOpenedNamesPinned ?? _inner.PinsOpenedName(intent);

    /// <summary>
    ///     Gets or sets a value that replaces what the wrapped primitives report for <see cref="OpenedNamesPinned"/>, so
    ///     a test can make a platform that renames by handle behave like one that renames by name (and confirm the
    ///     replacement afterwards).
    /// </summary>
    public bool? OverrideOpenedNamesPinned { get; set; }

    /// <summary>
    ///     Returns the handles that were returned and are still open, except the given ones.
    /// </summary>
    /// <param name="owned">Handles the test still owns legitimately (for example held roots).</param>
    /// <returns>The leaked handles.</returns>
    public IReadOnlyList<FsHandle> Leaked(params FsHandle[] owned) =>
        _returned.Where(h => !h.IsDisposed && !owned.Contains(h)).ToList();

    /// <inheritdoc/>
    public FsHandle OpenRoot(string fullyQualifiedPath) =>
        Track(PrimitiveOperation.OpenRoot, fullyQualifiedPath, () => _inner.OpenRoot(fullyQualifiedPath));

    /// <inheritdoc/>
    public FsHandle ReopenDirectory(FsHandle folder) =>
        Track(PrimitiveOperation.ReopenDirectory, null, () => _inner.ReopenDirectory(folder));

    /// <inheritdoc/>
    public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent)
    {
        Before?.Invoke(PrimitiveOperation.OpenChild, name);
        var result = _inner.OpenChild(folder, name, intent);
        if (MapOpenChild is not null)
        {
            result = MapOpenChild(name, result);
        }

        Log(result.Handle);
        After?.Invoke(PrimitiveOperation.OpenChild, name);
        return result;
    }

    /// <inheritdoc/>
    public string? ReadLink(FsHandle folder, string name)
    {
        Before?.Invoke(PrimitiveOperation.ReadLink, name);
        var target = _inner.ReadLink(folder, name);
        if (MapReadLink is not null)
        {
            target = MapReadLink(name, target);
        }

        After?.Invoke(PrimitiveOperation.ReadLink, name);
        return target;
    }

    /// <inheritdoc/>
    public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent)
    {
        Before?.Invoke(PrimitiveOperation.KernelResolve, relative);
        var result = _inner.TryKernelResolve(root, relative, mode, intent);
        Log(result.Handle);
        After?.Invoke(PrimitiveOperation.KernelResolve, relative);
        return result;
    }

    /// <inheritdoc/>
    public EntryFacts GetInfo(FsHandle handle)
    {
        Before?.Invoke(PrimitiveOperation.GetInfo, null);
        var facts = _inner.GetInfo(handle);
        if (MapLocality is not null)
        {
            facts = facts with { Locality = MapLocality(_inner.GetRealPath(handle), facts.Locality) };
        }

        if (MapIdentity is not null)
        {
            facts = facts with { Identity = MapIdentity(_inner.GetRealPath(handle), facts.Identity) };
        }

        After?.Invoke(PrimitiveOperation.GetInfo, null);
        return facts;
    }

    /// <inheritdoc/>
    public FileSystemLocality GetLocality(FsHandle handle)
    {
        Before?.Invoke(PrimitiveOperation.GetLocality, null);
        var locality = _inner.GetLocality(handle);
        if (MapLocality is not null)
        {
            locality = MapLocality(_inner.GetRealPath(handle), locality);
        }

        After?.Invoke(PrimitiveOperation.GetLocality, null);
        return locality;
    }

    /// <inheritdoc/>
    public ulong? GetMountId(FsHandle handle)
    {
        Before?.Invoke(PrimitiveOperation.GetMountId, null);
        var mount = _inner.GetMountId(handle);
        if (MapMountId is not null)
        {
            mount = MapMountId(_inner.GetRealPath(handle), mount);
        }

        After?.Invoke(PrimitiveOperation.GetMountId, null);
        return mount;
    }

    /// <inheritdoc/>
    public string? GetRealPath(FsHandle handle)
    {
        Before?.Invoke(PrimitiveOperation.GetRealPath, null);
        var path = _inner.GetRealPath(handle);
        if (MapRealPath is not null)
        {
            path = MapRealPath(path);
        }

        After?.Invoke(PrimitiveOperation.GetRealPath, null);
        return path;
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     The hooks receive the real path of the listed folder, which is also recorded in <see cref="ListedRealPaths"/>,
    ///     so a test can act on one folder's listing and prove which folders were listed.
    /// </remarks>
    public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder)
    {
        var realPath = _inner.GetRealPath(folder);
        ListedRealPaths.Enqueue(realPath ?? string.Empty);
        Before?.Invoke(PrimitiveOperation.ListNames, realPath);
        var entries = _inner.ListNames(folder);
        if (MapEntries is not null)
        {
            entries = MapEntries(entries);
        }

        After?.Invoke(PrimitiveOperation.ListNames, realPath);
        return entries;
    }

    /// <inheritdoc/>
    public void SynchronizeFolder(FsHandle folder)
    {
        Before?.Invoke(PrimitiveOperation.SynchronizeFolder, null);
        _inner.SynchronizeFolder(folder);
        After?.Invoke(PrimitiveOperation.SynchronizeFolder, null);
    }

    /// <inheritdoc/>
    public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions)
    {
        Before?.Invoke(PrimitiveOperation.CreateFile, name);
        var result = _inner.CreateFile(folder, name, permissions);
        Log(result.Handle);
        After?.Invoke(PrimitiveOperation.CreateFile, name);
        return result;
    }

    /// <inheritdoc/>
    public ChangeStatus CreateFolder(FsHandle folder, string name)
    {
        Before?.Invoke(PrimitiveOperation.CreateFolder, name);
        var status = _inner.CreateFolder(folder, name);
        After?.Invoke(PrimitiveOperation.CreateFolder, name);
        return status;
    }

    /// <inheritdoc/>
    public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName)
    {
        Before?.Invoke(PrimitiveOperation.ReplaceName, destinationName);
        _inner.ReplaceName(folder, source, sourceName, destinationName);
        After?.Invoke(PrimitiveOperation.ReplaceName, destinationName);
    }

    /// <inheritdoc/>
    /// <remarks>The hooks receive the destination name; <see cref="ForceMoveStatus"/> replaces the outcome without moving.</remarks>
    public ChangeStatus MoveName(
        FsHandle sourceFolder,
        string sourceName,
        FsHandle destinationFolder,
        string destinationName,
        ChildMetadata expectedSource,
        ChildMetadata? replacing)
    {
        Before?.Invoke(PrimitiveOperation.MoveName, destinationName);
        MoveCalls.Enqueue((sourceName, destinationName, replacing is not null));
        MoveArguments.Enqueue((expectedSource, replacing));
        var status = ForceMoveStatus ?? _inner.MoveName(sourceFolder, sourceName, destinationFolder, destinationName, expectedSource, replacing);
        After?.Invoke(PrimitiveOperation.MoveName, destinationName);
        return status;
    }

    /// <inheritdoc/>
    /// <remarks>The hooks receive the real path of the flushed file.</remarks>
    public void FlushFile(FsHandle file)
    {
        var realPath = _inner.GetRealPath(file);
        Before?.Invoke(PrimitiveOperation.FlushFile, realPath);
        _inner.FlushFile(file);
        After?.Invoke(PrimitiveOperation.FlushFile, realPath);
    }

    /// <inheritdoc/>
    /// <remarks>The hooks receive the real path of the flushed folder.</remarks>
    public void FlushFolder(FsHandle folder)
    {
        var realPath = _inner.GetRealPath(folder);
        Before?.Invoke(PrimitiveOperation.FlushFolder, realPath);
        _inner.FlushFolder(folder);
        After?.Invoke(PrimitiveOperation.FlushFolder, realPath);
    }

    /// <inheritdoc/>
    public ChangeStatus DeleteChild(FsHandle folder, string name)
    {
        Before?.Invoke(PrimitiveOperation.DeleteChild, name);
        var status = DenyDeleteChild?.Invoke(name) == true ? ChangeStatus.AccessDenied : _inner.DeleteChild(folder, name);
        After?.Invoke(PrimitiveOperation.DeleteChild, name);
        return status;
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     The hooks receive the name as <see cref="PrimitiveOperation.DeleteName"/>; <see cref="DenyDeleteChild"/> denies it
    ///     too, and <see cref="ForceDeleteNameStatus"/> replaces the outcome without removing anything.
    /// </remarks>
    public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected)
    {
        Before?.Invoke(PrimitiveOperation.DeleteName, name);
        DeleteNameArguments.Enqueue((name, expected));
        var status = ForceDeleteNameStatus
            ?? (DenyDeleteChild?.Invoke(name) == true ? ChangeStatus.AccessDenied : _inner.DeleteName(folder, name, expected));
        After?.Invoke(PrimitiveOperation.DeleteName, name);
        return status;
    }

    /// <inheritdoc/>
    public ChangeStatus DeleteTreeEntry(FsHandle folder, string name)
    {
        Before?.Invoke(PrimitiveOperation.DeleteChild, name);
        var status = DenyDeleteTreeEntry ? ChangeStatus.AccessDenied : _inner.DeleteTreeEntry(folder, name);
        After?.Invoke(PrimitiveOperation.DeleteChild, name);
        return status;
    }

    /// <inheritdoc/>
    public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name)
    {
        Before?.Invoke(PrimitiveOperation.DeleteEmptyFolder, name);
        var status = _inner.DeleteEmptyFolder(folder, name);
        After?.Invoke(PrimitiveOperation.DeleteEmptyFolder, name);
        return status;
    }

    /// <inheritdoc/>
    public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected)
    {
        Before?.Invoke(PrimitiveOperation.DeleteOpened, name);
        var status = _inner.DeleteOpened(folder, name, entry, expected);
        After?.Invoke(PrimitiveOperation.DeleteOpened, name);
        return status;
    }

    /// <inheritdoc/>
    public UnixFileMode? GetPermissions(FsHandle handle)
    {
        Before?.Invoke(PrimitiveOperation.GetPermissions, null);
        var mode = _inner.GetPermissions(handle);
        After?.Invoke(PrimitiveOperation.GetPermissions, null);
        return mode;
    }

    /// <inheritdoc/>
    public void SetPermissions(FsHandle handle, UnixFileMode mode)
    {
        Before?.Invoke(PrimitiveOperation.SetPermissions, null);
        PermissionsSet.Enqueue(mode);
        _inner.SetPermissions(handle, mode);
        After?.Invoke(PrimitiveOperation.SetPermissions, null);
    }

    /// <inheritdoc/>
    public ChildMetadata? StatChild(FsHandle folder, string name)
    {
        Before?.Invoke(PrimitiveOperation.StatChild, name);
        var metadata = _inner.StatChild(folder, name);
        After?.Invoke(PrimitiveOperation.StatChild, name);
        return MapStatChild is null ? metadata : MapStatChild(name, metadata);
    }

    /// <summary>
    ///     Runs an operation that returns a handle between the hooks and logs the handle.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="argument">The name or path argument.</param>
    /// <param name="call">The call.</param>
    /// <returns>The handle.</returns>
    private FsHandle Track(PrimitiveOperation operation, string? argument, Func<FsHandle> call)
    {
        Before?.Invoke(operation, argument);
        var handle = call();
        Log(handle);
        After?.Invoke(operation, argument);
        return handle;
    }

    /// <summary>
    ///     Records a returned handle and its real path.
    /// </summary>
    /// <param name="handle">The handle, or <see langword="null"/>.</param>
    private void Log(FsHandle? handle)
    {
        if (handle is null)
        {
            return;
        }

        _returned.Enqueue(handle);
        OpenedRealPaths.Enqueue(_inner.GetRealPath(handle) ?? string.Empty);
    }
}
