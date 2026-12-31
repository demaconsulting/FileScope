using System.Security.Cryptography;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The <c>System.IO</c> implementation of the primitives, for platforms without a native implementation and for
///     contained scopes that explicitly accept reduced guarantees.
/// </summary>
/// <remarks>
///     A handle holds a full path (and, for a file, an open file handle); child opens join names to that path, links
///     are detected with <see cref="FileSystemInfo.LinkTarget"/>, and identity is derived from the real path. Every
///     operation re-resolves a path, so a concurrent change between a check and a use is not detected: the
///     implementation reports <see cref="PrimitiveCapabilities.None"/>, and the Policy subsystem uses it for a contained
///     scope only with an explicit opt-in. Stateless and thread-safe.
/// </remarks>
internal sealed class ManagedPrimitives : IFileSystemPrimitives
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ManagedPrimitives"/> class; production code uses
    ///     <see cref="Instance"/>, and tests create an instance to set <see cref="BeforeNameDeletion"/> or
    ///     <see cref="BeforeNameMove"/>.
    /// </summary>
    internal ManagedPrimitives()
    {
    }

    /// <summary>
    ///     Gets the shared instance.
    /// </summary>
    public static ManagedPrimitives Instance { get; } = new();

    /// <summary>
    ///     Gets an action run with the full path in <see cref="DeleteOpened"/> and <see cref="DeleteChild"/> after the
    ///     name is checked and before it is deleted by path; a seam for tests of that window, never set in production.
    /// </summary>
    internal Action<string>? BeforeNameDeletion { get; init; }

    /// <summary>
    ///     Gets an action run with the source's full path in <see cref="MoveName"/> after the checks and before the
    ///     move; a seam for tests of that window, never set in production.
    /// </summary>
    internal Action<string>? BeforeNameMove { get; init; }

    /// <inheritdoc/>
    public PrimitiveCapabilities Capabilities => PrimitiveCapabilities.None;

    /// <inheritdoc/>
    public bool HardLinkPathsAmbiguous => false;

    /// <inheritdoc/>
    public PathRules Rules => PathRules.Current;

    /// <inheritdoc/>
    /// <remarks>False: System.IO opens files sharing deletion on Linux and macOS, and nothing here is race-safe.</remarks>
    public bool OpenedNamesPinned => false;

    /// <inheritdoc/>
    public FsHandle OpenRoot(string fullyQualifiedPath)
    {
        ArgumentNullException.ThrowIfNull(fullyQualifiedPath);
        NativeComponent.RequireFullPath(fullyQualifiedPath, PathRules.Current);

        // Follow links in the trusted path and remember the entry by its final real path
        var info = Resolve(new FileInfo(fullyQualifiedPath));
        if (Directory.Exists(info.FullName))
        {
            return new FsHandle(info.FullName, null);
        }

        if (File.Exists(info.FullName))
        {
            return new FsHandle(info.FullName, File.OpenHandle(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        }

        throw new FileNotFoundException($"'{fullyQualifiedPath}' does not exist.", fullyQualifiedPath);
    }

    /// <inheritdoc/>
    public FsHandle ReopenDirectory(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new FsHandle(PathOf(folder), null);
    }

    /// <inheritdoc/>
    public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var path = Path.Join(PathOf(folder), name);
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);

        // A link is reported, not opened (the check and a later open are not atomic here)
        if (info.LinkTarget is not null)
        {
            return new ChildResult(null, ChildStatus.Link);
        }

        if (!info.Exists)
        {
            return new ChildResult(null, ChildStatus.NotFound);
        }

        if (info is DirectoryInfo)
        {
            return new ChildResult(new FsHandle(info.FullName, null), ChildStatus.Opened);
        }

        if (intent == OpenIntent.ReadFolder)
        {
            return new ChildResult(null, ChildStatus.NotDirectory);
        }

        try
        {
            // A file to be inspected and deleted shares deletion too, so this name-based fallback can delete it by path
            // while the handle is held (on Windows a held name without delete sharing cannot be removed)
            var share = intent == OpenIntent.DeleteFile ? FileShare.Read | FileShare.Delete : FileShare.ReadWrite;
            return new ChildResult(
                new FsHandle(info.FullName, File.OpenHandle(info.FullName, FileMode.Open, FileAccess.Read, share)),
                ChildStatus.Opened);
        }
        catch (UnauthorizedAccessException)
        {
            return new ChildResult(null, ChildStatus.AccessDenied);
        }
        catch (FileNotFoundException)
        {
            return new ChildResult(null, ChildStatus.NotFound);
        }
    }

    /// <inheritdoc/>
    public string? ReadLink(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var path = Path.Join(PathOf(folder), name);
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget;
    }

    /// <inheritdoc/>
    public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) =>
        KernelResult.Defer;

    /// <inheritdoc/>
    public EntryFacts GetInfo(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        // Identity is derived from the real path, which is the only identity System.IO offers on every platform
        var path = PathOf(handle);
        var kind = KindOf(path);
        var length = kind == EntryKind.File ? new FileInfo(path).Length : 0;
        var lastWrite = kind == EntryKind.Folder ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);
        return new EntryFacts(kind, 1, IdentityOf(path), LocalityOf(path))
        {
            Length = length,
            LastWriteTimeUtc = lastWrite,
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Never <see cref="FileSystemLocality.Local"/>: System.IO cannot identify the file system that holds an entry,
    ///     so a contained scope on these primitives always runs with the reduced guarantees it accepted.
    /// </remarks>
    public FileSystemLocality GetLocality(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return LocalityOf(PathOf(handle));
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Always <see langword="null"/>: System.IO cannot identify the mount that holds an entry, so these primitives do
    ///     not claim <see cref="PrimitiveCapabilities.HandleMount"/> and the contained walk cannot check mount
    ///     boundaries (the scope reports no race safety).
    /// </remarks>
    public ulong? GetMountId(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return null;
    }

    /// <inheritdoc/>
    public string? GetRealPath(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return Resolve(new FileInfo(PathOf(handle))).FullName;
    }

    /// <inheritdoc/>
    public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new DirectoryInfo(PathOf(folder))
            .EnumerateFileSystemInfos()
            .Select(info => new DirectoryEntry(info.Name, KindOf(info)))
            .ToList();
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Does nothing: the managed implementation offers no race-safe guarantees, so there is no in-progress change
    ///     its name-based checks could wait for.
    /// </remarks>
    public void SynchronizeFolder(FsHandle folder) => ArgumentNullException.ThrowIfNull(folder);

    /// <inheritdoc/>
    /// <remarks>
    ///     <see cref="FileMode.CreateNew"/> by joined path: exclusive (an existing name, including a link, fails), but the
    ///     folder is named again, so a folder swapped for a link after the walk redirects the creation (reduced
    ///     guarantees, threat model R11). The file is opened sharing deletion so that its name can be replaced while it is
    ///     held.
    /// </remarks>
    public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var path = Path.Join(PathOf(folder), name);
        if (NameExists(path))
        {
            return new CreateResult(null, ChangeStatus.Exists);
        }

        try
        {
            var native = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            var handle = new FsHandle(path, native);
            if (permissions == CreatePermissions.OwnerOnly)
            {
                handle.CloseOnFailure(created =>
                {
                    SetPermissions(created, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    return created;
                });
            }

            return new CreateResult(handle, ChangeStatus.Done);
        }
        catch (DirectoryNotFoundException)
        {
            return new CreateResult(null, ChangeStatus.NotFound);
        }
        catch (UnauthorizedAccessException)
        {
            return new CreateResult(null, ChangeStatus.AccessDenied);
        }
        catch (IOException) when (NameExists(path))
        {
            return new CreateResult(null, ChangeStatus.Exists);
        }
    }

    /// <inheritdoc/>
    public ChangeStatus CreateFolder(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var parent = PathOf(folder);
        var path = Path.Join(parent, name);
        if (!Directory.Exists(parent))
        {
            return ChangeStatus.NotFound;
        }

        if (NameExists(path))
        {
            return ChangeStatus.Exists;
        }

        try
        {
            Directory.CreateDirectory(path);
            return ChangeStatus.Done;
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     <see cref="File.Move(string, string, bool)"/> with overwrite by joined paths; a link at the destination is
    ///     replaced as a name.
    /// </remarks>
    public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(source);
        RequireName(sourceName);
        RequireName(destinationName);

        var parent = PathOf(folder);
        File.Move(Path.Join(parent, sourceName), Path.Join(parent, destinationName), overwrite: true);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Name-based, like every operation of this fallback, and without any race-safe guarantee: the entries decided
    ///     on (<paramref name="expectedSource"/>, <paramref name="replacing"/>) are not compared, because the identity
    ///     this fallback reports is derived from the path, so a comparison would compare a path with itself (threat model
    ///     R11). .NET has no exclusive
    ///     rename, so a move that must not replace cannot be made without a check and then a rename, which is never done:
    ///     an existing destination is reported as <see cref="ChangeStatus.Exists"/> and a free one fails with an
    ///     <see cref="IOException"/>, nothing moved. A move that replaces (a file or a link name) is
    ///     <see cref="File.Move(string, string, bool)"/> with overwrite by joined paths, which replaces a link at the
    ///     destination as a name; a folder is never replaced. A folder is never moved, but a link, also a dangling one,
    ///     is moved as the link name, except a link to a folder: <see cref="File.Move(string, string, bool)"/> reports
    ///     it as a missing file and <see cref="Directory.Move"/> cannot replace, and deleting the destination first would
    ///     be a check and then an act, so a folder link fails with an <see cref="IOException"/>, nothing moved. A
    ///     source or folder removed during the move is <see cref="ChangeStatus.NotFound"/>.
    /// </remarks>
    public ChangeStatus MoveName(
        FsHandle sourceFolder,
        string sourceName,
        FsHandle destinationFolder,
        string destinationName,
        ChildMetadata expectedSource,
        ChildMetadata? replacing)
    {
        ArgumentNullException.ThrowIfNull(sourceFolder);
        RequireName(sourceName);
        ArgumentNullException.ThrowIfNull(destinationFolder);
        RequireName(destinationName);

        var from = Path.Join(PathOf(sourceFolder), sourceName);
        var to = Path.Join(PathOf(destinationFolder), destinationName);
        if (!NameExists(from))
        {
            return ChangeStatus.NotFound;
        }

        if (replacing is null)
        {
            return NameExists(to)
                ? ChangeStatus.Exists
                : throw new IOException("The name-based fallback has no exclusive rename, so a move that must not replace is not made.");
        }

        // Classify a link before testing for a folder: a link to a folder is moved as a name, a real folder never is
        var link = IsLink(from);
        if (!link && Directory.Exists(from))
        {
            return ChangeStatus.Exists;
        }

        if (link && Directory.Exists(from))
        {
            // File.Move reports a folder link as a missing file (verified on Windows and Linux) and Directory.Move cannot
            // replace, and deleting the destination first would be a check and then an act, so fail closed
            throw new IOException("The name-based fallback cannot move a folder link by replacing a name.");
        }

        try
        {
            BeforeNameMove?.Invoke(from);
            File.Move(from, to, overwrite: true);
            return ChangeStatus.Done;
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }
        catch (FileNotFoundException)
        {
            // The source name is gone
            return ChangeStatus.NotFound;
        }
        catch (DirectoryNotFoundException)
        {
            return ChangeStatus.NotFound;
        }
    }

    /// <inheritdoc/>
    /// <remarks>The file's open handle through <c>RandomAccess.FlushToDisk</c>, as the native implementations.</remarks>
    public void FlushFile(FsHandle file) => FileSystemPrimitives.FlushToDisk(file);

    /// <inheritdoc/>
    /// <remarks>
    ///     Does nothing: .NET cannot open a folder as a file to flush it, and a managed folder handle holds only its path.
    ///     A contained scope on this fallback reports reduced guarantees anyway; a durable write here flushes its content
    ///     but not the folder (threat model R25).
    /// </remarks>
    public void FlushFolder(FsHandle folder) => ArgumentNullException.ThrowIfNull(folder);

    /// <inheritdoc/>
    /// <remarks>
    ///     Name-based and reduced (threat model R11): it is <see cref="DeleteChild"/>. The entry decided on is not
    ///     compared, because the identity this fallback reports is derived from the path, so a re-check would compare a
    ///     path with itself.
    /// </remarks>
    public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return DeleteChild(folder, name);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     A link is removed as the link (<see cref="Directory.Delete(string)"/> for a folder link on Windows,
    ///     <see cref="File.Delete"/> otherwise, neither of which follows it); a folder that is not a link is not removed.
    /// </remarks>
    public ChangeStatus DeleteChild(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var path = Path.Join(PathOf(folder), name);
        if (!NameExists(path))
        {
            return ChangeStatus.NotFound;
        }

        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (info is DirectoryInfo && info.LinkTarget is null)
        {
            return ChangeStatus.IsFolder;
        }

        try
        {
            BeforeNameDeletion?.Invoke(path);
            if (info is DirectoryInfo && OperatingSystem.IsWindows())
            {
                Directory.Delete(path);
            }
            else
            {
                File.Delete(path);
            }

            return ChangeStatus.Done;
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }
        catch (DirectoryNotFoundException)
        {
            // The name or the folder holding it was removed since the check
            return ChangeStatus.NotFound;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     A link, a file (a read-only one after its attribute is cleared), or an empty folder is removed by name; a
    ///     folder that still has entries is <see cref="ChangeStatus.IsFolder"/>. Name-based, like every operation of
    ///     this fallback.
    /// </remarks>
    public ChangeStatus DeleteTreeEntry(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var path = Path.Join(PathOf(folder), name);
        if (!NameExists(path))
        {
            return ChangeStatus.NotFound;
        }

        var status = DeleteChild(folder, name);
        if (status != ChangeStatus.IsFolder && !(status == ChangeStatus.AccessDenied && OperatingSystem.IsWindows()))
        {
            return status;
        }

        try
        {
            if (status == ChangeStatus.IsFolder)
            {
                Directory.Delete(path, recursive: false);
                return ChangeStatus.Done;
            }

            // A read-only file: clear the attribute of the file itself, then delete it
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return ChangeStatus.Done;
        }
        catch (DirectoryNotFoundException)
        {
            return ChangeStatus.NotFound;
        }
        catch (FileNotFoundException)
        {
            return ChangeStatus.NotFound;
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }
        catch (IOException) when (status == ChangeStatus.IsFolder && Directory.Exists(path))
        {
            // The folder still has entries
            return ChangeStatus.IsFolder;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Name based, like every operation of this fallback: a missing name is <see cref="ChangeStatus.NotFound"/>, a
    ///     link (<see cref="FileSystemInfo.LinkTarget"/>) is <see cref="ChangeStatus.Link"/>, anything that is not a folder
    ///     is <see cref="ChangeStatus.NotFolder"/>, and a folder is removed with
    ///     <see cref="Directory.Delete(string, bool)"/> without recursion, which fails for a folder with entries
    ///     (<see cref="ChangeStatus.NotEmpty"/>). The check and the removal are separate steps by path, so a concurrent
    ///     swap is not detected (reduced guarantees).
    /// </remarks>
    public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var path = Path.Join(PathOf(folder), name);
        if (!NameExists(path))
        {
            return ChangeStatus.NotFound;
        }

        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (info.LinkTarget is not null)
        {
            return ChangeStatus.Link;
        }

        if (info is not DirectoryInfo)
        {
            return ChangeStatus.NotFolder;
        }

        try
        {
            Directory.Delete(path, recursive: false);
            return ChangeStatus.Done;
        }
        catch (DirectoryNotFoundException)
        {
            return ChangeStatus.NotFound;
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }
        catch (IOException) when (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
        {
            // The folder still has entries
            return ChangeStatus.NotEmpty;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Name based, like every operation of this fallback: the name must still be a regular file, not a link, whose
    ///     identity (derived from its real path) is the identity of <paramref name="expected"/>, or the status is
    ///     <see cref="ChangeStatus.Changed"/>; the file is then deleted by path with <see cref="File.Delete"/>. A name or
    ///     folder that is gone, during the check or the deletion, is <see cref="ChangeStatus.NotFound"/>. The check and the
    ///     deletion are separate steps, so a concurrent replacement is not detected, and <see cref="File.Delete"/> reports
    ///     no missing file, so a file another process removes in the instant between them is reported as deleted
    ///     (reduced guarantees, threat model R11).
    /// </remarks>
    public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(expected);

        var path = Path.Join(PathOf(folder), name);
        try
        {
            // The name must still be the inspected regular file immediately before it is deleted by path
            var current = StatChild(folder, name);
            if (current is null)
            {
                return ChangeStatus.NotFound;
            }

            if (current.Kind != EntryKind.File || current.Identity != expected.Identity)
            {
                return ChangeStatus.Changed;
            }

            BeforeNameDeletion?.Invoke(path);
            File.Delete(path);
            return ChangeStatus.Done;
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }
        catch (FileNotFoundException)
        {
            return ChangeStatus.NotFound;
        }
        catch (DirectoryNotFoundException)
        {
            // The folder holding the name was removed or renamed away since it was opened (by path, in this fallback)
            return ChangeStatus.NotFound;
        }
    }

    /// <inheritdoc/>
    public UnixFileMode? GetPermissions(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        return handle.Native is { } native ? File.GetUnixFileMode(native) : File.GetUnixFileMode(PathOf(handle));
    }

    /// <inheritdoc/>
    public void SetPermissions(FsHandle handle, UnixFileMode mode)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        if (handle.Native is { } native)
        {
            File.SetUnixFileMode(native, mode);
        }
        else
        {
            File.SetUnixFileMode(PathOf(handle), mode);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Name based, like every operation here: a link is reported without its identity, and any other entry with the
    ///     identity derived from its real path and, outside Windows, its permission bits read by path. The link count is
    ///     not readable by path, so it is reported as one (threat model R11): a hard-linked destination is not refused
    ///     here, a limit the reduced guarantees of this fallback already state.
    /// </remarks>
    public ChildMetadata? StatChild(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var path = Path.Join(PathOf(folder), name);
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (info.LinkTarget is not null)
        {
            return new ChildMetadata(EntryKind.Link, default, null, 1);
        }

        if (!info.Exists)
        {
            return null;
        }

        UnixFileMode? permissions = null;
        if (!OperatingSystem.IsWindows())
        {
            permissions = File.GetUnixFileMode(path);
        }

        return new ChildMetadata(KindOf(path), IdentityOf(path), permissions, 1);
    }

    /// <summary>
    ///     Decides whether any entry, including a link (even a dangling one), has a path.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True when a file, folder, or link exists at the path.</returns>
    private static bool NameExists(string path) =>
        File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;

    /// <summary>
    ///     Decides whether the entry at a path is itself a link (a symbolic link or a junction), without following it.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True when the entry is a link, even a dangling one.</returns>
    private static bool IsLink(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget is not null;
    }

    /// <summary>
    ///     Classifies an entry by path, following links.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>Folder, file, or other.</returns>
    private static EntryKind KindOf(string path)
    {
        if (Directory.Exists(path))
        {
            return EntryKind.Folder;
        }

        return File.Exists(path) ? EntryKind.File : EntryKind.Other;
    }

    /// <summary>
    ///     Classifies a listed entry without following it.
    /// </summary>
    /// <param name="info">The listed entry.</param>
    /// <returns>Link, folder, or file.</returns>
    private static EntryKind KindOf(FileSystemInfo info)
    {
        if (info.LinkTarget is not null)
        {
            return EntryKind.Link;
        }

        return info is DirectoryInfo ? EntryKind.Folder : EntryKind.File;
    }

    /// <summary>
    ///     Validates a name before it is joined to a folder path, the contract at the boundary of every call here.
    /// </summary>
    /// <remarks>
    ///     Every name is validated as a proposed one (<see cref="NameUse.New"/>): this backend builds Win32 paths on
    ///     Windows, which remove a trailing dot or space silently, so a name that ends with one would act on another
    ///     name than the one that was decided on, as would an embedded separator or a '.' or '..' name when the path is
    ///     joined.
    /// </remarks>
    /// <param name="name">The name.</param>
    /// <returns>The same name.</returns>
    /// <exception cref="PathException">Thrown when the name does not satisfy the contract.</exception>
    private static void RequireName(string name) => NativeComponent.Require(name, PathRules.Current, NameUse.New);

    /// <summary>
    ///     Returns the path a managed handle refers to.
    /// </summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The path.</returns>
    /// <exception cref="ArgumentException">Thrown for a handle that was not created by the managed implementation.</exception>
    private static string PathOf(FsHandle handle) =>
        handle.Path ?? throw new ArgumentException("The handle was not opened by the managed primitives.", nameof(handle));

    /// <summary>
    ///     Resolves every link in a path, component by component, to the final real path.
    /// </summary>
    /// <param name="info">The entry.</param>
    /// <returns>The entry at its final real path.</returns>
    private static FileSystemInfo Resolve(FileSystemInfo info)
    {
        var full = info.FullName;
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var current = root;
        foreach (var segment in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Join(current, segment);
            FileSystemInfo entry = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            var target = entry.ResolveLinkTarget(returnFinalTarget: true);
            current = target?.FullName ?? entry.FullName;
        }

        return Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
    }

    /// <summary>
    ///     Derives a stable identity from a real path, compared under the platform's identity rule.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The identity.</returns>
    private static FileIdentity IdentityOf(string path)
    {
        var real = Resolve(new FileInfo(path)).FullName;
        var key = PathIdentity.Prepare(real);
        if (IdentityRules.Current != IdentityRule.Ordinal)
        {
            key = key.ToUpperInvariant();
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return new FileIdentity(0, new UInt128(BitConverter.ToUInt64(hash, 0), BitConverter.ToUInt64(hash, 8)));
    }

    /// <summary>
    ///     Classifies an entry's file system from the path text alone: a Windows UNC path is on a network share, and
    ///     anything else is unknown.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>Network for a UNC path on Windows; Unknown otherwise (never Local).</returns>
    private static FileSystemLocality LocalityOf(string path) =>
        OperatingSystem.IsWindows() && path.StartsWith(@"\\", StringComparison.Ordinal)
            ? FileSystemLocality.Network
            : FileSystemLocality.Unknown;
}
