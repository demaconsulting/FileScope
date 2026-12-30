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
    ///     while the handle is open (true on Windows, whose handles that read data do not share deletion). Use
    ///     <see cref="PinsOpenedName"/> for a handle opened for a given intent: Windows handles opened only for their
    ///     facts request no data access, are not part of any sharing check, and pin nothing.
    /// </summary>
    bool OpenedNamesPinned { get; }

    /// <summary>
    ///     Tells whether the name a handle opened with the given intent was opened by is pinned (see
    ///     <see cref="OpenedNamesPinned"/>); where it is not, the opened name must be confirmed by a lookup in its
    ///     folder before a decision relies on it.
    /// </summary>
    /// <param name="intent">The intent the handle was opened with.</param>
    /// <returns>True when the name cannot be removed or renamed while the handle is open.</returns>
    bool PinsOpenedName(OpenIntent intent) => OpenedNamesPinned;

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
    ///     Opens a folder or file by fully qualified path, following links, to read its facts only (kind, identity, real
    ///     path); the handle is never read or listed.
    /// </summary>
    /// <remarks>
    ///     Windows opens with <c>FILE_READ_ATTRIBUTES</c> only, which no sharing mode refuses, so a file that another
    ///     handle holds open with delete access can still be identified; the other platforms open as
    ///     <see cref="OpenRoot"/> does.
    /// </remarks>
    /// <param name="fullyQualifiedPath">The normalized, fully qualified path.</param>
    /// <returns>The open handle.</returns>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    FsHandle OpenForFacts(string fullyQualifiedPath) => OpenRoot(fullyQualifiedPath);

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
    ///     Opens one folder name relative to an open folder, without following a link in that name, only to pass
    ///     through the folder: to look names up in it, to read a link in it, and to read its facts.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A walk by names that only has to stand in the folders on a path (see <see cref="RootSet"/>) needs no more
    ///         access to a folder than the right to look a name up in it. Where a folder denies reading but allows
    ///         searching (a folder that is <c>--x</c> for the process on Linux and macOS) the open that reads the folder
    ///         is refused, so the platforms that have a search-only open retry with it: <c>O_PATH</c> on Linux,
    ///         <c>O_SEARCH</c> on macOS 13 and later. Nothing changes when the folder can be read (it is opened as
    ///         <see cref="OpenIntent.ReadFolder"/> opens it), and a platform without a search-only open reports the
    ///         refusal as <see cref="OpenChild"/> does.
    ///     </para>
    ///     <para>
    ///         The handle of a search-only open is fit only for <see cref="OpenChild"/> and <see cref="ReadLink"/> relative
    ///         to it, <see cref="GetInfo"/>, and closing: never list, reopen, or read it, or create in it. The default
    ///         opens as <see cref="OpenIntent.ReadFolder"/> does.
    ///     </para>
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>The opened folder, or the reason it was not opened (a link is reported, never opened).</returns>
    /// <exception cref="IOException">Thrown for operating-system errors other than the reported statuses.</exception>
    ChildResult OpenFolderToSearch(FsHandle folder, string name) => OpenChild(folder, name, OpenIntent.ReadFolder);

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
    ///     Reports the identifier of the mount that holds the entry of an open handle.
    /// </summary>
    /// <remarks>
    ///     Two handles on the same mounted file system report the same identifier, and handles on two different
    ///     mounts report different identifiers while both are open (an open handle pins its mount, so a freed
    ///     identifier cannot be reused under it). The contained modes compare the identifier of every entry a walk
    ///     opens with that of the folder it was opened from, so a bind mount or another file system mounted inside a
    ///     root is never crossed (threat model R3). Linux reports the mount ID (<c>statx</c> <c>STATX_MNT_ID</c>, or
    ///     <c>mnt_id</c> of <c>/proc/self/fdinfo</c>), because a bind mount of the same file system keeps the device
    ///     number and a Btrfs subvolume changes it without a mount; macOS reports the device number (every mount has
    ///     its own); Windows reports the volume serial number, as defense in depth, because a volume mount point is a
    ///     name-surrogate reparse point that the walk already treats as a link.
    /// </remarks>
    /// <param name="handle">The open handle.</param>
    /// <returns>
    ///     The mount identifier, or <see langword="null"/> when the implementation cannot report one (then it does not
    ///     claim <see cref="PrimitiveCapabilities.HandleMount"/>) or the query failed.
    /// </returns>
    ulong? GetMountId(FsHandle handle);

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

    /// <summary>
    ///     Creates a new regular file by name relative to an open folder, exclusively and without following a link.
    /// </summary>
    /// <remarks>
    ///     The create fails with <see cref="ChangeStatus.Exists"/> when any entry already has the name, including a
    ///     symbolic link (even a dangling one) or junction, so a link planted at the name can never redirect the new
    ///     file. The returned handle is open for reading and writing; it holds the new file whatever later happens to
    ///     its name. With <see cref="CreatePermissions.OwnerOnly"/> the file is created readable and writable by its
    ///     owner only on Linux and macOS, for a temporary file that will replace an existing file before that file's
    ///     permissions are applied; Windows inherits the folder's access-control list in either case.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <param name="permissions">The permissions of the new file on Linux and macOS.</param>
    /// <returns>
    ///     The open handle with <see cref="ChangeStatus.Done"/>, or no handle with <see cref="ChangeStatus.Exists"/>,
    ///     <see cref="ChangeStatus.NotFound"/> (the folder was removed), or <see cref="ChangeStatus.AccessDenied"/>.
    /// </returns>
    /// <exception cref="IOException">Thrown for other operating-system errors (for example a full disk).</exception>
    CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions);

    /// <summary>
    ///     Creates a new folder by name relative to an open folder, without following a link.
    /// </summary>
    /// <remarks>
    ///     The new folder is not opened: the caller opens it with <see cref="OpenChild"/>, without following a link, so
    ///     a link swapped in after the creation is seen as the link it is.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/>, <see cref="ChangeStatus.Exists"/> (any entry, including a link, has the
    ///     name), <see cref="ChangeStatus.NotFound"/> (the folder was removed), or
    ///     <see cref="ChangeStatus.AccessDenied"/>.
    /// </returns>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    ChangeStatus CreateFolder(FsHandle folder, string name);

    /// <summary>
    ///     Replaces a name in an open folder with another entry of the same folder in one step.
    /// </summary>
    /// <remarks>
    ///     The destination name is replaced as a name: a file, a symbolic link, or a hard link at the destination is
    ///     unlinked and its target is never written or followed. Windows renames the open source handle itself
    ///     (relative to <paramref name="folder"/>), so the source name is not resolved again; Linux and macOS rename
    ///     the source name relative to the folder descriptor, so the caller confirms afterwards that the destination is
    ///     the source entry. A destination another process holds open is replaced on Linux and macOS, and the holder
    ///     keeps the replaced file; on Windows it is replaced only when every holder shares deletion (the holders keep the
    ///     replaced file), and otherwise the call fails and the destination is unchanged.
    /// </remarks>
    /// <param name="folder">The open folder that holds both names.</param>
    /// <param name="source">The open handle of the source entry (a file created with <see cref="CreateFile"/>).</param>
    /// <param name="sourceName">The source entry's name in the folder.</param>
    /// <param name="destinationName">The name to replace.</param>
    /// <exception cref="UnauthorizedAccessException">
    ///     Thrown when the operating system denies the change, for example a read-only destination on Windows or, on a
    ///     Windows file system without the POSIX-semantics rename, a destination held open by any other process.
    /// </exception>
    /// <exception cref="IOException">
    ///     Thrown for other operating-system errors, for example a folder at the destination or, on Windows, a
    ///     destination that another process holds open without sharing deletion (a sharing violation, error 32).
    /// </exception>
    void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName);

    /// <summary>
    ///     Moves one name, a file, a folder, or a link as the link itself, from one open folder to another (or to
    ///     another name of the same folder) in one step, relative to both folders.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The rename is made by the operating system on the two held folders and the two single names, so neither
    ///         folder's own name (or any name above it) is ever resolved again: a folder swapped for a link after it was
    ///         reached redirects nothing. A link at either name is never followed: a link source is moved as the link, and
    ///         a link at the destination is replaced as a name when <paramref name="replacing"/> is set. When
    ///         <paramref name="replacing"/> is not set the call is an exclusive move: the destination is never replaced, also
    ///         not by an entry created after the caller looked, and there is no check-then-rename fallback. Linux uses
    ///         <c>renameat2</c> with <c>RENAME_NOREPLACE</c> (through <c>syscall</c>, no library wrapper is needed), macOS
    ///         <c>renameatx_np</c> with <c>RENAME_EXCL</c>, and both use plain <c>renameat</c> for a replacement; a file system
    ///         that does not support the exclusive flag fails the call with an <see cref="IOException"/> and nothing is moved.
    ///         Windows opens the source relative to <paramref name="sourceFolder"/> with delete access and without following
    ///         it, compares the kind, identity, and (for a file) link count of the opened entry with
    ///         <paramref name="expectedSource"/> (a different entry is <see cref="ChangeStatus.Changed"/>, decided on the
    ///         very handle that is renamed), reads the destination name again when replacing, and renames that handle with
    ///         <c>FileRenameInformationEx</c> (<c>POSIX_SEMANTICS</c>, plus <c>REPLACE_IF_EXISTS</c> when replacing) and
    ///         <paramref name="destinationFolder"/> as the root directory of the new name. Linux and macOS name the source
    ///         entry (POSIX has no rename by descriptor), so they read the source name, and when replacing the destination
    ///         name, again immediately before the rename and report <see cref="ChangeStatus.Changed"/> for a difference;
    ///         the window between that read and the rename remains (threat model R32), and the caller confirms afterwards
    ///         that the destination is the source entry; the name-based fallback cannot, and is reduced.
    ///     </para>
    ///     <para>
    ///         A folder is never allowed to replace anything, and a file never replaces a folder: the caller passes
    ///         <paramref name="replacing"/> only for a destination it read as a file or a link name, and the operating system
    ///         refuses the rest (<see cref="ChangeStatus.Exists"/>). A move between mounted file systems is never copied:
    ///         <see cref="ChangeStatus.CrossDevice"/>. The destination being replaced is re-read on every platform
    ///         immediately before the rename and is not held (holding it open without delete sharing would make the
    ///         replacing rename itself fail), so a replacement narrows, and does not close, the window on the destination
    ///         (threat model R32).
    ///     </para>
    /// </remarks>
    /// <param name="sourceFolder">The open folder that holds the source name.</param>
    /// <param name="sourceName">A single name without separators.</param>
    /// <param name="destinationFolder">The open folder that holds, or will hold, the destination name.</param>
    /// <param name="destinationName">A single name without separators.</param>
    /// <param name="expectedSource">The metadata of the entry the caller decided on at the source name.</param>
    /// <param name="replacing">
    ///     The metadata of the existing destination entry the caller decided to replace as a name, or <see langword="null"/>
    ///     for an exclusive move, which never replaces anything.
    /// </param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/>; <see cref="ChangeStatus.Exists"/> (an entry has the destination name and the move
    ///     is exclusive, or the source is a folder and the destination is not free, or the destination is a folder, which a
    ///     move never replaces); <see cref="ChangeStatus.NotFound"/> (the source name or a folder is gone);
    ///     <see cref="ChangeStatus.CrossDevice"/> (the two folders are on different mounted file systems);
    ///     <see cref="ChangeStatus.InvalidTarget"/> (a folder moved into its own subtree); <see cref="ChangeStatus.Changed"/>
    ///     (the source name holds another entry than <paramref name="expectedSource"/>, or the destination being replaced
    ///     is gone or is another entry than <paramref name="replacing"/>); or
    ///     <see cref="ChangeStatus.AccessDenied"/>; nothing is moved unless the status is <see cref="ChangeStatus.Done"/>.
    /// </returns>
    /// <exception cref="IOException">
    ///     Thrown for other operating-system errors, for example a file system without the exclusive rename or, on Windows, a
    ///     sharing violation (a source, or a folder, that another process holds open without sharing deletion); a folder
    ///     with a file open inside it is denied by the system (<see cref="ChangeStatus.AccessDenied"/>).
    /// </exception>
    ChangeStatus MoveName(
        FsHandle sourceFolder,
        string sourceName,
        FsHandle destinationFolder,
        string destinationName,
        ChildMetadata expectedSource,
        ChildMetadata? replacing);

    /// <summary>
    ///     Flushes the content and metadata of an open file to storage.
    /// </summary>
    /// <remarks>
    ///     A durable atomic write flushes its temporary file before the rename publishes it, so a power loss or an
    ///     operating-system crash never leaves the destination naming an empty or partial file. Every implementation uses
    ///     <c>RandomAccess.FlushToDisk</c>: <c>FlushFileBuffers</c> on Windows, <c>fsync</c> on Linux, and
    ///     <c>fcntl(F_FULLFSYNC)</c> on macOS (falling back to <c>fsync</c> where the file system refuses it). It is a
    ///     primitive, not a call on the handle, so tests observe when it happens.
    /// </remarks>
    /// <param name="file">The open file; it must hold a native file handle.</param>
    /// <exception cref="InvalidOperationException">Thrown when the handle holds no native file handle.</exception>
    /// <exception cref="IOException">Thrown when the flush fails, for example on a full disk or a failing device.</exception>
    void FlushFile(FsHandle file);

    /// <summary>
    ///     Flushes the entries of an open folder (the names it holds) to storage.
    /// </summary>
    /// <remarks>
    ///     A rename or a creation changes the folder, not the file, so on Linux and macOS a durable write flushes the
    ///     folder after the rename (and the parent of every folder it created), or a power loss can lose the new name. Linux
    ///     calls <c>fsync</c> on the folder descriptor (retried on <c>EINTR</c>; <c>EINVAL</c>, <c>ENOTSUP</c>/<c>EOPNOTSUPP</c>,
    ///     and <c>ENOSYS</c>, a file system that cannot flush folders, are ignored); macOS calls <c>fcntl(F_FULLFSYNC)</c>
    ///     and falls back to <c>fsync</c>, as .NET does
    ///     for files. Windows has no supported way for a standard user to flush a folder (<c>FlushFileBuffers</c> on a
    ///     folder needs write access to it, and on the volume administrator rights); NTFS and ReFS journal the rename, so
    ///     its implementation does nothing, and so does the name-based fallback, which cannot open a folder as a file.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <exception cref="IOException">Thrown when the operating system reports a failure other than those ignored.</exception>
    void FlushFolder(FsHandle folder);

    /// <summary>
    ///     Removes one name from an open folder without following it: a link is removed as the link, never its target.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/>, <see cref="ChangeStatus.NotFound"/>, <see cref="ChangeStatus.IsFolder"/>
    ///     (the name is a folder that is not a link; nothing was removed), or <see cref="ChangeStatus.AccessDenied"/>.
    /// </returns>
    /// <exception cref="IOException">Thrown for other operating-system errors, for example a sharing violation.</exception>
    ChangeStatus DeleteChild(FsHandle folder, string name);

    /// <summary>
    ///     Removes one name from an open folder without following it, only while it still holds the entry the caller
    ///     decided on: the removal of a deletion that was decided from the name's metadata.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The caller read the name's metadata with <see cref="StatChild"/> and decided on it (the kind, the link count,
    ///         and, for a root, the identity), so the entry removed must be that one. Windows opens the name relative to the
    ///         folder with <c>DELETE</c> and <c>FILE_OPEN_REPARSE_POINT</c> without sharing deletion, so after the open no
    ///         one can rename or remove the name, reads the kind, identity, and link count of that very handle, and marks
    ///         that same handle for deletion only when they are those of <paramref name="expected"/>: the decision is
    ///         verified on the handle that is deleted. Linux and macOS have no deletion by descriptor: the name's metadata is
    ///         read with <c>fstatat</c> and <c>AT_SYMLINK_NOFOLLOW</c> immediately before <c>unlinkat</c> and must show the
    ///         same kind, identity, and (for a file) link count; the window between those two calls remains and is
    ///         documented (threat model R30). The name-based fallback deletes by path without a re-check (reduced
    ///         guarantees, R11).
    ///     </para>
    ///     <para>
    ///         A difference is <see cref="ChangeStatus.Changed"/> and nothing is removed. A folder that is not a link is
    ///         never removed: <see cref="ChangeStatus.IsFolder"/> (Windows), or <see cref="ChangeStatus.Changed"/> where the
    ///         name held another entry when it was read (POSIX).
    ///     </para>
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <param name="expected">The metadata of the entry the caller decided on at the name.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/>, <see cref="ChangeStatus.NotFound"/>, <see cref="ChangeStatus.Changed"/> (the name
    ///     holds another entry than <paramref name="expected"/>), <see cref="ChangeStatus.IsFolder"/> (the name is a folder
    ///     that is not a link), or <see cref="ChangeStatus.AccessDenied"/>; nothing is removed unless the status is
    ///     <see cref="ChangeStatus.Done"/>.
    /// </returns>
    /// <exception cref="IOException">Thrown for other operating-system errors, for example a sharing violation.</exception>
    ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected);

    /// <summary>
    ///     Removes one name of a tree being deleted: a file, a link (as the link, never its target), or an empty folder.
    /// </summary>
    /// <remarks>
    ///     The tree deleter's single removal step. Unlike <see cref="DeleteChild"/> it removes an empty folder that is
    ///     not a link, and on Windows it removes a read-only file too (the read-only attribute is ignored by the
    ///     deletion), because only entries inside the tree being deleted are touched and nothing is followed.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/>, <see cref="ChangeStatus.NotFound"/>, <see cref="ChangeStatus.IsFolder"/>
    ///     (the name is a folder that still has entries; nothing was removed), or
    ///     <see cref="ChangeStatus.AccessDenied"/>.
    /// </returns>
    /// <exception cref="IOException">Thrown for other operating-system errors, for example a sharing violation.</exception>
    ChangeStatus DeleteTreeEntry(FsHandle folder, string name);

    /// <summary>
    ///     Removes one name from an open folder only when it is a folder that is not a link and has no entries.
    /// </summary>
    /// <remarks>
    ///     The safe non-recursive deletion of an empty folder. The decision is made by the operating system on the entry
    ///     itself, in the same step as the removal: Linux and macOS remove the name with <c>unlinkat</c> and
    ///     <c>AT_REMOVEDIR</c>, which never follows a link and fails for a folder with entries; Windows opens the name
    ///     relative to the folder with <c>DELETE</c> and <c>FILE_OPEN_REPARSE_POINT</c>, classifies the opened entry, and
    ///     marks that same handle for deletion, which the system refuses for a folder with entries. A symbolic link or
    ///     junction at the name is never removed and never followed. Unlike <see cref="DeleteTreeEntry"/> the read-only
    ///     attribute is not ignored.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/>, <see cref="ChangeStatus.NotFound"/>, <see cref="ChangeStatus.Link"/> (the name
    ///     is a symbolic link or junction), <see cref="ChangeStatus.NotFolder"/> (the name is a file or another entry that
    ///     is not a folder), <see cref="ChangeStatus.NotEmpty"/> (the folder has entries), or
    ///     <see cref="ChangeStatus.AccessDenied"/>; nothing is removed unless the status is <see cref="ChangeStatus.Done"/>.
    /// </returns>
    /// <exception cref="IOException">
    ///     Thrown for other operating-system errors, for example a sharing violation on Windows or a mount point
    ///     (<c>EBUSY</c>) on Linux and macOS.
    /// </exception>
    ChangeStatus DeleteEmptyFolder(FsHandle folder, string name);

    /// <summary>
    ///     Removes a name from an open folder only while it still holds an entry the caller opened and inspected.
    /// </summary>
    /// <remarks>
    ///     The last step of a conditional deletion: <paramref name="entry"/> was opened relative to
    ///     <paramref name="folder"/> with <see cref="OpenIntent.DeleteFile"/>, inspected, and found unchanged (its facts
    ///     are <paramref name="expected"/>). Windows marks <paramref name="entry"/> itself for deletion, and the name is
    ///     removed when that handle is closed; the handle has
    ///     shared only reading since it was opened, so no other process could write, rename, or delete the file in
    ///     between, and the name still holds it. Linux and macOS have no deletion by descriptor: the name's metadata is
    ///     read with <c>fstatat</c> and <c>AT_SYMLINK_NOFOLLOW</c> and must show the same device, inode, size, change and
    ///     modification times, and link count as <paramref name="expected"/> immediately before <c>unlinkat</c> removes
    ///     the name (the remaining window between the two calls is threat model R23). The name-based fallback compares the
    ///     identity derived from the path and deletes by path.
    /// </remarks>
    /// <param name="folder">The open folder that holds the name.</param>
    /// <param name="name">A single name without separators.</param>
    /// <param name="entry">The open handle of the inspected file, opened with <see cref="OpenIntent.DeleteFile"/>.</param>
    /// <param name="expected">The facts of <paramref name="entry"/> after the inspection.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/>, <see cref="ChangeStatus.Changed"/> (the name holds another entry or the file
    ///     changed), <see cref="ChangeStatus.NotFound"/>, or <see cref="ChangeStatus.AccessDenied"/>; nothing is removed
    ///     unless the status is <see cref="ChangeStatus.Done"/>.
    /// </returns>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected);

    /// <summary>
    ///     Reads the permission bits of an open entry on Linux and macOS.
    /// </summary>
    /// <param name="handle">The open handle.</param>
    /// <returns>The permission bits, or <see langword="null"/> on Windows, which uses access-control lists.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors.</exception>
    UnixFileMode? GetPermissions(FsHandle handle);

    /// <summary>
    ///     Sets the permission bits of an open entry on Linux and macOS; does nothing on Windows.
    /// </summary>
    /// <param name="handle">The open handle.</param>
    /// <param name="mode">The permission bits.</param>
    /// <exception cref="IOException">Thrown for operating-system errors.</exception>
    void SetPermissions(FsHandle handle, UnixFileMode mode);

    /// <summary>
    ///     Reads the kind, identity, permission bits, and link count of a name in an open folder without opening the entry
    ///     for reading and without following a link at the name.
    /// </summary>
    /// <remarks>
    ///     An output's destination is inspected before it is replaced and confirmed after: opening it for reading would
    ///     fail for a file the process may not read (mode 0200 or 0000) and make it look like a new name, so its
    ///     permissions would be lost. Linux and macOS read the name's metadata with <c>fstatat</c> and
    ///     <c>AT_SYMLINK_NOFOLLOW</c>, which needs only search permission on the folder; Windows opens the name with
    ///     <c>FILE_READ_ATTRIBUTES</c> only, which no sharing mode refuses. The link count lets a write refuse a
    ///     hard-linked destination as a read does; the name-based fallback cannot read it and reports one.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>
    ///     The metadata of the entry the name holds (a link is reported as <see cref="EntryKind.Link"/>, never followed),
    ///     or <see langword="null"/> when the name does not exist.
    /// </returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies reading the metadata.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    ChildMetadata? StatChild(FsHandle folder, string name);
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
    ///     Opens a write-only stream over the entry, transferring ownership of the native handle to the stream.
    /// </summary>
    /// <remarks>
    ///     Used for a file created exclusively, whose handle the caller receives as a stream; the stream writes the
    ///     entry this handle refers to, not whatever its name names now. After this call the handle must not be used.
    /// </remarks>
    /// <returns>A buffered stream positioned at the start of the file; disposing it closes the handle.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the handle holds no native handle.</exception>
    public Stream OpenWriteStream()
    {
        if (Native is null)
        {
            throw new InvalidOperationException("The handle has no native file handle to write to.");
        }

        IsDisposed = true;
        return new FileStream(Native, FileAccess.Write);
    }

    /// <summary>
    ///     Writes the whole content at the start of the entry through the handle.
    /// </summary>
    /// <remarks>
    ///     Used for the temporary file of an atomic replace before its name replaces the destination: writing through
    ///     the handle never resolves a name. The content is not flushed here; a durable write flushes it with
    ///     <see cref="IFileSystemPrimitives.FlushFile"/> before the rename publishes it, so a crash never leaves a renamed
    ///     but empty output.
    /// </remarks>
    /// <param name="content">The content.</param>
    /// <exception cref="InvalidOperationException">Thrown when the handle holds no native handle.</exception>
    /// <exception cref="IOException">Thrown when writing fails, for example on a full disk.</exception>
    public void Write(ReadOnlySpan<byte> content)
    {
        if (Native is null)
        {
            throw new InvalidOperationException("The handle has no native file handle to write to.");
        }

        RandomAccess.Write(Native, content, fileOffset: 0);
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
///     The outcome of creating a file relative to a folder.
/// </summary>
/// <param name="Handle">The open handle of the new file when <paramref name="Status"/> is <see cref="ChangeStatus.Done"/>.</param>
/// <param name="Status">What happened.</param>
internal readonly record struct CreateResult(FsHandle? Handle, ChangeStatus Status);

/// <summary>
///     What happened when a name in a folder was created or removed.
/// </summary>
internal enum ChangeStatus
{
    /// <summary>The change was made.</summary>
    Done,

    /// <summary>An entry, possibly a link, already has the name; nothing was created.</summary>
    Exists,

    /// <summary>The name, or the folder, does not exist.</summary>
    NotFound,

    /// <summary>The name is a folder that is not a link; nothing was removed.</summary>
    IsFolder,

    /// <summary>The operating system denied the change.</summary>
    AccessDenied,

    /// <summary>The name is a symbolic link or junction; it was neither removed nor followed.</summary>
    Link,

    /// <summary>A folder was required and the name is not one; nothing was removed.</summary>
    NotFolder,

    /// <summary>The name is a folder that still has entries; nothing was removed.</summary>
    NotEmpty,

    /// <summary>The name no longer holds the expected entry, or the entry changed; nothing was removed.</summary>
    Changed,

    /// <summary>The two folders of a move are on different mounted file systems; nothing was moved (never copied).</summary>
    CrossDevice,

    /// <summary>A folder cannot be moved to the place asked for, for example into its own subtree; nothing was moved.</summary>
    InvalidTarget,
}

/// <summary>
///     The permissions a new file is created with on Linux and macOS.
/// </summary>
internal enum CreatePermissions
{
    /// <summary>The default permissions of a new file (read and write for everyone, reduced by the umask).</summary>
    Default,

    /// <summary>Read and write for the owner only, for a temporary file that will receive another file's permissions.</summary>
    OwnerOnly,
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

    /// <summary>
    ///     Inspect a regular file and then delete it through the same handle (see
    ///     <see cref="IFileSystemPrimitives.DeleteOpened"/>): Windows opens it with read and delete access, sharing reading
    ///     only, so no other process can write, rename, or delete it while it is held, and never opens a folder with delete
    ///     access; Linux and macOS open it read-only.
    /// </summary>
    DeleteFile,
}

/// <summary>
///     The kind of a file-system entry.
/// </summary>
/// <remarks>
///     Reported by scope listings and metadata queries; a link is reported as a link and never resolved. Values may be
///     added; existing values are never renumbered or removed.
/// </remarks>
public enum EntryKind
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

    /// <summary>
    ///     Gets the length of the entry in bytes (zero for a folder when the platform reports none).
    /// </summary>
    public long Length { get; init; }

    /// <summary>
    ///     Gets the time the entry's content was last written, in UTC.
    /// </summary>
    public DateTime LastWriteTimeUtc { get; init; }

    /// <summary>
    ///     Gets the time the entry's content was last modified in nanoseconds since the epoch (the inode modification
    ///     time on Linux and macOS), or zero when the platform does not report one.
    /// </summary>
    /// <remarks>
    ///     Kept at full precision, unlike <see cref="LastWriteTimeUtc"/>, so a conditional deletion can require the
    ///     modification time of the name it removes to equal, to the nanosecond, the time of the file it inspected.
    /// </remarks>
    public long ModifyStamp { get; init; }
}

/// <summary>
///     The metadata of a name in a folder, read without opening the entry for reading and without following a link.
/// </summary>
/// <param name="Kind">The kind of the entry the name holds; a link is <see cref="EntryKind.Link"/>.</param>
/// <param name="Identity">
///     The file-system identity of the entry, equal to the identity <see cref="IFileSystemPrimitives.GetInfo"/> reports
///     for a handle of it (the name-based fallback derives it from the real path and reports none for a link).
/// </param>
/// <param name="Permissions">The permission bits on Linux and macOS; <see langword="null"/> on Windows.</param>
/// <param name="LinkCount">
///     The number of names the entry has (its hard link count); one for a link, a folder's own count is not meaningful
///     here, and the name-based fallback cannot read it and reports one (threat model R11).
/// </param>
internal sealed record ChildMetadata(EntryKind Kind, FileIdentity Identity, UnixFileMode? Permissions, long LinkCount)
{
    /// <summary>
    ///     Decides whether a later reading of a name shows the entry this reading showed: the same kind and identity and,
    ///     for a file, the same number of names.
    /// </summary>
    /// <remarks>
    ///     The check an operation repeats immediately before it changes a name that it decided on. A folder's own link
    ///     count changes legitimately (a folder gains one for every sub-folder), so it is not compared; a link and a
    ///     special file are compared by kind and identity. Any difference is conservative: the caller reports
    ///     <see cref="ChangeStatus.Changed"/>, which is safe and can be retried.
    /// </remarks>
    /// <param name="current">The later reading, or <see langword="null"/> when the name no longer exists.</param>
    /// <returns>True when <paramref name="current"/> is the same entry in the same state.</returns>
    public bool StillHolds(ChildMetadata? current) =>
        current is not null && StillHolds(current.Kind, current.Identity, current.LinkCount);

    /// <summary>
    ///     Decides whether the kind, identity, and link count of an entry are those of this reading.
    /// </summary>
    /// <param name="kind">The kind of the entry now.</param>
    /// <param name="identity">The identity of the entry now.</param>
    /// <param name="linkCount">The link count of the entry now.</param>
    /// <returns>True when the kind and identity are equal and, for a file, the link count is too.</returns>
    public bool StillHolds(EntryKind kind, FileIdentity identity, long linkCount) =>
        kind == Kind && identity == Identity && (Kind != EntryKind.File || linkCount == LinkCount);
}

/// <summary>
///     One entry of a folder listing.
/// </summary>
/// <param name="Name">The entry's name.</param>
/// <param name="Kind">The entry's kind; a link is reported as <see cref="EntryKind.Link"/>, never followed.</param>
internal sealed record DirectoryEntry(string Name, EntryKind Kind)
{
    /// <summary>
    ///     Gets a value indicating whether classifying the entry reached a file system other than the listed folder's.
    /// </summary>
    /// <remarks>
    ///     Set only for an entry whose kind the folder does not record (<c>DT_UNKNOWN</c>) and whose metadata, read
    ///     without opening it, reports another device than the folder: a mount point. Such a mount was reached without
    ///     a locality decision, so the policy decides on it before reporting the listing.
    /// </remarks>
    public bool OtherFileSystem { get; init; }
}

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

    /// <summary>Create exclusively beneath a folder handle, files and folders, without following links.</summary>
    RelativeCreate = 16,

    /// <summary>Replace a name beneath a folder handle with another entry of the same folder in one step.</summary>
    RelativeReplace = 32,

    /// <summary>Delete one name beneath a folder handle without following it.</summary>
    RelativeDelete = 64,

    /// <summary>The kernel fast path passed its probe (openat2 on Linux, O_NOFOLLOW_ANY on macOS); performance only.</summary>
    KernelResolve = 128,

    /// <summary>Report the identifier of the mount that holds the entry of a handle (see <see cref="IFileSystemPrimitives.GetMountId"/>).</summary>
    HandleMount = 256,

    /// <summary>
    ///     Every operation a contained read needs: without the real path of a handle, containment of an opened entry
    ///     cannot be verified, and without the mount of a handle a mount inside a root cannot be detected, so a
    ///     platform that cannot report them fails closed when a contained scope is created.
    /// </summary>
    RaceSafeRead = NoFollowOpen | HandleRealPath | HandleIdentity | HandleEnumeration | HandleMount,

    /// <summary>
    ///     Every operation a contained scope needs, including creating, replacing, and deleting: a platform that lacks
    ///     any of them fails closed when a contained scope is created.
    /// </summary>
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
    ///     Flushes an open file's content and metadata to storage through its native handle, the shared
    ///     <see cref="IFileSystemPrimitives.FlushFile"/> of every implementation.
    /// </summary>
    /// <remarks>
    ///     <c>RandomAccess.FlushToDisk</c> calls <c>FlushFileBuffers</c> on Windows, <c>fsync</c> on Linux, and
    ///     <c>fcntl(F_FULLFSYNC)</c> with an <c>fsync</c> fallback on macOS.
    /// </remarks>
    /// <param name="file">The open file.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="file"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the handle holds no native file handle.</exception>
    /// <exception cref="IOException">Thrown when the flush fails.</exception>
    public static void FlushToDisk(FsHandle file)
    {
        ArgumentNullException.ThrowIfNull(file);
        RandomAccess.FlushToDisk(file.Native ?? throw new InvalidOperationException("The handle has no native file handle to flush."));
    }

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
