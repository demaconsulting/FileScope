using System.Security.Cryptography;

namespace DemaConsulting.FileScope;

/// <summary>
///     Writes outputs atomically, creates files exclusively, deletes single entries (a file or link, an empty folder, or
///     a file the caller's inspection accepts), and removes stale temporary files of its own pattern, every change
///     relative to the verified folder handle of the target.
/// </summary>
/// <remarks>
///     Writing a file in place writes through a symbolic link or a hard link at its name into whatever file that link
///     names, and a run killed midway leaves a truncated output. An output is therefore written to a new temporary file
///     created exclusively in the destination folder, flushed to storage (with <see cref="Durability.Durable"/>, the
///     default), and then renamed over the destination name in one step, after which the folder itself is flushed where
///     the platform allows it, so no file is ever written in place and a hard link at the destination only has its name
///     replaced. What a symbolic link or junction at the written name means is the scope's link mode (decision C13): the
///     follow mode replaces the name, the block mode refuses it, and the within mode replaces the link's target, which
///     must lie under a folder root, in the target's own folder, so the link stays
///     (<see cref="ParentWalker.ReachWriteTarget"/>). With <see cref="Durability.Relaxed"/> nothing is flushed and the
///     replacement is still one step. Every
///     step is relative to the folder handle that <see cref="ParentWalker"/> verified, so no name is resolved by path
///     after the decision. Decisions are returned, not thrown; operating-system errors that are not decisions propagate.
///     Thread-safe while the scope's root set is open; concurrent writes of one destination each replace it whole.
///     <see cref="OpenReplace"/> applies the same destination handling at open time, for an output written entry by
///     entry. When durable, it and <see cref="CreateNew"/> flush the folder after their change too, so the name survives
///     a power loss; their content is the caller's to flush. <see cref="CreateNew"/> never follows a link: it refuses
///     any existing entry, a link included.
/// </remarks>
internal sealed class OutputWriter
{
    /// <summary>
    ///     The text every temporary name starts with: a dot (hidden on Linux and macOS) and the library's mark.
    /// </summary>
    /// <remarks>
    ///     Part of the stable temporary-name contract <c>.fs-&lt;12 lowercase hex digits&gt;.tmp</c> (from 0.2.0): the
    ///     names are generated and recognized from these constants only, so a cleanup always matches what a write
    ///     creates.
    /// </remarks>
    internal const string TemporaryPrefix = ".fs-";

    /// <summary>The text every temporary name ends with.</summary>
    internal const string TemporarySuffix = ".tmp";

    /// <summary>How many lowercase hexadecimal digits of randomness a temporary name carries (48 bits).</summary>
    internal const int TemporaryDigits = 12;

    /// <summary>How many temporary names are tried when a randomly chosen one already exists.</summary>
    private const int MaxTemporaryAttempts = 8;

    /// <summary>
    ///     The setuid, setgid, and sticky bits, which a replaced file's permissions never carry to the new file.
    /// </summary>
    private const UnixFileMode SpecialBits = UnixFileMode.SetUser | UnixFileMode.SetGroup | UnixFileMode.StickyBit;

    /// <summary>
    ///     The Windows error code of a sharing violation (ERROR_SHARING_VIOLATION), carried in the low word of the
    ///     <see cref="Exception.HResult"/> of the <see cref="IOException"/> for a name another handle holds open.
    /// </summary>
    private const int ErrorSharingViolation = 32;

    /// <summary>The fix of a move between mounted file systems.</summary>
    private const string MountCrossingHint =
        "a move never copies between mounted file systems; copy the content to the destination, then delete the original";

    /// <summary>The fix of a folder moved into itself, or onto a file system without the exclusive rename.</summary>
    private const string InvalidTargetHint =
        "a folder cannot be moved into itself or its own subtree, and the file system must support an exclusive rename";

    /// <summary>
    ///     Initializes a new instance of the <see cref="OutputWriter"/> class.
    /// </summary>
    /// <param name="parents">The unit that reaches the verified folder of a target.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="parents"/> is null.</exception>
    public OutputWriter(ParentWalker parents)
    {
        ArgumentNullException.ThrowIfNull(parents);
        Parents = parents;
    }

    /// <summary>
    ///     Gets the unit that reaches the verified folder of a target.
    /// </summary>
    public ParentWalker Parents { get; }

    /// <summary>
    ///     Gets the primitives of the scope.
    /// </summary>
    private IFileSystemPrimitives Primitives => Parents.Walker.Roots.Primitives;

    /// <summary>
    ///     Gets a value indicating whether a replacement is confirmed by identity: where opened names are not pinned
    ///     (POSIX renames by name) and the primitives read identity from a handle. The name-based fallback derives
    ///     identity from the path, so a renamed file never keeps its identity and nothing could be confirmed; its
    ///     contained writes are already reported as reduced.
    /// </summary>
    private bool ConfirmsReplacement =>
        !Primitives.OpenedNamesPinned &&
        (Primitives.Capabilities & PrimitiveCapabilities.HandleIdentity) != 0;

    /// <summary>
    ///     Gets a value indicating whether atomic writes flush the content before and the folder after the replacement
    ///     (<see cref="Durability.Durable"/>), rather than nothing (<see cref="Durability.Relaxed"/>).
    /// </summary>
    private bool Durable => Parents.Durability == Durability.Durable;

    /// <summary>
    ///     Gets the fix reported when a deletion that never removes a link finds one at the name: no link mode makes it
    ///     follow or remove the link, so the default fix of <see cref="PathFault.LinkRefused"/> would mislead. Where
    ///     <see cref="Delete"/> removes the link as a name (the within and follow modes) it says so; the block mode never
    ///     touches a link, so there it says what the block mode means.
    /// </summary>
    private string LinkAtNameHint =>
        Parents.Walker.Roots.Mode == LinkMode.Block
            ? "the block mode never touches a link; in the within or follow link mode, use Delete to remove the link itself"
            : "use Delete to remove the link itself";

    /// <summary>
    ///     Writes an output file atomically, creating its missing folders.
    /// </summary>
    /// <remarks>
    ///     In order: reach the destination folder with missing folders created and resolve a link at the destination name
    ///     by the scope's link mode (<see cref="ParentWalker.ReachWriteTarget"/>: refused at Block, the target's folder
    ///     and name at Within, the name itself at Follow); refuse a folder or a special file at the
    ///     destination (<see cref="PathFault.NotRegularFile"/>) and, in the contained modes, a hard-linked file unless
    ///     the scope allows hard links (<see cref="PathFault.HardLinkRefused"/>), keeping the permissions of a regular file there on Linux
    ///     and macOS, except the setuid, setgid, and sticky bits, which are cleared, read from the name's metadata without
    ///     opening it, so they are kept even for a file the process may
    ///     not read; create a temporary file of the stable pattern <c>.fs-&lt;12 lowercase hex digits&gt;.tmp</c> (see
    ///     <see cref="IsTemporaryName"/>) exclusively in the folder (owner-only when it will
    ///     receive the destination's permissions); write the content through its handle; apply the kept permissions; when
    ///     durable, flush the file (<see cref="IFileSystemPrimitives.FlushFile"/>), so the flush covers the content and the
    ///     kept mode; replace the destination name with the temporary name in one step; when durable, flush the folder
    ///     (<see cref="IFileSystemPrimitives.FlushFolder"/>, a no-op on Windows and the name-based fallback); and, where
    ///     opened names are not
    ///     pinned and identities come from handles, confirm from the destination name's metadata, without following a
    ///     link, that it now holds the written file. On any
    ///     failure before the replacement the temporary name is removed. The file is never written in place: a hard link
    ///     (allowed) only has its name replaced and its other names keep the old content, and a link at the Within
    ///     destination stays while its target is replaced; the temporary file is in the target's folder, which needs
    ///     write access.
    /// </remarks>
    /// <param name="path">The destination as the caller wrote it. Must not be null.</param>
    /// <param name="content">The complete new content.</param>
    /// <param name="refuseReduced">True to refuse a write whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     The allowed decision, marked <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder ran with
    ///     reduced guarantees; or the refusal. <see cref="PathFault.Changed"/> when the folder vanished during the write or
    ///     the destination, after the replacement, is not the written file (another writer of the folder replaced it) where
    ///     the replacement is confirmed;
    ///     <see cref="PathFault.NetworkRefused"/> when <paramref name="refuseReduced"/> is set and reaching the folder ran
    ///     with reduced guarantees, in which case no change is made.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">
    ///     Thrown when the operating system denies a step, including reading the metadata of an existing destination, in
    ///     which case nothing is created or replaced, and, on Windows, replacing a read-only destination or, on a file
    ///     system without the POSIX-semantics rename, a destination held open by another process.
    /// </exception>
    /// <exception cref="IOException">
    ///     Thrown for operating-system errors that are not decisions, for example a full disk or, on Windows, a destination
    ///     that another process holds open without sharing deletion (a sharing violation, error 32); the destination is
    ///     then unchanged. A destination held by a process that shares deletion, and any held destination on Linux and
    ///     macOS, is replaced, and its holders keep the replaced file. A failure of the folder flush after the replacement
    ///     propagates too: the destination was then replaced, but its durability could not be confirmed.
    /// </exception>
    public PathDecision WriteFile(string path, ReadOnlySpan<byte> content, bool refuseReduced)
    {
        using var parent = Parents.ReachWriteTarget(path, createMissing: true, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return parent.Decision;
        }

        var folder = parent.Folder!;

        // A regular file at the destination is replaced keeping its permissions (less the setuid, setgid, and sticky
        // bits); a folder or special file is refused
        var (destination, permissions) = InspectDestination(folder, parent.Name, path);
        if (!destination.IsAllowed)
        {
            return destination;
        }

        var (temporary, temporaryName, created) = CreateTemporary(folder, permissions is null ? CreatePermissions.Default : CreatePermissions.OwnerOnly, path);
        if (temporary is null)
        {
            return created;
        }

        using (temporary)
        {
            var confirm = ConfirmsReplacement;
            FileIdentity identity = default;
            try
            {
                // Write, apply the kept permissions, and for a durable write flush, before publishing, so the destination
                // never names a partial file and the flush also covers the kept mode
                temporary.Write(content);
                if (permissions is { } mode)
                {
                    Primitives.SetPermissions(temporary, mode);
                }

                if (Durable)
                {
                    Primitives.FlushFile(temporary);
                }

                if (confirm)
                {
                    identity = Primitives.GetInfo(temporary).Identity;
                }

                Primitives.ReplaceName(folder, temporary, temporaryName, parent.Name);
            }
            catch
            {
                // Close the temporary file first: Windows cannot remove a name that is still held without delete sharing
                temporary.Dispose();
                RemoveTemporary(folder, temporaryName);
                throw;
            }

            // A durable write flushes the folder too, so the replacement survives a power loss (a no-op on Windows)
            if (Durable)
            {
                Primitives.FlushFolder(folder);
            }

            // POSIX renames by name: confirm that the destination is the file written, not an entry swapped in for the
            // temporary name by another writer of the same folder. The name-based fallback derives identity from the
            // path, so a renamed file cannot keep it; there the confirmation is skipped, and contained writes are
            // already reported as reduced
            if (confirm && !NameIs(folder, parent.Name, identity))
            {
                return PathDecision.Refuse(PathFault.Changed, path);
            }
        }

        return PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Opens a streaming atomic write: a temporary file next to the destination whose publication is a later,
    ///     separate step.
    /// </summary>
    /// <remarks>
    ///     The same steps as <see cref="WriteFile"/> up to the temporary file (reach the folder with missing folders
    ///     created, refuse a folder or special file at the destination, keep an existing file's permissions on Linux and
    ///     macOS, create a temporary file of the stable pattern exclusively), but the content arrives through the returned
    ///     stream and
    ///     <see cref="AtomicWriteStream.Commit"/> performs the remaining steps (see <see cref="Publish"/>). The stream
    ///     owns the verified folder handle and the temporary file's handle until it is committed or disposed.
    /// </remarks>
    /// <param name="path">The destination as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse a write whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     The stream with the allowed decision (marked <see cref="PathDecision.ReducedGuarantees"/> when reaching the
    ///     folder ran with reduced guarantees); or no stream with the refusal, with nothing created.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public (AtomicWriteStream? Stream, PathDecision Decision) OpenWriteAtomic(string path, bool refuseReduced)
    {
        var parent = Parents.ReachWriteTarget(path, createMissing: true, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return (null, parent.Decision);
        }

        var folder = parent.Folder!;
        try
        {
            var (destination, permissions) = InspectDestination(folder, parent.Name, path);
            if (!destination.IsAllowed)
            {
                folder.Dispose();
                return (null, destination);
            }

            var (temporary, temporaryName, created) = CreateTemporary(folder, permissions is null ? CreatePermissions.Default : CreatePermissions.OwnerOnly, path);
            if (temporary is null)
            {
                folder.Dispose();
                return (null, created);
            }

            // The stream owns the folder and the temporary file from here
            var stream = new AtomicWriteStream(this, folder, temporary, temporaryName, parent.Name, permissions, path, parent.Decision.ReducedGuarantees);
            return (stream, PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees));
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Replaces the destination with a new, empty file at open time and returns a stream that writes it.
    /// </summary>
    /// <remarks>
    ///     The destination handling of <see cref="WriteFile"/> without the content and the later commit: reach the folder
    ///     with missing folders created; refuse a folder or special file at the destination
    ///     (<see cref="PathFault.NotRegularFile"/>), keeping the permissions of a regular file there on Linux and macOS
    ///     (less the setuid, setgid, and sticky bits); create a temporary file of the stable pattern exclusively; apply the
    ///     kept
    ///     permissions; and replace the destination name with the temporary name at once. The previous content leaves
    ///     the name only when a new, empty, writable file already exists, so any failure before the replacement removes
    ///     the temporary name, keeps the previous file, and propagates. Where opened names are not pinned and identities
    ///     come from handles, the destination is then confirmed to hold the new file; that confirmation follows the
    ///     replacement, so a <see cref="PathFault.Changed"/> refusal from it means the previous file was already replaced.
    ///     A link at the
    ///     destination follows the scope's link mode as for <see cref="WriteFile"/> (the target is replaced at Within and
    ///     the link stays), and a hard-linked destination is refused in the contained modes unless the scope allows hard
    ///     links, in which case its name is replaced and the other names keep the old content; the file is never written.
    ///     Nothing is published later: the content is in the destination from the first flushed byte, so it survives a
    ///     program crash or a missed dispose. When the scope is durable (the default), the folder is flushed after the
    ///     replacement at open (on Linux and macOS; a no-op on Windows and the name-based fallback), so the replaced name
    ///     survives a power loss; a relaxed scope flushes nothing. The content is the caller's to flush: surviving a power
    ///     loss or an operating-system crash with the written bytes takes the caller's flush of the returned stream (for
    ///     example <c>FileStream.Flush(true)</c>). A crash between creating the temporary file and replacing the name can
    ///     leave an empty temporary file of the stable pattern, as an atomic write can, which
    ///     <see cref="DeleteStaleTemporaries"/> removes. A folder flush that fails follows the replacement: the
    ///     destination already holds the new, empty file.
    /// </remarks>
    /// <param name="path">The destination as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse a replacement whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     A write-only, seekable stream that owns the new file's handle with the allowed decision (marked
    ///     <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder ran with reduced guarantees); or no
    ///     stream with the refusal: <see cref="PathFault.NotRegularFile"/> for a folder or special file,
    ///     <see cref="PathFault.Changed"/> when the destination, after the replacement, is not the new file, and
    ///     <see cref="PathFault.NetworkRefused"/> when <paramref name="refuseReduced"/> is set and reaching the folder
    ///     ran with reduced guarantees, in which case nothing is created or replaced.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public (Stream? Stream, PathDecision Decision) OpenReplace(string path, bool refuseReduced)
    {
        using var parent = Parents.ReachWriteTarget(path, createMissing: true, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return (null, parent.Decision);
        }

        var folder = parent.Folder!;
        var (destination, permissions) = InspectDestination(folder, parent.Name, path);
        if (!destination.IsAllowed)
        {
            return (null, destination);
        }

        var (temporary, temporaryName, created) = CreateTemporary(folder, permissions is null ? CreatePermissions.Default : CreatePermissions.OwnerOnly, path);
        if (temporary is null)
        {
            return (null, created);
        }

        var confirm = ConfirmsReplacement;
        FileIdentity identity = default;
        try
        {
            if (permissions is { } mode)
            {
                Primitives.SetPermissions(temporary, mode);
            }

            if (confirm)
            {
                identity = Primitives.GetInfo(temporary).Identity;
            }

            Primitives.ReplaceName(folder, temporary, temporaryName, parent.Name);
        }
        catch
        {
            // Close the temporary file first: Windows cannot remove a name that is still held without delete sharing
            temporary.Dispose();
            RemoveTemporary(folder, temporaryName);
            throw;
        }

        // POSIX renames by name: confirm that the destination is the new file, not an entry swapped in for the
        // temporary name by another writer of the same folder; a durable replacement flushes the folder first, so the
        // replaced name survives a power loss (a no-op on Windows and the name-based fallback)
        bool confirmed;
        try
        {
            if (Durable)
            {
                Primitives.FlushFolder(folder);
            }

            confirmed = !confirm || NameIs(folder, parent.Name, identity);
        }
        catch
        {
            // The replacement happened; only the flush or the confirmation failed, so close the handle that would
            // otherwise leak
            temporary.Dispose();
            throw;
        }

        if (!confirmed)
        {
            temporary.Dispose();
            return (null, PathDecision.Refuse(PathFault.Changed, path));
        }

        return (temporary.OpenWriteStream(), PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees));
    }

    /// <summary>
    ///     Publishes a written temporary file as the destination and closes it.
    /// </summary>
    /// <remarks>
    ///     The last steps of an atomic write: apply the kept permissions; when durable, flush the file to storage, so the
    ///     flush covers the content and the kept mode; replace
    ///     the destination name with the temporary name in one step; when durable, flush the folder (a no-op on Windows and
    ///     the name-based fallback); and, where opened names are not pinned and identities
    ///     come from handles, confirm from the destination name's metadata, without following a link, that it holds the
    ///     written file. On any failure before the replacement the temporary name is removed and the failure rethrown.
    ///     The temporary handle is closed in every case; the folder handle stays with the caller.
    /// </remarks>
    /// <param name="folder">The verified folder.</param>
    /// <param name="temporary">The open temporary file, with all its content already written.</param>
    /// <param name="temporaryName">The name of the temporary file.</param>
    /// <param name="destinationName">The destination name.</param>
    /// <param name="permissions">The permissions to apply on Linux and macOS, or <see langword="null"/> for the default.</param>
    /// <param name="path">The destination as the caller wrote it.</param>
    /// <returns>Allowed, or <see cref="PathFault.Changed"/> when the destination does not hold the written file.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    internal PathDecision Publish(FsHandle folder, FsHandle temporary, string temporaryName, string destinationName, UnixFileMode? permissions, string path)
    {
        var confirm = ConfirmsReplacement;
        FileIdentity identity = default;
        try
        {
            // Apply the kept permissions before the durable flush, so the flush also covers the kept mode
            if (permissions is { } mode)
            {
                Primitives.SetPermissions(temporary, mode);
            }

            if (Durable)
            {
                Primitives.FlushFile(temporary);
            }

            if (confirm)
            {
                identity = Primitives.GetInfo(temporary).Identity;
            }

            Primitives.ReplaceName(folder, temporary, temporaryName, destinationName);
        }
        catch
        {
            // Close the temporary file first: Windows cannot remove a name that is still held without delete sharing
            temporary.Dispose();
            RemoveTemporary(folder, temporaryName);
            throw;
        }

        temporary.Dispose();

        // A durable write flushes the folder too, so the replacement survives a power loss (a no-op on Windows)
        if (Durable)
        {
            Primitives.FlushFolder(folder);
        }

        return confirm && !NameIs(folder, destinationName, identity)
            ? PathDecision.Refuse(PathFault.Changed, path)
            : PathDecision.Allow(path);
    }

    /// <summary>
    ///     Discards an unpublished temporary file: closes it and removes its name.
    /// </summary>
    /// <param name="folder">The verified folder.</param>
    /// <param name="temporary">The open temporary file.</param>
    /// <param name="temporaryName">The name of the temporary file.</param>
    internal void Discard(FsHandle folder, FsHandle temporary, string temporaryName)
    {
        temporary.Dispose();
        RemoveTemporary(folder, temporaryName);
    }

    /// <summary>
    ///     Creates a new file exclusively, creating its missing folders, and returns a stream that writes it.
    /// </summary>
    /// <remarks>
    ///     The creation is one operation relative to the verified folder, without a separate existence check: any entry
    ///     that already has the name, including a symbolic link or junction (even a dangling one), is refused with
    ///     <see cref="PathFault.Exists"/>, so another process cannot win a race between a check and the creation and a
    ///     link can never redirect it. When the scope is durable (the default), the folder is flushed after the creation
    ///     (on Linux and macOS; a no-op on Windows and the name-based fallback), so the new name survives a power loss; a
    ///     relaxed scope flushes nothing. The content is the caller's to flush through the returned stream (for example
    ///     <c>FileStream.Flush(true)</c>). A folder flush that fails follows the creation: the new, empty file stays.
    /// </remarks>
    /// <param name="path">The new file as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse a creation whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     A write stream that owns the new file's handle with the allowed decision (marked
    ///     <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder ran with reduced guarantees); or no stream
    ///     with the refusal, <see cref="PathFault.NetworkRefused"/> when <paramref name="refuseReduced"/> is set and
    ///     reaching the folder ran with reduced guarantees, in which case no change is made.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public (Stream? Stream, PathDecision Decision) CreateNew(string path, bool refuseReduced)
    {
        using var parent = Parents.Reach(path, createMissing: true, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return (null, parent.Decision);
        }

        var created = Primitives.CreateFile(parent.Folder!, parent.Name, CreatePermissions.Default);
        if (created.Status == ChangeStatus.Done && Durable)
        {
            // A durable creation flushes the folder, so the new name survives a power loss (a no-op on Windows and the
            // name-based fallback); the new file stays, and its handle is closed, if the flush fails
            try
            {
                Primitives.FlushFolder(parent.Folder!);
            }
            catch
            {
                created.Handle!.Dispose();
                throw;
            }
        }

        return created.Status switch
        {
            ChangeStatus.Done => (created.Handle!.OpenWriteStream(), PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees)),
            ChangeStatus.Exists => (null, PathDecision.Refuse(PathFault.Exists, path)),
            ChangeStatus.AccessDenied => throw Denied(path),
            _ => (null, PathDecision.Refuse(PathFault.Changed, path)),
        };
    }

    /// <summary>
    ///     Deletes one file or link relative to its verified folder, deciding the entry at the name first.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A deletion acts on the name and never follows it (decision C14, G1 and G2). In order, so that the first
    ///         fault in this order is the one reported (the design's *Fault Precedence*): reach the folder through
    ///         <see cref="ParentWalker.Reach"/> (a link on the way is decided by the link mode); read the name's metadata
    ///         from the held folder without following it (<see cref="PathFault.NotFound"/> for a missing name,
    ///         <see cref="PathFault.NotRegularFile"/> for a folder that is not a link: an empty folder is removed by
    ///         <see cref="DeleteEmptyFolder"/> and a tree by the tree deleter); decide the entry by
    ///         <see cref="AccessEvaluator.CheckNameEntry"/>; refuse, by identity, the file of a file root, which is never
    ///         deleted however it is reached (<see cref="AccessEvaluator.CheckRootEntry"/>, decision C16:
    ///         <see cref="PathFault.Denied"/>); and only then remove the name. A symbolic link or junction at
    ///         the name is removed as the link and its target is kept in the within and follow modes, and refused with
    ///         <see cref="PathFault.LinkRefused"/> in the block mode, which never touches a link, so nothing is removed. A
    ///         hard-linked file is refused with <see cref="PathFault.HardLinkRefused"/> in the contained modes unless the
    ///         scope allows hard links, and then only that name is removed and the other names keep the content; the
    ///         follow mode makes no hard-link decision.
    ///     </para>
    ///     <para>
    ///         The entry that was decided on is the entry that is removed. On Windows the name is opened for deletion
    ///         without sharing deletion and the decided facts (kind, link count) are verified on that very handle before
    ///         it is marked for deletion, so there is no window on the entry decided on. On Linux and macOS, which have no
    ///         deletion by descriptor, the name is read again immediately before <c>unlinkat</c> and must still be the
    ///         entry decided on; a name that no longer is, is <see cref="PathFault.Changed"/> and nothing is removed. The
    ///         window between that read and <c>unlinkat</c> remains: a name swapped in it is removed as whatever it now is,
    ///         inside the folder already verified, which bypasses the name rules and never leaves the folder
    ///         (threat model R30).
    ///     </para>
    /// </remarks>
    /// <param name="path">The entry as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse a deletion whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     The allowed decision (marked <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder ran with
    ///     reduced guarantees); or the refusal: <see cref="PathFault.NotFound"/> for a missing entry or folder,
    ///     <see cref="PathFault.NotRegularFile"/> for a folder, <see cref="PathFault.Denied"/> for the file of a file root,
    ///     <see cref="PathFault.LinkRefused"/> for a link in the
    ///     block mode, <see cref="PathFault.HardLinkRefused"/> for a hard-linked file the scope does not allow,
    ///     <see cref="PathFault.Changed"/> for a name that no longer holds the entry that was decided on, and
    ///     <see cref="PathFault.NetworkRefused"/> when <paramref name="refuseReduced"/> is set and reaching the folder ran
    ///     with reduced guarantees, in which case nothing is removed.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions, such as a sharing violation.</exception>
    public PathDecision Delete(string path, bool refuseReduced)
    {
        using var parent = Parents.Reach(path, createMissing: false, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return parent.Decision;
        }

        // The entry at the name is decided from its metadata, never followed: a missing name and a folder are the
        // caller's refusals and come first, then the name rules shared with the other name operations
        var folder = parent.Folder!;
        var existing = StatChildOrDenied(folder, parent.Name, path);
        if (existing is null)
        {
            return PathDecision.Refuse(PathFault.NotFound, path);
        }

        if (existing.Kind == EntryKind.Folder)
        {
            return PathDecision.Refuse(PathFault.NotRegularFile, path);
        }

        var name = Parents.Walker.Evaluator.CheckNameEntry(existing, path);
        if (!name.IsAllowed)
        {
            return name;
        }

        // The file of a file root, reached through a folder root or a hard-link name, is never deleted (decision C16)
        var rooted = Parents.Walker.Evaluator.CheckRootEntry(existing, path, holdsRoot: false);
        if (!rooted.IsAllowed)
        {
            return rooted;
        }

        return Primitives.DeleteName(folder, parent.Name, existing) switch
        {
            ChangeStatus.Done => PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees),
            ChangeStatus.IsFolder => PathDecision.Refuse(PathFault.NotRegularFile, path),
            ChangeStatus.AccessDenied => throw Denied(path),
            ChangeStatus.Changed => PathDecision.Refuse(PathFault.Changed, path),
            _ => PathDecision.Refuse(PathFault.NotFound, path),
        };
    }

    /// <summary>
    ///     Creates one folder, creating its missing parent folders, relative to its verified parent folder; a folder
    ///     that is already there is a success that creates nothing.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         In order, so that the first fault in this order is the one reported (the design's *Fault Precedence*):
    ///         reach the parent folder through <see cref="ParentWalker.ReachWriteTarget"/> with the missing parents
    ///         created (a root spelled directly is the root outcome: it is a folder that exists, so the result is
    ///         success with nothing created, and no folder is opened; a read-only scope or a file root is refused before,
    ///         with <see cref="PathFault.Denied"/>); read the name's metadata from the held parent without following it;
    ///         then decide by what is there.
    ///     </para>
    ///     <para>
    ///         A missing name is created with <see cref="IFileSystemPrimitives.CreateFolder"/> relative to the held
    ///         parent, after <see cref="AccessEvaluator.CheckFolderCreation"/>, which decides the scope's deny patterns on the
    ///         real path of the held parent read again, so a denied name is refused before anything is created (a denied
    ///         name is refused earlier too, by the reach, whether or not it exists); with <see cref="Durability.Durable"/> the parent is flushed after the
    ///         creation, and the new folder is opened from it as a walk opens it, so a link swapped in after the creation
    ///         is decided by the link mode and never entered. A folder is a success with nothing created, opened the same
    ///         way, so its file system and mount are decided as for any walk. A symbolic link or junction at the name is
    ///         decided by the link mode as a write decides it (decision C13): refused with
    ///         <see cref="PathFault.LinkRefused"/> in the block mode; in the within mode its target must be a folder under
    ///         a folder root of the scope (<see cref="PathFault.OutsideRoots"/> otherwise,
    ///         <see cref="PathFault.Denied"/> for a file root) and then nothing is created and the link stays; in the
    ///         follow mode a link to a folder is a folder that exists. Nothing is ever created through a link: a link whose
    ///         target is a file, or does not exist, is <see cref="PathFault.Exists"/> (or <see cref="PathFault.NotFound"/>
    ///         when the folder that would hold a dangling target is missing too), and no folder is created from a link's
    ///         text. A file or any other entry at the name is <see cref="PathFault.Exists"/>. A creation that loses a race
    ///         to another creator of the name is judged by what it left there.
    ///     </para>
    ///     <para>
    ///         The parent folders are created by the reach before the name is read, so a refusal at the name (a file, a
    ///         dangling link) can leave the parent folders it created; none is created through a link.
    ///     </para>
    /// </remarks>
    /// <param name="path">The folder as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse a creation whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     Whether the folder was created (false for a folder that was already there), with the allowed decision (marked
    ///     <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder ran with reduced guarantees); or not
    ///     created with the refusal: <see cref="PathFault.Exists"/> for a file or another entry, a link to a file, or a
    ///     dangling link; <see cref="PathFault.LinkRefused"/>, <see cref="PathFault.OutsideRoots"/>,
    ///     <see cref="PathFault.MountCrossing"/> and the other refusals of a walk; <see cref="PathFault.Changed"/> when the
    ///     folder vanished during the creation; and <see cref="PathFault.NetworkRefused"/> when
    ///     <paramref name="refuseReduced"/> is set and reaching the folder ran with reduced guarantees, in which case no
    ///     folder is created.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public (bool Created, PathDecision Decision) CreateFolder(string path, bool refuseReduced)
    {
        using var parent = Parents.ReachWriteTarget(path, createMissing: true, refuseReduced, allowRoot: true);
        if (!parent.Decision.IsAllowed)
        {
            return (false, parent.Decision);
        }

        // A root spelled directly is a folder that exists: nothing to open or create
        if (parent.IsRoot)
        {
            return (false, parent.Decision);
        }

        var folder = parent.Folder!;
        var existing = StatChildOrDenied(folder, parent.Name, path);
        var created = false;
        if (existing is null && parent.ViaLink)
        {
            // The name is the target of a dangling link: nothing is created through a link
            return (false, PathDecision.Refuse(PathFault.Exists, path));
        }

        if (existing is null)
        {
            // The deny patterns of the scope refuse a folder here, immediately before it is created, on the real path of the
            // held folder read again (decision C17), so a folder above that was renamed since the reach is caught
            var allowed = Parents.Walker.Evaluator.CheckFolderCreation(folder, parent.Name, path);
            if (!allowed.IsAllowed)
            {
                return (false, allowed);
            }

            switch (Primitives.CreateFolder(folder, parent.Name))
            {
                case ChangeStatus.Done:
                    created = true;
                    if (Durable)
                    {
                        Primitives.FlushFolder(folder);
                    }

                    break;
                case ChangeStatus.Exists:
                    // Another creator won the name between the read and the creation: judge what it left there
                    existing = StatChildOrDenied(folder, parent.Name, path);
                    if (existing is null)
                    {
                        return (false, PathDecision.Refuse(PathFault.Changed, path));
                    }

                    break;
                case ChangeStatus.AccessDenied:
                    throw Denied(path);
                default:
                    return (false, PathDecision.Refuse(PathFault.Changed, path));
            }
        }

        if (!created)
        {
            switch (existing!.Kind)
            {
                case EntryKind.Folder:
                    break;
                case EntryKind.Link:
                    // Only the follow mode reads a link here (the contained modes resolved or refused it in the reach, so
                    // one that is there now appeared after, as a write refuses it)
                    return (false, Parents.Walker.Roots.IsContained
                        ? PathDecision.Refuse(PathFault.Changed, path)
                        : FollowedFolder(path, parent));
                default:
                    return (false, PathDecision.Refuse(PathFault.Exists, path));
            }
        }

        // The folder is opened from its held parent as a walk opens it (not followed), so what is there now is decided
        // under the link mode, the file system, and the mount rules; the handle is only a proof and is closed
        var (status, opened) = Parents.Walker.OpenChild(
            folder, parent.Root, parent.Requested, parent.Name, OpenIntent.ReadFolder, path, requestedFromListing: false);
        if (status != ChildStatus.Opened || !opened.Decision.IsAllowed)
        {
            return (false, ChangedOrRefused(status, opened.Decision, path));
        }

        opened.Handle!.Dispose();
        var reduced = parent.Decision.ReducedGuarantees || opened.Decision.ReducedGuarantees;
        return refuseReduced && reduced
            ? (false, PathDecision.RefuseUnreported(path))
            : (created, PathDecision.Allow(path).WithReducedGuarantees(reduced));
    }

    /// <summary>
    ///     Decides a creation of a folder in the follow mode whose name is a symbolic link or junction: a link to an
    ///     existing folder is a folder that exists, and nothing is created through it.
    /// </summary>
    /// <remarks>
    ///     The follow mode makes no link decision: the link is followed by path, as the trusted mode does everywhere. A
    ///     target that is not a folder, or does not exist (a dangling link), is <see cref="PathFault.Exists"/>.
    /// </remarks>
    /// <param name="path">The folder as the caller wrote it.</param>
    /// <param name="parent">The reached parent folder and the link's name.</param>
    /// <returns>The allowed decision when the link leads to a folder; otherwise the refusal.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    private PathDecision FollowedFolder(string path, ParentResult parent)
    {
        var (resolved, written) = Parents.Walker.CheckPath(path);
        if (!written.IsAllowed)
        {
            return written;
        }

        var followed = Parents.Walker.OpenFollowing(resolved!, OpenIntent.ReadFolder, path);
        if (!followed.Decision.IsAllowed)
        {
            return followed.Decision.Fault is PathFault.NotFound or PathFault.NotRegularFile
                ? PathDecision.Refuse(PathFault.Exists, path)
                : followed.Decision;
        }

        followed.Handle!.Dispose();
        return PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees || followed.Decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Maps the outcome of opening a name that was just read as a folder to the decision: a name that is gone or no
    ///     longer a folder changed between the read and the open, and so did a link in the follow mode, which has no link
    ///     decision to refuse it with.
    /// </summary>
    /// <param name="status">The status of the open.</param>
    /// <param name="decision">The decision of the open.</param>
    /// <param name="path">The path as the caller wrote it.</param>
    /// <returns>The refusal.</returns>
    private PathDecision ChangedOrRefused(ChildStatus status, PathDecision decision, string path) =>
        status is ChildStatus.NotFound or ChildStatus.NotDirectory ||
        (status == ChildStatus.Link && !Parents.Walker.Roots.IsContained)
            ? PathDecision.Refuse(PathFault.Changed, path)
            : decision;

    /// <summary>
    ///     Moves a file, a folder, or a link (as the link itself) from one name to another, relative to the verified
    ///     folders of both, deciding everything before anything is created or changed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A move acts on names and never follows a link (decision C15). In order, so that the first fault in this
    ///         order is the one reported (the design's *Fault Precedence*, G7): the gates of both paths
    ///         (<see cref="ParentWalker.Gate"/>: the lexical decision, a read-only scope or file root
    ///         <see cref="PathFault.Denied"/>, and the refusal of a reduced root for a caller that cannot report it); the
    ///         walk of the source's folder and then of the destination's, the first fault winning (a link on the way is
    ///         decided by the link mode, as for every walk); the name rules of the entry at the source and of an existing
    ///         entry at the destination, each by <see cref="AccessEvaluator.CheckNameEntry"/> (a link at either name is
    ///         refused with <see cref="PathFault.LinkRefused"/> in the block mode; a hard-linked file, as the source or
    ///         as the entry that would be replaced, is refused with <see cref="PathFault.HardLinkRefused"/> in the
    ///         contained modes unless the scope allows hard links); and then the operation's own checks: a missing source
    ///         is <see cref="PathFault.NotFound"/>; the two folders on different mounted file systems, or a source that is
    ///         itself another mount, is <see cref="PathFault.MountCrossing"/> (never copied); a source or destination that
    ///         is a held root, or a folder that holds one (<see cref="RootSet.HoldsRoot"/>), is
    ///         <see cref="PathFault.NotRegularFile"/>, and the file of a file root is <see cref="PathFault.Denied"/>, all
    ///         decided by identity and never by path text; a folder moved into itself or its own subtree is
    ///         <see cref="PathFault.Unsupported"/>; a destination that is the source (the same entry, a case-only rename
    ///         and a hard link of the source included), a folder that would replace anything, anything that would replace
    ///         a folder, and any existing destination when the caller
    ///         did not ask to overwrite are <see cref="PathFault.Exists"/>. Then <see cref="AccessEvaluator.CheckMoveEnds"/>:
    ///         the scope's deny patterns (decision C17) re-checked at both ends, the source and the destination as it
    ///         will be after the move (including the folders still to be created), and, for a folder, its subtree (a
    ///         denied entry anywhere in it, where it is now or where it will be, refuses the move). The deny patterns also
    ///         decide earlier, per name: a denied folder above either name is refused by its walk, and each final name, and
    ///         the chain of folders still to be created, by the final-name rule of the reach, before any folder is created.
    ///     </para>
    ///     <para>
    ///         Only then are missing destination folders created (before the first one is created, by the walk's
    ///         <c>beforeCreate</c> step), so a move refused by a decision creates no folder (a failure of the rename itself,
    ///         for example a destination taken in between, can leave the folders it created, as a write can), and the name is moved with
    ///         <see cref="IFileSystemPrimitives.MoveName"/>, relative to both held folders: a file or link is replaced as a
    ///         name only when the destination was read as one and the caller asked; every other move, and a move to a free
    ///         name, is exclusive, so a name created in between is <see cref="PathFault.Exists"/> and never replaced. There
    ///         is no check-then-rename: where the operating system cannot move exclusively the move fails. With
    ///         <see cref="Durability.Durable"/> both folders are flushed after the move. Where opened names are not pinned
    ///         (Linux and macOS), the destination is read afterwards and must hold the entry that was decided on
    ///         (<see cref="PathFault.Changed"/> otherwise); on Windows the entry is checked on the handle that is renamed.
    ///     </para>
    ///     <para>
    ///         The decisions and the rename are separate calls, so both ends are read again immediately before the rename
    ///         and a difference is <see cref="PathFault.Changed"/> with nothing moved: on Windows the source on the handle
    ///         that is renamed, and a destination to replace by a read right before the rename; on Linux and macOS the
    ///         source name and a destination to replace (an exclusive move needs no destination read, the rename itself
    ///         refuses an existing name). The window between that read and the rename remains on both ends (threat model
    ///         R32): a source name swapped in it is moved as whatever it now is, and a destination to replace as a name,
    ///         inside the folders already verified; a folder swapped for a link
    ///         redirects nothing, because the rename uses the held folders and no name above them.
    ///     </para>
    /// </remarks>
    /// <param name="source">The entry to move as the caller wrote it. Must not be null.</param>
    /// <param name="destination">The new name as the caller wrote it. Must not be null.</param>
    /// <param name="overwrite">True to replace an existing file or link at the destination as a name.</param>
    /// <param name="refuseReduced">True to refuse a move whose folders were reached with reduced guarantees.</param>
    /// <returns>
    ///     The allowed decision (marked <see cref="PathDecision.ReducedGuarantees"/> when reaching a folder ran with
    ///     reduced guarantees); or the refusal named above, <see cref="PathFault.Changed"/> when an entry changed during the
    ///     move, and <see cref="PathFault.NetworkRefused"/> when <paramref name="refuseReduced"/> is set and a folder was
    ///     reached with reduced guarantees, in which case nothing is created or moved.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> or <paramref name="destination"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">
    ///     Thrown for operating-system errors that are not decisions, for example a file system without an exclusive
    ///     rename or, on Windows, a sharing violation for a folder with handles open anywhere in its tree.
    /// </exception>
    public PathDecision Move(string source, string destination, bool overwrite, bool refuseReduced)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        // The gates of both paths come before either walk
        var sourceGate = Parents.Gate(source, refuseReduced);
        if (sourceGate.Refusal is { } sourceRefused)
        {
            return sourceRefused;
        }

        var destinationGate = Parents.Gate(destination, refuseReduced);
        if (destinationGate.Refusal is { } destinationRefused)
        {
            return destinationRefused;
        }

        // The walks: the source's folder, then the destination's, creating its missing folders only once the move is
        // decided (the callback runs before the first creation)
        using var from = Parents.ReachGated(sourceGate, source, createMissing: false, refuseReduced);
        if (!from.Decision.IsAllowed)
        {
            return from.Decision;
        }

        MoveVerdict? decided = null;
        using var to = Parents.ReachGated(
            destinationGate,
            destination,
            createMissing: true,
            refuseReduced,
            beforeCreate: (deepest, newNames) =>
            {
                decided = DecideMove(from, source, sourceGate, deepest, newNames, destination, destinationGate, destinationExists: false, overwrite);
                return decided.Value.Decision;
            });
        if (!to.Decision.IsAllowed)
        {
            return to.Decision;
        }

        // The destination's folder already existed: the destination name is read now and decided with the rest
        decided ??= DecideMove(from, source, sourceGate, to.Folder!, [to.Name], destination, destinationGate, destinationExists: true, overwrite);
        var verdict = decided.Value;
        if (!verdict.Decision.IsAllowed)
        {
            return verdict.Decision;
        }

        var decidedSource = verdict.Source!;
        var status = Primitives.MoveName(
            from.Folder!, from.Name, to.Folder!, to.Name, decidedSource, verdict.Replace ? verdict.Destination : null);
        switch (status)
        {
            case ChangeStatus.Done:
                break;
            case ChangeStatus.Exists:
                return PathDecision.Refuse(PathFault.Exists, destination, "the destination was taken during the move; choose another name");
            case ChangeStatus.CrossDevice:
                return PathDecision.Refuse(PathFault.MountCrossing, destination, MountCrossingHint);
            case ChangeStatus.InvalidTarget:
                return PathDecision.Refuse(PathFault.Unsupported, destination, InvalidTargetHint);
            case ChangeStatus.AccessDenied:
                throw Denied(source);
            default:
                return PathDecision.Refuse(PathFault.Changed, source);
        }

        // The names changed in both folders: a durable move flushes them, once when it is one folder
        if (Durable)
        {
            Primitives.FlushFolder(from.Folder!);
            if (!SameFolder(from.Folder!, to.Folder!))
            {
                Primitives.FlushFolder(to.Folder!);
            }
        }

        // Where the source name was resolved by name (POSIX), the destination must hold the entry that was decided on
        if (ConfirmsReplacement && Primitives.StatChild(to.Folder!, to.Name)?.Identity != decidedSource.Identity)
        {
            return PathDecision.Refuse(PathFault.Changed, destination);
        }

        return PathDecision.Allow(source).WithReducedGuarantees(from.Decision.ReducedGuarantees || to.Decision.ReducedGuarantees);
    }

    /// <summary>
    ///     What <see cref="DecideMove"/> decided.
    /// </summary>
    /// <param name="Decision">The decision: allowed, or the first refusal.</param>
    /// <param name="Source">What the source name holds when it was read.</param>
    /// <param name="Destination">What the destination name holds when it was read, or <see langword="null"/> when it is free.</param>
    /// <param name="Replace">True when the destination exists and the move replaces it as a name.</param>
    private readonly record struct MoveVerdict(PathDecision Decision, ChildMetadata? Source, ChildMetadata? Destination, bool Replace);

    /// <summary>
    ///     Takes every decision of a move after the walks: the name rules of both names, then the operation's own checks,
    ///     then the seam of the scope's deny rules.
    /// </summary>
    /// <param name="from">The reached source folder and name.</param>
    /// <param name="source">The source as the caller wrote it.</param>
    /// <param name="sourceGate">The gate of the source (root and segments).</param>
    /// <param name="destinationFolder">The destination's folder, or the deepest existing folder on its way.</param>
    /// <param name="destinationNames">
    ///     The names below <paramref name="destinationFolder"/> that lead to the destination: the final name, or the
    ///     folders still to be created and then the final name.
    /// </param>
    /// <param name="destination">The destination as the caller wrote it.</param>
    /// <param name="destinationGate">The gate of the destination (root and segments).</param>
    /// <param name="destinationExists">
    ///     True when <paramref name="destinationFolder"/> is the destination's own folder, so the destination name is read
    ///     in it; false when that folder is yet to be created (the name is then free).
    /// </param>
    /// <param name="overwrite">True when the caller allowed an existing destination to be replaced.</param>
    /// <returns>The verdict.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown, naming the path as written, when reading a name's metadata is denied.</exception>
    private MoveVerdict DecideMove(
        ParentResult from,
        string source,
        ReachGate sourceGate,
        FsHandle destinationFolder,
        IReadOnlyList<string> destinationNames,
        string destination,
        ReachGate destinationGate,
        bool destinationExists,
        bool overwrite)
    {
        var evaluator = Parents.Walker.Evaluator;
        var sourceEntry = StatChildOrDenied(from.Folder!, from.Name, source);
        var destinationEntry = destinationExists
            ? StatChildOrDenied(destinationFolder, destinationGate.Segments[^1], destination)
            : null;

        // The final-name rules of both names come first, the source's and then the destination's, because they are what
        // the other name operations decide and a missing name has none; a missing source (NotFound) follows them, which is
        // the one exception to the order of the entries (decision C14, G7: a move reads both names before it decides on
        // either); then the operation's own checks
        var named = evaluator.CheckNameEntry(sourceEntry, source);
        if (!named.IsAllowed)
        {
            return Refused(named);
        }

        named = evaluator.CheckNameEntry(destinationEntry, destination);
        if (!named.IsAllowed)
        {
            return Refused(named);
        }

        if (sourceEntry is null)
        {
            return Refused(PathDecision.Refuse(PathFault.NotFound, source));
        }

        var own = CheckOwn(from, sourceEntry, destinationFolder, destinationEntry, overwrite, source, destination);
        if (!own.IsAllowed)
        {
            return Refused(own);
        }

        var ends = new MoveEnds(
            source,
            destination,
            sourceGate.Root,
            sourceGate.Segments,
            sourceEntry,
            destinationGate.Root,
            destinationGate.Segments,
            destinationEntry,
            overwrite,
            from.Folder!,
            from.Name,
            destinationFolder,
            destinationNames);
        var seam = evaluator.CheckMoveEnds(ends);
        return seam.IsAllowed
            ? new MoveVerdict(PathDecision.Allow(source), sourceEntry, destinationEntry, destinationEntry is not null)
            : Refused(seam);
    }

    /// <summary>
    ///     Makes a refused verdict.
    /// </summary>
    /// <param name="decision">The refusal.</param>
    /// <returns>The verdict.</returns>
    private static MoveVerdict Refused(PathDecision decision) => new(decision, null, null, false);

    /// <summary>
    ///     The operation's own checks of a move, in their order: the mounts, the roots, a folder moved into itself, and the
    ///     entry at the destination.
    /// </summary>
    /// <param name="from">The reached source folder and name.</param>
    /// <param name="sourceEntry">What the source name holds.</param>
    /// <param name="destinationFolder">The destination's folder, or the deepest existing folder on its way.</param>
    /// <param name="destinationEntry">What the destination name holds, or <see langword="null"/> when it is free.</param>
    /// <param name="overwrite">True when the caller allowed an existing destination to be replaced.</param>
    /// <param name="source">The source as the caller wrote it.</param>
    /// <param name="destination">The destination as the caller wrote it.</param>
    /// <returns>The first refusal, or an allowed decision.</returns>
    private PathDecision CheckOwn(
        ParentResult from,
        ChildMetadata sourceEntry,
        FsHandle destinationFolder,
        ChildMetadata? destinationEntry,
        bool overwrite,
        string source,
        string destination)
    {
        var roots = Parents.Walker.Roots;

        // Two folders on different mounted file systems: never copied
        ulong? sourceMount = null;
        if ((Primitives.Capabilities & PrimitiveCapabilities.HandleMount) != 0)
        {
            // A mount that cannot be told is not proved to be the same one (fail closed)
            sourceMount = Primitives.GetMountId(from.Folder!);
            if (sourceMount is null || Primitives.GetMountId(destinationFolder) is not { } other || other != sourceMount)
            {
                return PathDecision.Refuse(PathFault.MountCrossing, destination, MountCrossingHint);
            }
        }

        // Roots, by identity and never by path text: a root cannot be moved or replaced, nor a folder that holds one, and
        // the file of a file root is read-only (the one decision every operation shares, decision C16)
        var evaluator = Parents.Walker.Evaluator;
        var rooted = evaluator.CheckRootEntry(sourceEntry, source, holdsRoot: true);
        if (!rooted.IsAllowed)
        {
            return rooted;
        }

        rooted = evaluator.CheckRootEntry(destinationEntry, destination, holdsRoot: false);
        if (!rooted.IsAllowed)
        {
            return rooted;
        }

        // A folder that is itself another mount point cannot be moved (the system refuses it as busy)
        if (sourceMount is { } folderMount && sourceEntry.Kind == EntryKind.Folder && IsOtherMount(from, folderMount))
        {
            return PathDecision.Refuse(PathFault.MountCrossing, source, MountCrossingHint);
        }

        // A folder moved into itself or its own subtree, by the folders the destination's folder stands in
        if (sourceEntry.Kind == EntryKind.Folder && roots.StandsInside(destinationFolder, sourceEntry.Identity) is true)
        {
            return PathDecision.Refuse(PathFault.Unsupported, destination, InvalidTargetHint);
        }

        return CheckDestinationEntry(sourceEntry, destinationEntry, overwrite, destination);
    }

    /// <summary>
    ///     Decides whether a source folder is itself on another mount than its folder, by opening it for its facts.
    /// </summary>
    /// <param name="from">The reached source folder and name.</param>
    /// <param name="folderMount">The mount of the source's folder.</param>
    /// <returns>True when the entry is on another mount, or cannot be proved to be on the same one.</returns>
    private bool IsOtherMount(ParentResult from, ulong folderMount)
    {
        // An entry that cannot be opened for its facts, or whose mount cannot be told, is not proved to be on the same
        // mount (fail closed)
        var opened = Primitives.OpenChild(from.Folder!, from.Name, OpenIntent.Facts);
        if (opened.Handle is null)
        {
            return true;
        }

        using (opened.Handle)
        {
            return Primitives.GetMountId(opened.Handle) is not { } mount || mount != folderMount;
        }
    }

    /// <summary>
    ///     Decides a move by the entry at the destination name.
    /// </summary>
    /// <param name="sourceEntry">What the source name holds.</param>
    /// <param name="destinationEntry">What the destination name holds, or <see langword="null"/> when it is free.</param>
    /// <param name="overwrite">True when the caller allowed an existing destination to be replaced.</param>
    /// <param name="destination">The destination as the caller wrote it.</param>
    /// <returns>
    ///     <see cref="PathFault.Exists"/> when the destination is the source, a folder would replace anything, anything would
    ///     replace a folder or another entry that is not a file or a link name, or the caller did not ask to overwrite;
    ///     allowed otherwise.
    /// </returns>
    private static PathDecision CheckDestinationEntry(ChildMetadata sourceEntry, ChildMetadata? destinationEntry, bool overwrite, string destination)
    {
        if (destinationEntry is null)
        {
            return PathDecision.Allow(destination);
        }

        if (destinationEntry.Identity == sourceEntry.Identity)
        {
            return PathDecision.Refuse(PathFault.Exists, destination, "the destination is the source (the same entry, also under another case or as a hard link of it)");
        }

        if (sourceEntry.Kind == EntryKind.Folder)
        {
            return PathDecision.Refuse(PathFault.Exists, destination, "a folder never replaces an existing entry; choose a free name");
        }

        if (destinationEntry.Kind is EntryKind.Folder or EntryKind.Other)
        {
            return PathDecision.Refuse(PathFault.Exists, destination, "a move never replaces a folder or a special file; choose a free name");
        }

        return overwrite
            ? PathDecision.Allow(destination)
            : PathDecision.Refuse(PathFault.Exists, destination, "pass overwrite to replace the existing file or link, or choose a free name");
    }

    /// <summary>
    ///     Decides whether two open folders are the same folder, by identity.
    /// </summary>
    /// <param name="first">The first folder.</param>
    /// <param name="second">The second folder.</param>
    /// <returns>True when both have the same identity.</returns>
    private bool SameFolder(FsHandle first, FsHandle second) =>
        Primitives.GetInfo(first).Identity == Primitives.GetInfo(second).Identity;

    /// <summary>
    ///     Deletes one empty folder relative to its verified folder, never a link and never a folder with entries.
    /// </summary>
    /// <remarks>
    ///     The safe non-recursive counterpart of <see cref="Delete"/> for a folder. In order: reach the parent through
    ///     <see cref="ParentWalker.Reach"/> (never by full path); refuse a name that is itself a held root when the name is
    ///     read (<see cref="PathFault.NotRegularFile"/>, as a root is refused; a nested root reached through another
    ///     spelling is caught here by identity; on Linux and macOS this check and the removal are two calls, threat model
    ///     R23); and remove the name with
    ///     <see cref="IFileSystemPrimitives.DeleteEmptyFolder"/>, which decides on the entry itself, in the same step as
    ///     the removal, that it is a folder, not a symbolic link or junction, and empty. A link at the name is refused with
    ///     <see cref="PathFault.LinkRefused"/> in every mode and is neither removed nor followed; a folder with entries is
    ///     refused with <see cref="PathFault.NotEmpty"/>; a file or another entry that is not a folder is
    ///     <see cref="PathFault.NotFound"/>, the convention for a folder intent on a non-folder. Nothing is removed by a
    ///     refusal.
    /// </remarks>
    /// <param name="path">The folder as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse a deletion whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     The allowed decision (marked <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder ran with
    ///     reduced guarantees); or the refusal: <see cref="PathFault.NotEmpty"/>, <see cref="PathFault.LinkRefused"/>,
    ///     <see cref="PathFault.NotFound"/>, <see cref="PathFault.NotRegularFile"/> for a root, the refusals of
    ///     <see cref="ParentWalker.Reach"/>, and <see cref="PathFault.NetworkRefused"/> when
    ///     <paramref name="refuseReduced"/> is set and reaching the folder ran with reduced guarantees.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions, such as a sharing violation.</exception>
    public PathDecision DeleteEmptyFolder(string path, bool refuseReduced)
    {
        using var parent = Parents.Reach(path, createMissing: false, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return parent.Decision;
        }

        // A held root is refused when the name is read, however it was spelled (nested roots are found by identity); on
        // Linux and macOS this check and the removal are two calls (threat model R23)
        var folder = parent.Folder!;
        if (IsHeldRoot(folder, parent.Name, path))
        {
            return PathDecision.Refuse(PathFault.NotRegularFile, path);
        }

        // The decision and the removal are one operation on the entry itself
        return Primitives.DeleteEmptyFolder(folder, parent.Name) switch
        {
            ChangeStatus.Done => PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees),
            ChangeStatus.NotEmpty => PathDecision.Refuse(PathFault.NotEmpty, path),
            ChangeStatus.Link => PathDecision.RefuseLink(path, path, LinkAtNameHint),
            ChangeStatus.AccessDenied => throw Denied(path),
            _ => PathDecision.Refuse(PathFault.NotFound, path),
        };
    }

    /// <summary>
    ///     Decides whether a name in a verified folder is a folder that is one of the scope's held roots, read from the
    ///     name's metadata without opening it and without following a link.
    /// </summary>
    /// <param name="folder">The verified folder.</param>
    /// <param name="name">The name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>True when the name is a folder whose identity is a held root.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown, naming the path as written, when reading the metadata is denied.</exception>
    private bool IsHeldRoot(FsHandle folder, string name, string input) =>
        StatChildOrDenied(folder, name, input) is { Kind: EntryKind.Folder } metadata &&
        Parents.Walker.Roots.IsRoot(metadata.Identity);

    /// <summary>
    ///     Deletes one regular file only when the caller's inspection of the opened file accepts it, and only that file.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         An inspect-then-delete callback bound to the inspected file. In order: reach the parent through
    ///         <see cref="ParentWalker.Reach"/> (never by full path); open the final name relative to the parent handle
    ///         without following a link, with <see cref="OpenIntent.DeleteFile"/>, and decide on the opened handle with
    ///         <see cref="PathWalker.OpenChild"/> as a read decides (a regular file, not a link, on a local file system and
    ///         under a root in the contained modes, with more than one hard link refused unless allowed, and in the block
    ///         mode the spelling classified as for a path walk, because the caller wrote the name); refuse a reduced
    ///         operation when asked, and refuse, by identity, the file of a file root (<see cref="PathFault.Denied"/>,
    ///         decision C16), both before the predicate runs; read the file's facts; run the predicate on a read-only,
    ///         seekable stream over the opened handle (see <see cref="InspectionStream"/>), positioned at the start and
    ///         closed when the predicate returns; read the facts again and require the kind, identity, link count,
    ///         length, and write times to be unchanged and the name not removed; then remove the name with
    ///         <see cref="IFileSystemPrimitives.DeleteOpened"/>, only while it still holds that file.
    ///     </para>
    ///     <para>
    ///         On Windows the file is held with read and delete access sharing reading only, so nobody can write, rename,
    ///         or delete it while the predicate runs, and the deletion is set on that same handle: there is no window. On
    ///         Linux and macOS a change during the predicate is refused with <see cref="PathFault.Changed"/>, and so is a
    ///         name that no longer holds the inspected file immediately before <c>unlinkat</c>; the window between that
    ///         last check and the removal is threat model R23. A predicate that throws propagates its exception and nothing
    ///         is deleted.
    ///     </para>
    /// </remarks>
    /// <param name="path">The file as the caller wrote it. Must not be null.</param>
    /// <param name="predicate">The inspection: true to delete the file, false to keep it. Must not be null.</param>
    /// <param name="refuseReduced">
    ///     True to refuse, before the predicate runs, a deletion whose folder or file was reached with reduced guarantees.
    /// </param>
    /// <returns>
    ///     Whether the file was deleted, with the allowed decision (marked <see cref="PathDecision.ReducedGuarantees"/> when
    ///     the operation ran with reduced guarantees) when it was inspected, deleted or declined; or not deleted with the
    ///     refusal: <see cref="PathFault.LinkRefused"/> for a link at the name, <see cref="PathFault.NotRegularFile"/>,
    ///     <see cref="PathFault.NotFound"/>, <see cref="PathFault.HardLinkRefused"/>, <see cref="PathFault.Denied"/> for the
    ///     file of a file root, <see cref="PathFault.Changed"/> for
    ///     a file changed or replaced during the inspection, <see cref="PathFault.ShortName"/> for a final name written as
    ///     a short-name alias, the refusals of <see cref="ParentWalker.Reach"/> and of the
    ///     opened entry's decision, and <see cref="PathFault.NetworkRefused"/> when <paramref name="refuseReduced"/> is set
    ///     and the operation ran with reduced guarantees.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="predicate"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies opening or deleting the file.</exception>
    /// <exception cref="IOException">
    ///     Thrown for operating-system errors that are not decisions, such as a sharing violation on Windows for a file
    ///     another process holds for writing or without sharing deletion.
    /// </exception>
    public (bool Deleted, PathDecision Decision) DeleteIf(string path, Func<Stream, bool> predicate, bool refuseReduced)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        using var parent = Parents.Reach(path, createMissing: false, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return (false, parent.Decision);
        }

        // Open the name relative to the verified folder without following it and decide on the opened handle as a read;
        // the caller wrote the name, so a spelling mismatch is classified as for a path walk (a short-name alias is ShortName)
        var folder = parent.Folder!;
        var (status, opened) = Parents.Walker.OpenChild(
            folder, parent.Root, parent.Requested, parent.Name, OpenIntent.DeleteFile, path, requestedFromListing: false);
        if (status == ChildStatus.Link)
        {
            return (false, PathDecision.RefuseLink(path, path, LinkAtNameHint));
        }

        if (!opened.Decision.IsAllowed)
        {
            return (false, opened.Decision);
        }

        using var entry = opened.Handle!;

        // A caller that cannot report a reduction refuses it before the predicate sees anything
        var reduced = parent.Decision.ReducedGuarantees || opened.Decision.ReducedGuarantees;
        if (refuseReduced && reduced)
        {
            return (false, PathDecision.RefuseUnreported(path));
        }

        // The file of a file root is never deleted, however it was reached, and the predicate never sees it (decision C16)
        var before = opened.Facts ?? Primitives.GetInfo(entry);
        var rooted = Parents.Walker.Evaluator.CheckRootEntry(new ChildMetadata(before.Kind, before.Identity, null, before.LinkCount), path, holdsRoot: false);
        if (!rooted.IsAllowed)
        {
            return (false, rooted);
        }

        // Inspect the opened file; the stream is closed when the predicate returns or throws
        bool accepted;
        using (var stream = new InspectionStream(entry))
        {
            accepted = predicate(stream);
        }

        if (!accepted)
        {
            return (false, PathDecision.Allow(path).WithReducedGuarantees(reduced));
        }

        // The file must be the one inspected, unchanged, and its name must still hold it
        var after = Primitives.GetInfo(entry);
        if (!Unchanged(before, after))
        {
            return (false, PathDecision.Refuse(PathFault.Changed, path));
        }

        return Primitives.DeleteOpened(folder, parent.Name, entry, after) switch
        {
            ChangeStatus.Done => (true, PathDecision.Allow(path).WithReducedGuarantees(reduced)),
            ChangeStatus.AccessDenied => throw Denied(path),
            _ => (false, PathDecision.Refuse(PathFault.Changed, path)),
        };
    }

    /// <summary>
    ///     Decides whether a single name is exactly a temporary name that this library creates.
    /// </summary>
    /// <remarks>
    ///     The pattern is <c>.fs-</c>, then exactly <see cref="TemporaryDigits"/> characters from <c>0-9</c> and
    ///     <c>a-f</c>, then <c>.tmp</c>, by ordinal, case-sensitive comparison: 20 characters in all. A path, a name with
    ///     any other case, length, or character, or a name with a separator is not a temporary name. Pure and
    ///     thread-safe.
    /// </remarks>
    /// <param name="name">A single name (not a path). Must not be null.</param>
    /// <returns>True when the name matches the pattern exactly.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null.</exception>
    internal static bool IsTemporaryName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length != TemporaryPrefix.Length + TemporaryDigits + TemporarySuffix.Length ||
            !name.StartsWith(TemporaryPrefix, StringComparison.Ordinal) ||
            !name.EndsWith(TemporarySuffix, StringComparison.Ordinal))
        {
            return false;
        }

        // Only the lowercase hexadecimal digits that RandomNumberGenerator.GetHexString produces
        foreach (var c in name.AsSpan(TemporaryPrefix.Length, TemporaryDigits))
        {
            if (!char.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Removes the temporary files of the stable pattern that are older than a minimum age from one folder, never
    ///     anything else.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The cleanup for the leftovers of a write killed before its commit. In order: reach the folder itself through
    ///         <see cref="ParentWalker.ReachFolder"/> (from a held root in the contained modes, never by full path;
    ///         refused like any other operation outside the roots or through a refused link), refusing a reduced folder
    ///         when asked before anything is listed; list its direct entries only (never recursive); keep the names that
    ///         match <see cref="IsTemporaryName"/> exactly and that the listing reports as regular files on the folder's
    ///         file system (a link, a folder, or any other entry is never touched or followed); open each such name
    ///         relative to the folder without following a link and decide on the opened handle as a metadata query
    ///         decides (<see cref="PathWalker.OpenChild"/>: a link at the name, a file with more than one hard link in the
    ///         contained modes unless allowed, an entry on another mount or a file system that is not local without the
    ///         opt-in are skipped); keep the files whose last write time is at least <paramref name="minimumAge"/> ago (a
    ///         time in the future is never old enough); when asked, refuse the whole cleanup, before anything is removed,
    ///         if a kept file was reached with reduced guarantees; and finally remove each kept file with
    ///         <see cref="IFileSystemPrimitives.DeleteChild"/> relative to the folder handle (never by full path, never
    ///         following a link), only while the name's metadata, read without following it, still shows the regular file
    ///         of the recorded identity.
    ///     </para>
    ///     <para>
    ///         A refusal that concerns one entry skips that entry and the cleanup continues: a file the operating system
    ///         refuses to open or read the metadata of, or to remove (access denied, for example a file another user
    ///         owns in a sticky folder or a file the process may not read on Linux and macOS), a file another handle
    ///         holds open without delete sharing on Windows, and an entry that vanished meanwhile. The count includes
    ///         only the files actually removed. A refusal of the folder itself (reaching or listing it) still refuses
    ///         or throws.
    ///     </para>
    ///     <para>
    ///         A small or zero age reaches the in-flight temporary file of a concurrent writer. On Windows that writer
    ///         holds it open without delete sharing, so it is kept and the writer's commit succeeds. On Linux and macOS
    ///         it is removed, and the writer's commit then fails with an <see cref="IOException"/> (its destination is
    ///         kept). A name replaced between the last check and the removal can still be removed (threat model R24):
    ///         only someone who may already delete in the folder can do that. Entries removed before an
    ///         operating-system error stay removed.
    ///     </para>
    /// </remarks>
    /// <param name="path">The folder as the caller wrote it. Must not be null.</param>
    /// <param name="minimumAge">The age a temporary file must have reached; zero or more.</param>
    /// <param name="refuseReduced">
    ///     True to refuse, before anything is removed, a cleanup whose folder or a removed file was reached with reduced
    ///     guarantees.
    /// </param>
    /// <returns>
    ///     The number of files removed with the allowed decision (marked <see cref="PathDecision.ReducedGuarantees"/> when
    ///     the cleanup ran with reduced guarantees); or zero with the refusal of reaching the folder (for example
    ///     <see cref="PathFault.NotFound"/> for a missing folder or a file, <see cref="PathFault.OutsideRoots"/>, or
    ///     <see cref="PathFault.LinkRefused"/>), or <see cref="PathFault.NetworkRefused"/> when
    ///     <paramref name="refuseReduced"/> is set and the cleanup would run with reduced guarantees.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="minimumAge"/> is negative.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies reaching or listing the folder.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public (int Deleted, PathDecision Decision) DeleteStaleTemporaries(string path, TimeSpan minimumAge, bool refuseReduced)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumAge, TimeSpan.Zero);
        using var reached = Parents.ReachFolder(path, refuseReduced);
        if (!reached.Decision.IsAllowed)
        {
            return (0, reached.Decision);
        }

        // Decide every candidate first, so a reduced one refuses the whole cleanup before anything is removed
        var folder = reached.Folder!;
        var stale = FindStaleTemporaries(reached, path, minimumAge);
        var reduced = reached.Decision.ReducedGuarantees || stale.Any(candidate => candidate.Reduced);
        if (refuseReduced && reduced)
        {
            return (0, PathDecision.RefuseUnreported(path));
        }

        // Remove each one relative to the folder handle, only while its name still holds the decided file; an entry the
        // operating system refuses to read or remove (denied, or held by a writer on Windows) is skipped
        // Each candidate is removed exactly once, in order; the count is of the files actually removed
        var deleted = 0;
        foreach (var candidate in stale)
        {
            deleted += RemoveStaleTemporary(folder, candidate) ? 1 : 0;
        }

        return (deleted, PathDecision.Allow(path).WithReducedGuarantees(reduced));
    }

    /// <summary>
    ///     Removes one decided stale temporary file relative to its folder, only while its name, read without following
    ///     it, still holds the regular file of the decided identity.
    /// </summary>
    /// <param name="folder">The verified folder.</param>
    /// <param name="candidate">The decided temporary file.</param>
    /// <returns>
    ///     True when the file was removed; false when the name was removed or replaced concurrently, or when the operating
    ///     system refused reading or removing that entry (access denied, or on Windows a writer still holding it open).
    /// </returns>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions or entry refusals.</exception>
    private bool RemoveStaleTemporary(FsHandle folder, StaleTemporary candidate)
    {
        try
        {
            if (Primitives.StatChild(folder, candidate.Name) is not { Kind: EntryKind.File } current ||
                current.Identity != candidate.Identity)
            {
                return false;
            }

            // Removed, replaced by a folder, or denied (a sticky folder, a protected file): nothing removed
            return Primitives.DeleteChild(folder, candidate.Name) == ChangeStatus.Done;
        }
        catch (Exception ex) when (IsEntryRefusal(ex))
        {
            return false;
        }
    }

    /// <summary>
    ///     Decides whether an exception from reading or removing one entry of a cleanup concerns only that entry: the
    ///     operating system denied access to it, or on Windows another handle holds it open without delete sharing.
    /// </summary>
    /// <param name="ex">The exception.</param>
    /// <returns>True when the entry is skipped and the cleanup continues.</returns>
    private static bool IsEntryRefusal(Exception ex) =>
        ex is UnauthorizedAccessException ||
        (ex is IOException && OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) == ErrorSharingViolation);

    /// <summary>
    ///     Finds the temporary files of a reached folder that a stale-temporary cleanup may remove, deciding on each
    ///     opened file.
    /// </summary>
    /// <param name="reached">The reached folder with its root and segments.</param>
    /// <param name="path">The folder as the caller wrote it.</param>
    /// <param name="minimumAge">The age a temporary file must have reached.</param>
    /// <returns>The candidates: name, identity, and whether reaching the file ran with reduced guarantees.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions or entry refusals.</exception>
    private List<StaleTemporary> FindStaleTemporaries(ParentResult reached, string path, TimeSpan minimumAge)
    {
        var folder = reached.Folder!;
        var now = DateTime.UtcNow;
        var stale = new List<StaleTemporary>();
        foreach (var entry in Primitives.ListNames(folder))
        {
            // Only a regular file of the exact pattern on the folder's own file system; never a link or a folder
            if (!IsTemporaryName(entry.Name) || entry.Kind != EntryKind.File || entry.OtherFileSystem)
            {
                continue;
            }

            // Open the name without following it and decide as a metadata query does; a refusal skips the entry, as
            // does an entry the operating system refuses to open (denied, or on Windows held without sharing)
            var display = FsPath.Join(path, [entry.Name], Parents.Walker.Roots.Rules);
            ChildStatus status;
            WalkResult opened;
            try
            {
                (status, opened) = Parents.Walker.OpenChild(
                    folder, reached.Root, [.. reached.Requested, entry.Name], entry.Name, OpenIntent.Facts, display, requestedFromListing: true);
            }
            catch (Exception ex) when (IsEntryRefusal(ex))
            {
                continue;
            }

            if (status != ChildStatus.Opened || !opened.Decision.IsAllowed)
            {
                continue;
            }

            using var handle = opened.Handle!;
            var facts = opened.Facts ?? Primitives.GetInfo(handle);

            // The file of a file root is never removed, whatever its name (decision C16)
            if (Parents.Walker.Roots.IsFileRootLeaf(facts.Identity))
            {
                continue;
            }
            if (facts.Kind == EntryKind.File && now - facts.LastWriteTimeUtc >= minimumAge)
            {
                stale.Add(new StaleTemporary(entry.Name, facts.Identity, opened.Decision.ReducedGuarantees));
            }
        }

        return stale;
    }

    /// <summary>
    ///     Reads the metadata of a name in a verified folder without following a link, reporting a denial for the path as
    ///     the caller wrote it.
    /// </summary>
    /// <param name="folder">The verified folder.</param>
    /// <param name="name">The name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The metadata, or <see langword="null"/> when the name does not exist.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown, naming the path as written, when reading the metadata is denied.</exception>
    private ChildMetadata? StatChildOrDenied(FsHandle folder, string name, string input)
    {
        try
        {
            return Primitives.StatChild(folder, name);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw Denied(input, ex);
        }
    }

    /// <summary>
    ///     Decides whether two readings of an inspected file's handle describe the same, unchanged file.
    /// </summary>
    /// <param name="before">The facts read before the inspection.</param>
    /// <param name="after">The facts read after the inspection.</param>
    /// <returns>
    ///     True when the kind, identity, link count, length, last write time, change and modification stamps agree and the
    ///     name was not removed.
    /// </returns>
    private static bool Unchanged(EntryFacts before, EntryFacts after) =>
        before.Kind == after.Kind && before.Identity == after.Identity && before.LinkCount == after.LinkCount &&
        before.Length == after.Length && before.LastWriteTimeUtc == after.LastWriteTimeUtc &&
        before.ChangeStamp == after.ChangeStamp && before.ModifyStamp == after.ModifyStamp && !after.NameRemoved;

    /// <summary>
    ///     Builds the exception for an operating-system denial of a change.
    /// </summary>
    /// <param name="path">The path as the caller wrote it.</param>
    /// <returns>The exception, as the walker reports a denied open.</returns>
    private static UnauthorizedAccessException Denied(string path) =>
        new($"Access to '{path}' is denied by the operating system.");

    /// <summary>
    ///     Builds the exception for an operating-system denial of a step, keeping the primitive's exception.
    /// </summary>
    /// <param name="path">The path as the caller wrote it.</param>
    /// <param name="inner">The exception of the denied primitive operation.</param>
    /// <returns>The exception, naming the path as written, as the walker reports a denied open.</returns>
    private static UnauthorizedAccessException Denied(string path, Exception inner) =>
        new($"Access to '{path}' is denied by the operating system.", inner);

    /// <summary>
    ///     Inspects the entry at a destination name from the name's metadata, without opening it and without following
    ///     a link.
    /// </summary>
    /// <remarks>
    ///     Opening the destination for reading would fail for a file the process may not read (mode 0200 or 0000, or an
    ///     access-control list), which must not make an existing file look like a new name: it would be replaced with
    ///     default permissions. The metadata needs only search permission on the folder. A denial of the metadata itself
    ///     fails the write before anything is created; it never falls back to default permissions for an existing file.
    ///     The name is the target's (<see cref="ParentWalker.ReachWriteTarget"/> has resolved a link at the written
    ///     name), so the permissions kept are the target's, and a hard-linked file is refused in the contained modes
    ///     unless the scope allows hard links (<see cref="AccessEvaluator.CheckWriteName"/>). The file of a file root is
    ///     never replaced, however the name was reached (decision C16): it is refused by identity before anything is
    ///     created.
    /// </remarks>
    /// <param name="folder">The verified folder.</param>
    /// <param name="name">The destination name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.NotRegularFile"/> for a folder or a special file,
    ///     <see cref="PathFault.Denied"/> for the file of a file root,
    ///     <see cref="PathFault.HardLinkRefused"/> for a hard-linked file the scope does not allow, and
    ///     <see cref="PathFault.Changed"/> for a link that appeared in a contained scope; otherwise allowed, with the
    ///     permission bits of a regular file to keep (Linux and macOS) less the setuid, setgid, and sticky bits, or
    ///     <see langword="null"/> for a new name, a link in the follow mode, or on Windows.
    /// </returns>
    /// <exception cref="UnauthorizedAccessException">
    ///     Thrown, naming the path as written, when the operating system denies reading the destination's metadata.
    /// </exception>
    /// <exception cref="IOException">
    ///     Thrown for other operating-system errors, and when a regular file's permission bits are not reported outside
    ///     Windows.
    /// </exception>
    private (PathDecision Decision, UnixFileMode? Permissions) InspectDestination(FsHandle folder, string name, string input)
    {
        var existing = StatChildOrDenied(folder, name, input);

        // A hard-linked file is refused as a read refuses it, unless hard links are allowed; a link that is there now
        // appeared after the target was reached and is refused as changed (the contained modes only)
        var allowed = Parents.Walker.Evaluator.CheckWriteName(existing, input);
        if (!allowed.IsAllowed)
        {
            return (allowed, null);
        }

        // The file of a file root is never replaced, however it was reached (a folder root that holds it, a link, or a
        // hard-link name), and nothing has been created yet (decision C16)
        var rooted = Parents.Walker.Evaluator.CheckRootEntry(existing, input, holdsRoot: false);
        if (!rooted.IsAllowed)
        {
            return (rooted, null);
        }

        // A new name is created with default permissions, and so is a link in the follow mode, which replaces it as a
        // name; a contained scope never gets here with a link, which ReachWriteTarget resolved or refused
        if (existing is null || existing.Kind == EntryKind.Link)
        {
            return (PathDecision.Allow(input), null);
        }

        if (existing.Kind != EntryKind.File)
        {
            return (PathDecision.Refuse(PathFault.NotRegularFile, input), null);
        }

        // An existing file keeps its permissions; outside Windows they are always reported, so a missing value is an
        // error rather than a reason to apply default permissions
        if (existing.Permissions is null && !OperatingSystem.IsWindows())
        {
            throw new IOException($"The permissions of '{input}' were not reported.");
        }

        // The setuid, setgid, and sticky bits are not kept: the kernel clears set-ID bits when a non-root process writes
        // a file, and new content must never run with the replaced file's owner or group, or keep its sticky bit. The
        // bits are applied after the content is written, so they are cleared here, for every set of primitives
        return (PathDecision.Allow(input), existing.Permissions is { } bits ? bits & ~SpecialBits : null);
    }

    /// <summary>
    ///     Creates a temporary file with a random name of the stable pattern exclusively in the verified folder.
    /// </summary>
    /// <remarks>
    ///     The name is <c>.fs-&lt;12 lowercase hex digits&gt;.tmp</c> (see <see cref="IsTemporaryName"/>), a stable
    ///     contract from 0.2.0, so a tool can recognize the leftovers of a killed write and remove them with
    ///     <see cref="DeleteStaleTemporaries"/>.
    /// </remarks>
    /// <param name="folder">The verified folder.</param>
    /// <param name="permissions">The permissions of the new file on Linux and macOS.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The open temporary file and its name; or no handle with the refusal.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the creation.</exception>
    private (FsHandle? Handle, string Name, PathDecision Decision) CreateTemporary(FsHandle folder, CreatePermissions permissions, string input)
    {
        // A short fixed name keeps a destination name of 255 characters creatable; a collision draws another name. The
        // name is built from the contract's constants, so IsTemporaryName always recognizes it
        for (var attempt = 0; attempt < MaxTemporaryAttempts; attempt++)
        {
            var name = TemporaryPrefix + RandomNumberGenerator.GetHexString(TemporaryDigits, lowercase: true) + TemporarySuffix;
            var created = Primitives.CreateFile(folder, name, permissions);
            switch (created.Status)
            {
                case ChangeStatus.Done:
                    return (created.Handle, name, PathDecision.Allow(input));
                case ChangeStatus.Exists:
                    continue;
                case ChangeStatus.AccessDenied:
                    throw Denied(input);
                default:
                    return (null, string.Empty, PathDecision.Refuse(PathFault.Changed, input));
            }
        }

        return (null, string.Empty, PathDecision.Refuse(PathFault.Changed, input));
    }

    /// <summary>
    ///     Removes a temporary name after a failed write, keeping the original failure.
    /// </summary>
    /// <param name="folder">The verified folder.</param>
    /// <param name="name">The temporary name.</param>
    private void RemoveTemporary(FsHandle folder, string name)
    {
        try
        {
            Primitives.DeleteChild(folder, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the write's own failure is what the caller must see
        }
    }

    /// <summary>
    ///     Decides whether a name in a folder holds, without following a link, the entry of an identity, from the name's
    ///     metadata.
    /// </summary>
    /// <remarks>
    ///     The metadata is read without opening the entry, so an output whose kept permissions forbid reading it (mode
    ///     0200 or 0000) is still confirmed. A denial of the metadata is not a confirmation: it returns false, which the
    ///     caller reports as <see cref="PathFault.Changed"/> (fail closed).
    /// </remarks>
    /// <param name="folder">The folder.</param>
    /// <param name="name">The name.</param>
    /// <param name="identity">The expected identity.</param>
    /// <returns>True when the name is that entry and not a link.</returns>
    private bool NameIs(FsHandle folder, string name, FileIdentity identity)
    {
        ChildMetadata? current;
        try
        {
            current = Primitives.StatChild(folder, name);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        return current is not null && current.Kind != EntryKind.Link && current.Identity == identity;
    }

    /// <summary>
    ///     A temporary file a stale-temporary cleanup decided to remove.
    /// </summary>
    /// <param name="Name">The file's name in the folder.</param>
    /// <param name="Identity">The identity read from the opened file, which its name must still hold at the removal.</param>
    /// <param name="Reduced">True when reaching the file ran with reduced guarantees.</param>
    private readonly record struct StaleTemporary(string Name, FileIdentity Identity, bool Reduced);

    /// <summary>
    ///     A read-only, seekable view of a file a conditional deletion inspects, over the handle the deletion holds.
    /// </summary>
    /// <remarks>
    ///     Reads go to the opened handle at the stream's own position (<see cref="RandomAccess"/>), so the predicate
    ///     always reads the file that will be deleted, never whatever its name names now, and the position starts at zero
    ///     whatever the handle's own file position is. The stream does not own the handle: disposing it only marks it
    ///     closed, after which every member throws <see cref="ObjectDisposedException"/>, so a stream kept beyond the
    ///     predicate cannot read the file. Writing and changing the length throw <see cref="NotSupportedException"/>.
    ///     Not thread-safe, like other streams.
    /// </remarks>
    private sealed class InspectionStream : Stream
    {
        /// <summary>The opened file's native handle, owned by the deletion.</summary>
        private readonly Microsoft.Win32.SafeHandles.SafeFileHandle _handle;

        /// <summary>The position of the next read.</summary>
        private long _position;

        /// <summary>True once the stream was disposed.</summary>
        private bool _closed;

        /// <summary>
        ///     Initializes a new instance of the <see cref="InspectionStream"/> class over an opened file.
        /// </summary>
        /// <param name="entry">The opened file; it stays owned by the caller.</param>
        /// <exception cref="InvalidOperationException">Thrown when the handle holds no native handle.</exception>
        public InspectionStream(FsHandle entry) =>
            _handle = entry.Native ?? throw new InvalidOperationException("The handle has no native file handle to read from.");

        /// <inheritdoc/>
        public override bool CanRead => !_closed;

        /// <inheritdoc/>
        public override bool CanSeek => !_closed;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length
        {
            get
            {
                ThrowIfClosed();
                return RandomAccess.GetLength(_handle);
            }
        }

        /// <inheritdoc/>
        public override long Position
        {
            get
            {
                ThrowIfClosed();
                return _position;
            }

            set
            {
                ThrowIfClosed();
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }

        /// <inheritdoc/>
        /// <remarks>Does nothing: nothing is ever written.</remarks>
        public override void Flush() => ThrowIfClosed();

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }

        /// <inheritdoc/>
        public override int Read(Span<byte> buffer)
        {
            ThrowIfClosed();
            var read = RandomAccess.Read(_handle, buffer, _position);
            _position += read;
            return read;
        }

        /// <inheritdoc/>
        /// <remarks>Reads synchronously: the handle was opened for synchronous I/O.</remarks>
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        /// <inheritdoc/>
        /// <remarks>Reads synchronously: the handle was opened for synchronous I/O.</remarks>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin)
        {
            ThrowIfClosed();
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => RandomAccess.GetLength(_handle) + offset,
                _ => throw new ArgumentException("The seek origin is not valid.", nameof(origin)),
            };
            if (target < 0)
            {
                throw new IOException("An attempt was made to move the position before the beginning of the stream.");
            }

            _position = target;
            return target;
        }

        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">Always: the inspected file is never changed.</exception>
        public override void SetLength(long value) =>
            throw new NotSupportedException("The stream of an inspected file is read-only.");

        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">Always: the inspected file is never changed.</exception>
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("The stream of an inspected file is read-only.");

        /// <inheritdoc/>
        /// <remarks>Marks the stream closed; the handle stays open for the deletion that owns it.</remarks>
        protected override void Dispose(bool disposing)
        {
            _closed = true;
            base.Dispose(disposing);
        }

        /// <summary>
        ///     Throws when the stream was disposed.
        /// </summary>
        /// <exception cref="ObjectDisposedException">Thrown when the stream was disposed.</exception>
        private void ThrowIfClosed() => ObjectDisposedException.ThrowIf(_closed, this);
    }
}
