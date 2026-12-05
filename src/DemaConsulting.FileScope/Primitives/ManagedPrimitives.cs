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
    ///     Initializes a new instance of the <see cref="ManagedPrimitives"/> class.
    /// </summary>
    private ManagedPrimitives()
    {
    }

    /// <summary>
    ///     Gets the shared instance.
    /// </summary>
    public static ManagedPrimitives Instance { get; } = new();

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
        ArgumentNullException.ThrowIfNull(name);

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
            return new ChildResult(
                new FsHandle(info.FullName, File.OpenHandle(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)),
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
        ArgumentNullException.ThrowIfNull(name);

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
        return new EntryFacts(KindOf(path), 1, IdentityOf(path), LocalityOf(path));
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
