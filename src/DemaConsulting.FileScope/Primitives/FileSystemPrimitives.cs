using Microsoft.Win32.SafeHandles;

namespace DemaConsulting.FileScope;

/// <summary>
///     The policy-free, handle-based file-system operations that FileScope's race-safe decisions are built on.
/// </summary>
/// <remarks>
///     Only the Primitives subsystem calls the operating system for file-system state; every other subsystem receives
///     an instance of this interface, so tests can substitute it or intercept every call to inject races
///     deterministically. The interface never decides whether a link may be followed: it opens single names relative
///     to open folders without following them, and reports facts. Implementations are thread-safe; handles they return
///     are owned by the caller and must be disposed.
/// </remarks>
internal interface IFileSystemPrimitives
{
    /// <summary>
    ///     Gets the race-safe operations this implementation provides on the current platform.
    /// </summary>
    PrimitiveCapabilities Capabilities { get; }

    /// <summary>
    ///     Gets a value indicating whether the real path of a file with more than one hard link may name any of its
    ///     links (true on macOS), which makes real-path verification of such a file inconclusive.
    /// </summary>
    bool HardLinkPathsAmbiguous { get; }

    /// <summary>
    ///     Gets the lexical rules of the file system this implementation serves, used to interpret link targets.
    /// </summary>
    PathRules Rules { get; }

    /// <summary>
    ///     Gets a value indicating whether the name an open handle was opened by can be neither removed nor renamed
    ///     while the handle is open (true on Windows, whose handles do not share deletion).
    /// </summary>
    bool OpenedNamesPinned { get; }

    /// <summary>
    ///     Opens a folder or file by fully qualified path, following links; used for trusted roots and the follow mode.
    /// </summary>
    /// <param name="fullyQualifiedPath">The normalized, fully qualified path.</param>
    /// <returns>The open handle.</returns>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    FsHandle OpenRoot(string fullyQualifiedPath);

    /// <summary>
    ///     Reopens an open folder as a new handle to the same folder object, without resolving any path.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <returns>A new handle to the same folder.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors.</exception>
    FsHandle ReopenDirectory(FsHandle folder);

    /// <summary>
    ///     Opens one name relative to an open folder without following a link in that name.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <returns>The opened entry, or the reason it was not opened (a link is reported, never opened).</returns>
    /// <exception cref="IOException">Thrown for operating-system errors other than the reported statuses.</exception>
    ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent);

    /// <summary>
    ///     Reads the target text of a link relative to an open folder.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">The link's name.</param>
    /// <returns>The target as stored, or <see langword="null"/> when the name is no longer a link or no longer exists.</returns>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    string? ReadLink(FsHandle folder, string name);

    /// <summary>
    ///     Tries to resolve a relative path beneath an open folder in one kernel operation (the optional fast path).
    /// </summary>
    /// <param name="root">The open folder the path must stay beneath.</param>
    /// <param name="relative">The normalized relative path, without '.' or '..' segments.</param>
    /// <param name="mode">The link mode; only <see cref="LinkMode.Within"/> and <see cref="LinkMode.Block"/> are used.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <returns>
    ///     An opened entry beneath the folder, a refusal (a link met in block mode), or a deferral to the caller's
    ///     component walk; never an entry outside the folder, and never an entry reached by crossing onto another
    ///     mounted file system (a crossing defers, so the walk classifies every folder it passes).
    /// </returns>
    KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent);

    /// <summary>
    ///     Reports the facts of an open handle.
    /// </summary>
    /// <param name="handle">The open handle.</param>
    /// <returns>
    ///     The kind, hard-link count, identity, and file-system locality of the entry (the same classification as
    ///     <see cref="GetLocality"/>).
    /// </returns>
    /// <exception cref="IOException">Thrown for operating-system errors.</exception>
    EntryFacts GetInfo(FsHandle handle);

    /// <summary>
    ///     Classifies the file system that holds the entry of an open handle.
    /// </summary>
    /// <remarks>
    ///     A file system is <see cref="FileSystemLocality.Local"/> only when it is positively identified, from the
    ///     handle, as one of the known local file systems whose name changes are serialized by the local kernel (the
    ///     folder lock the policy's settle step relies on) and whose identities and link counts are reported by the
    ///     local kernel. A known network file system is <see cref="FileSystemLocality.Network"/>; anything else,
    ///     including a userspace file system (FUSE, macFUSE, FSKit) and every query failure, is
    ///     <see cref="FileSystemLocality.Unknown"/>. Classification never throws and is not cached: a mount can change
    ///     the file system under a name at any time, so the policy classifies every handle it decides on.
    /// </remarks>
    /// <param name="handle">The open handle.</param>
    /// <returns>The locality of the handle's file system.</returns>
    FileSystemLocality GetLocality(FsHandle handle);

    /// <summary>
    ///     Reports the real path of an open handle.
    /// </summary>
    /// <remarks>
    ///     The path must name the entry the handle holds through a name that still exists: when the name the handle
    ///     was opened by has been removed, or the reported path cannot be confirmed to name this entry, no path is
    ///     reported, so callers that verify containment fail closed instead of trusting a stale name. A confirmation must
    ///     not follow a link in any component of the reported path, because a folder swapped for a link would make a
    ///     stale name look live; the policy still treats the path as a report and confirms the name in its folder
    ///     relative to a held handle before relying on it.
    /// </remarks>
    /// <param name="handle">The open handle.</param>
    /// <returns>
    ///     The real path, or <see langword="null"/> when the platform cannot report it, the opened name was removed, or
    ///     the path cannot be confirmed.
    /// </returns>
    string? GetRealPath(FsHandle handle);

    /// <summary>
    ///     Lists the entries of an open folder with the kind of each entry, without following links.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <returns>The entries, excluding '.' and '..', in no particular order.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors.</exception>
    IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder);

    /// <summary>
    ///     Waits until every change to the names in an open folder that was in progress when the call started has
    ///     finished.
    /// </summary>
    /// <remarks>
    ///     Removing a name is not one step: on Linux the kernel drops the file's link count before the name disappears
    ///     from its name cache, so for a moment a handle reports one link while its real path still shows the removed
    ///     name as live. The kernel holds the folder's lock for the whole removal, and reading the folder takes the
    ///     same lock, so after this call no removal that was in progress before it is still half done. Implementations
    ///     whose opened names are pinned (<see cref="OpenedNamesPinned"/>) do nothing.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <exception cref="IOException">Thrown for operating-system errors.</exception>
    void SynchronizeFolder(FsHandle folder);
}

/// <summary>
///     An open file-system entry: a native handle or descriptor, or, for the managed implementation, a path.
/// </summary>
/// <remarks>
///     A native handle holds the entry itself, so later renames or link changes do not change what it refers to. The
///     raw handle value is recorded when the handle is created, so native calls never need to extract it from the
///     safe handle; <see cref="Use{T}"/> keeps the handle alive for the duration of a call. The managed
///     implementation, which provides no race-safe guarantees, keeps the path it opened. Disposing the handle closes
///     the native handle; a handle may be used from several threads but must be disposed only once no call is using it.
/// </remarks>
internal sealed class FsHandle : IDisposable
{
    /// <summary>
    ///     The raw handle value (a Windows HANDLE or a POSIX file descriptor) recorded at creation.
    /// </summary>
    private readonly nint _raw;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FsHandle"/> class for a native handle.
    /// </summary>
    /// <param name="raw">The raw handle value or file descriptor, which the new handle owns.</param>
    /// <param name="path">The path the entry was opened by, or <see langword="null"/> when not tracked.</param>
    public FsHandle(nint raw, string? path = null)
    {
        _raw = raw;
        Native = new SafeFileHandle(raw, ownsHandle: true);
        Path = path;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="FsHandle"/> class for the managed implementation.
    /// </summary>
    /// <param name="path">The path the entry was opened by.</param>
    /// <param name="native">An open file handle for a file, or <see langword="null"/> for a folder.</param>
    public FsHandle(string path, SafeFileHandle? native)
    {
        _raw = -1;
        Native = native;
        Path = path;
    }

    /// <summary>
    ///     Gets the native handle, or <see langword="null"/> for a managed folder handle.
    /// </summary>
    public SafeFileHandle? Native { get; }

    /// <summary>
    ///     Gets the path the entry was opened by, or <see langword="null"/> when not tracked.
    /// </summary>
    public string? Path { get; }

    /// <summary>
    ///     Gets a value indicating whether the handle was disposed or its ownership transferred to a stream.
    /// </summary>
    public bool IsDisposed { get; private set; }

    /// <summary>
    ///     Calls a native function with the raw handle value while keeping the handle from being closed.
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="call">The call that receives the raw handle value.</param>
    /// <returns>The result of the call.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when the handle was closed.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the handle has no native handle.</exception>
    public T Use<T>(Func<nint, T> call)
    {
        if (Native is null || _raw == -1)
        {
            throw new InvalidOperationException("The handle has no native handle.");
        }

        // Hold a reference so a concurrent dispose cannot close (and recycle) the handle during the call
        var added = false;
        try
        {
            Native.DangerousAddRef(ref added);
            return call(_raw);
        }
        finally
        {
            if (added)
            {
                Native.DangerousRelease();
            }
        }
    }

    /// <summary>
    ///     Runs a step on a newly created handle and closes the handle when the step throws, so a failure between
    ///     opening a handle and handing it to the caller never leaks it.
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="step">The step, for example classifying the opened entry.</param>
    /// <returns>The result of the step; the handle stays open unless the step disposed it.</returns>
    public T CloseOnFailure<T>(Func<FsHandle, T> step)
    {
        try
        {
            return step(this);
        }
        catch
        {
            // Close now instead of waiting for finalization, then let the caller see the original failure
            Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Opens a read-only stream over the entry, transferring ownership of the native handle to the stream.
    /// </summary>
    /// <remarks>
    ///     The stream reads the entry this handle refers to, not whatever its path names now. After this call the
    ///     handle must not be used.
    /// </remarks>
    /// <returns>A stream positioned at the start of the file.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the handle holds no native handle.</exception>
    public Stream OpenReadStream()
    {
        if (Native is null)
        {
            throw new InvalidOperationException("The handle has no native file handle to read from.");
        }

        IsDisposed = true;

        // bufferSize 0 disables FileStream's own buffer (.NET 6+): reads go straight to the opened handle
        return new FileStream(Native, FileAccess.Read, bufferSize: 0);
    }

    /// <summary>
    ///     Closes the native handle.
    /// </summary>
    public void Dispose()
    {
        if (!IsDisposed)
        {
            IsDisposed = true;
            Native?.Dispose();
        }
    }
}

/// <summary>
///     The outcome of opening one name relative to a folder.
/// </summary>
/// <param name="Handle">The open handle when <paramref name="Status"/> is <see cref="ChildStatus.Opened"/>.</param>
/// <param name="Status">What happened.</param>
internal readonly record struct ChildResult(FsHandle? Handle, ChildStatus Status);

/// <summary>
///     What happened when one name was opened relative to a folder.
/// </summary>
internal enum ChildStatus
{
    /// <summary>The entry was opened.</summary>
    Opened,

    /// <summary>The name is a symbolic link or junction; it was not opened and not followed.</summary>
    Link,

    /// <summary>The name does not exist.</summary>
    NotFound,

    /// <summary>A folder was required and the entry is not one.</summary>
    NotDirectory,

    /// <summary>The operating system denied access.</summary>
    AccessDenied,
}

/// <summary>
///     The outcome of the kernel fast path.
/// </summary>
/// <param name="Handle">The open handle when <paramref name="Status"/> is <see cref="KernelStatus.Opened"/>.</param>
/// <param name="Status">What happened.</param>
internal readonly record struct KernelResult(FsHandle? Handle, KernelStatus Status)
{
    /// <summary>
    ///     Gets the result that defers to the caller's component walk.
    /// </summary>
    public static KernelResult Defer => new(null, KernelStatus.Defer);
}

/// <summary>
///     What the kernel fast path did; it may refuse or defer, never widen access.
/// </summary>
internal enum KernelStatus
{
    /// <summary>An entry beneath the folder was opened.</summary>
    Opened,

    /// <summary>A link was met in block mode; the path is refused.</summary>
    Refused,

    /// <summary>The fast path cannot decide; the caller walks component by component.</summary>
    Defer,
}

/// <summary>
///     What the caller will do with an opened entry, which selects the open flags.
/// </summary>
internal enum OpenIntent
{
    /// <summary>Read a regular file.</summary>
    ReadFile,

    /// <summary>List or create in a folder.</summary>
    ReadFolder,

    /// <summary>Rewrite an existing regular file in place (opened read-only for its facts in this version).</summary>
    WriteFile,

    /// <summary>Only read the facts of an entry of any kind.</summary>
    Facts,
}

/// <summary>
///     The kind of a file-system entry.
/// </summary>
internal enum EntryKind
{
    /// <summary>A regular file.</summary>
    File,

    /// <summary>A folder.</summary>
    Folder,

    /// <summary>A symbolic link or junction.</summary>
    Link,

    /// <summary>Anything else: a device, pipe, or socket.</summary>
    Other,
}

/// <summary>
///     Whether the file system that holds an entry is positively known to be local.
/// </summary>
/// <remarks>
///     The policy treats <see cref="Network"/> and <see cref="Unknown"/> alike (not local); the distinction is kept
///     for diagnostics and for written network paths. <see cref="Unknown"/> is the default, so an uninitialized value
///     fails closed.
/// </remarks>
internal enum FileSystemLocality
{
    /// <summary>The file system is not identified, or the query failed (a userspace or unrecognized file system).</summary>
    Unknown = 0,

    /// <summary>The file system is one of the known local file systems.</summary>
    Local,

    /// <summary>The file system is a known network or cluster file system.</summary>
    Network,
}

/// <summary>
///     The file-system identity of an entry: the same identity means the same file object.
/// </summary>
/// <param name="Volume">The volume or device number.</param>
/// <param name="FileId">The file identifier (inode or file index) on that volume.</param>
internal readonly record struct FileIdentity(ulong Volume, UInt128 FileId);

/// <summary>
///     The facts of an open handle that the policy decides on.
/// </summary>
/// <param name="Kind">The kind of entry.</param>
/// <param name="LinkCount">The number of hard links to the entry.</param>
/// <param name="Identity">The file-system identity.</param>
/// <param name="Locality">The locality of the file system that holds the entry.</param>
internal sealed record EntryFacts(EntryKind Kind, long LinkCount, FileIdentity Identity, FileSystemLocality Locality)
{
    /// <summary>
    ///     Gets a value indicating whether the name the handle was opened by has been removed or is being removed (a
    ///     link count of zero, or a pending deletion on Windows).
    /// </summary>
    /// <remarks>
    ///     A removed name cannot come back for the same handle, so it is a signal an attacker cannot undo: a handle
    ///     whose name was removed after it was opened can no longer prove that it was reached inside a root.
    /// </remarks>
    public bool NameRemoved { get; init; }

    /// <summary>
    ///     Gets a value that advances whenever the entry's metadata changes, including every link added or removed
    ///     through any of its names (the inode change time in nanoseconds on Linux and macOS), or zero when the
    ///     platform does not report one.
    /// </summary>
    /// <remarks>
    ///     Only the kernel moves the change time, and only forward, so equal values in two readings of one handle
    ///     mean no link was added or removed in between. This closes the remove, re-create, and remove toggle on
    ///     platforms whose real path gives no permanent removed-name signal (macOS).
    /// </remarks>
    public long ChangeStamp { get; init; }
}

/// <summary>
///     One entry of a folder listing.
/// </summary>
/// <param name="Name">The entry's name.</param>
/// <param name="Kind">The entry's kind; a link is reported as <see cref="EntryKind.Link"/>, never followed.</param>
internal sealed record DirectoryEntry(string Name, EntryKind Kind);

/// <summary>
///     The race-safe operations an implementation provides.
/// </summary>
[Flags]
internal enum PrimitiveCapabilities
{
    /// <summary>No race-safe operation.</summary>
    None = 0,

    /// <summary>Open a child of a folder handle without following it.</summary>
    NoFollowOpen = 1,

    /// <summary>Report the real path of a handle (it may still be ambiguous for hard links).</summary>
    HandleRealPath = 2,

    /// <summary>Report the volume and file identifier of a handle.</summary>
    HandleIdentity = 4,

    /// <summary>List an open folder.</summary>
    HandleEnumeration = 8,

    /// <summary>Create exclusively beneath a folder handle (planned with the Writing subsystem).</summary>
    RelativeCreate = 16,

    /// <summary>Replace a name beneath a folder handle (planned with the Writing subsystem).</summary>
    RelativeReplace = 32,

    /// <summary>Delete beneath a folder handle (planned with the Writing subsystem).</summary>
    RelativeDelete = 64,

    /// <summary>The kernel fast path passed its probe (openat2 on Linux, O_NOFOLLOW_ANY on macOS); performance only.</summary>
    KernelResolve = 128,

    /// <summary>
    ///     Every operation a contained read needs: without the real path of a handle, containment of an opened entry
    ///     cannot be verified, so a platform that cannot report it fails closed when a contained scope is created.
    /// </summary>
    RaceSafeRead = NoFollowOpen | HandleRealPath | HandleIdentity | HandleEnumeration,

    /// <summary>Every operation a contained scope needs, including writing.</summary>
    RaceSafe = RaceSafeRead | RelativeCreate | RelativeReplace | RelativeDelete,
}

/// <summary>
///     Selects the primitives implementation for the current platform.
/// </summary>
/// <remarks>
///     Windows, and Linux and macOS on x64 and Arm64, get their native implementations; any other platform gets the managed
///     implementation, which supports the follow mode and, only with an explicit opt-in, contained scopes with reduced
///     guarantees. The instance is created once, lazily and thread-safely.
/// </remarks>
internal static class FileSystemPrimitives
{
    /// <summary>
    ///     The lazily created implementation for the current platform.
    /// </summary>
    private static readonly Lazy<IFileSystemPrimitives> Current = new(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    ///     Returns the implementation for the current platform.
    /// </summary>
    /// <returns>The shared, thread-safe implementation.</returns>
    public static IFileSystemPrimitives ForCurrentPlatform() => Current.Value;

    /// <summary>
    ///     Creates the implementation for the current platform.
    /// </summary>
    /// <returns>The implementation.</returns>
    private static IFileSystemPrimitives Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsPrimitives();
        }

        // The POSIX implementations encode the flag values and structure layouts of x64 and Arm64 only
        var architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
        var knownLayout = architecture is System.Runtime.InteropServices.Architecture.X64 or System.Runtime.InteropServices.Architecture.Arm64;
        if (OperatingSystem.IsLinux() && knownLayout)
        {
            return new LinuxPrimitives();
        }

        if (OperatingSystem.IsMacOS() && knownLayout)
        {
            return new MacPrimitives();
        }

        return ManagedPrimitives.Instance;
    }
}
