namespace DemaConsulting.FileScope;

/// <summary>
///     The allowed roots of a scope, captured as real paths when the scope is created and, in the contained link
///     modes, held open by handle for the scope's lifetime.
/// </summary>
/// <remarks>
///     A boundary checked only by path text moves when a folder above a root is renamed or replaced by a link.
///     Capturing each root's real path from its open handle, and starting every contained walk from that held handle,
///     keeps the boundary where it was when the scope was created. A root is a folder, or a single regular file,
///     which behaves exactly like a folder root that contains only that file: the held handle is the folder that holds
///     the file, and only the file's name is admitted below it. The root set only opens and classifies the roots:
///     the fail-closed decisions (primitives without race-safe operations, roots not on a known local file system) are
///     made by <see cref="Scope"/> when a scope is created, which is the only constructor of a root set outside the
///     tests, so a caller must apply them before relying on a contained root set. Immutable after creation and safe for
///     concurrent use; <see cref="Dispose"/> closes the held handles and must not race with walks that use them.
/// </remarks>
internal sealed class RootSet : IDisposable
{
    /// <summary>The hint of the refusal of a root that is neither a regular file nor a folder.</summary>
    private const string NotARootHint = "pass an existing regular file or folder as a root";

    /// <summary>
    ///     Initializes a new instance of the <see cref="RootSet"/> class.
    /// </summary>
    /// <param name="primitives">The primitives every walk uses.</param>
    /// <param name="baseDirectory">The normalized base folder.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="hasRaceSafety">False when the scope runs with reduced guarantees.</param>
    /// <param name="acceptsReducedGuarantees">True when the caller accepted reduced guarantees.</param>
    /// <param name="roots">The held roots.</param>
    private RootSet(
        IFileSystemPrimitives primitives,
        string baseDirectory,
        LinkMode mode,
        bool hasRaceSafety,
        bool acceptsReducedGuarantees,
        IReadOnlyList<HeldRoot> roots)
    {
        Primitives = primitives;
        BaseDirectory = baseDirectory;
        Mode = mode;
        HasRaceSafety = hasRaceSafety;
        AcceptsReducedGuarantees = acceptsReducedGuarantees;
        Roots = roots;
    }

    /// <summary>
    ///     Gets the primitives every walk of this scope uses (the managed primitives when the scope accepted reduced
    ///     guarantees on a platform without race-safe operations).
    /// </summary>
    public IFileSystemPrimitives Primitives { get; }

    /// <summary>
    ///     Gets the normalized base folder that relative paths are resolved against.
    /// </summary>
    public string BaseDirectory { get; }

    /// <summary>
    ///     Gets the link mode.
    /// </summary>
    public LinkMode Mode { get; }

    /// <summary>
    ///     Gets a value indicating whether the scope enforces roots (the within and block modes).
    /// </summary>
    public bool IsContained => Mode != LinkMode.Follow;

    /// <summary>
    ///     Gets a value indicating whether every operation is race-safe: false when the primitives lack a race-safe
    ///     operation or a root is not on a known local file system, both of which a scope accepts only with reduced
    ///     guarantees.
    /// </summary>
    /// <remarks>
    ///     Describes the scope as created. A file system that is not local can be mounted inside a local root at any
    ///     time, so only the <see cref="PathDecision.ReducedGuarantees"/> marker of each operation tells whether that
    ///     operation crossed one.
    /// </remarks>
    public bool HasRaceSafety { get; }

    /// <summary>
    ///     Gets a value indicating whether the caller accepted reduced guarantees, so that roots, folders, and entries on
    ///     file systems not known to be local are allowed in the contained modes instead of refused.
    /// </summary>
    public bool AcceptsReducedGuarantees { get; }

    /// <summary>
    ///     Gets the held roots; empty in the follow mode.
    /// </summary>
    public IReadOnlyList<HeldRoot> Roots { get; }

    /// <summary>
    ///     Gets the lexical rules of the primitives.
    /// </summary>
    public PathRules Rules => Primitives.Rules;

    /// <summary>
    ///     Opens the roots of a scope.
    /// </summary>
    /// <remarks>
    ///     Each root is resolved against the base folder, opened through the primitives (following links, because
    ///     folders above and at a root are trusted), and replaced by the real path of the open handle. A root that is an
    ///     existing regular file becomes a file root: the folder that holds it is held instead, as for a folder root, and
    ///     the file's name (as written, never followed) is the one name admitted below it. Duplicate and
    ///     nested roots are kept. In the contained modes the root handles stay open until <see cref="Dispose"/>. A root is
    ///     classified as local (<see cref="HeldRoot.IsLocal"/>) only when its file system is positively identified as
    ///     local (for a file root, both the file's and its folder's) and it is not written as a network path, because the
    ///     policy's hard-link and removed-name refusals rely
    ///     on the local kernel serializing name changes. Nothing is refused for that classification or for the
    ///     primitives' capabilities here: <see cref="Scope"/> refuses them when it creates a contained scope, unless the
    ///     caller accepted reduced guarantees, and <see cref="HasRaceSafety"/> reports them.
    /// </remarks>
    /// <param name="primitives">The primitives every walk will use.</param>
    /// <param name="baseDirectory">The fully qualified base folder.</param>
    /// <param name="roots">The roots, relative to the base or fully qualified; required in the contained modes.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="acceptReducedGuarantees">
    ///     True when the caller accepted reduced guarantees, so that folders and entries not on a known local file system
    ///     are allowed during walks (and mark their operations as reduced) instead of refused.
    /// </param>
    /// <returns>The open root set.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument or a root is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.Unsupported"/> when the base is not fully qualified; with
    ///     <see cref="PathFault.InvalidOption"/> when roots are given in the follow mode or missing in a contained mode;
    ///     with <see cref="PathFault.NotFound"/> when a root does not exist or is neither a regular file nor a folder (a
    ///     device, pipe, or socket); with <see cref="PathFault.ShortName"/> when a file root is written with a short (8.3)
    ///     name on Windows; and with a form fault for a root that cannot be resolved.
    /// </exception>
    public static RootSet Open(
        IFileSystemPrimitives primitives,
        string baseDirectory,
        IEnumerable<string> roots,
        LinkMode mode,
        bool acceptReducedGuarantees)
    {
        ArgumentNullException.ThrowIfNull(primitives);
        ArgumentNullException.ThrowIfNull(baseDirectory);
        ArgumentNullException.ThrowIfNull(roots);

        // The base must be fully qualified: the process working directory is never used
        var rules = primitives.Rules;
        var parsedBase = PathSyntax.Parse(baseDirectory, rules);
        PathNormalizer.ThrowIfUnresolvable(parsedBase);
        if (!parsedBase.IsFullyQualified)
        {
            throw new PathException(PathFault.Unsupported, baseDirectory, "pass a fully qualified base folder");
        }

        var normalizedBase = PathNormalizer.Normalize(parsedBase);
        var rootList = roots.ToList();

        // Roots belong to the contained modes, which need at least one
        if (mode == LinkMode.Follow)
        {
            if (rootList.Count > 0)
            {
                throw new PathException(PathFault.InvalidOption, rootList[0], "roots apply only to the within and block modes");
            }

            return new RootSet(primitives, normalizedBase, mode, hasRaceSafety: true, acceptReducedGuarantees, []);
        }

        if (rootList.Count == 0)
        {
            throw new PathException(PathFault.InvalidOption, string.Empty, "give at least one root for the within and block modes");
        }

        // Open every root and capture its real path; close what was opened if any root fails
        var held = new List<HeldRoot>();
        try
        {
            foreach (var root in rootList)
            {
                held.Add(OpenRoot(primitives, normalizedBase, root, rules));
            }
        }
        catch
        {
            foreach (var root in held)
            {
                root.Dispose();
            }

            throw;
        }

        // Race safety needs every race-safe operation and every root on a known local file system
        var raceSafe = (primitives.Capabilities & PrimitiveCapabilities.RaceSafe) == PrimitiveCapabilities.RaceSafe &&
                       held.All(root => root.IsLocal);
        return new RootSet(primitives, normalizedBase, mode, raceSafe, acceptReducedGuarantees, held);
    }

    /// <summary>
    ///     Finds the deepest root that contains a resolved path, matching the root's requested or real spelling.
    /// </summary>
    /// <remarks>
    ///     A file root is a folder root that contains only its file: it contains the path of that one file and nothing
    ///     else (see <see cref="HeldRoot.Admits"/>). A folder root that contains the path is preferred, so a file root
    ///     only adds its file to the grant and never narrows a folder root.
    /// </remarks>
    /// <param name="path">The resolved path.</param>
    /// <returns>The root and the path's segments below it, or <see langword="null"/> when no root contains the path.</returns>
    public (HeldRoot Root, IReadOnlyList<string> Relative)? RootFor(ResolvedPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return RootFor(path, fileRoots: false) ?? RootFor(path, fileRoots: true);
    }

    /// <summary>
    ///     Finds the deepest folder root, or the deepest file root, that contains a resolved path.
    /// </summary>
    /// <param name="path">The resolved path.</param>
    /// <param name="fileRoots">True to consider only file roots, false to consider only folder roots.</param>
    /// <returns>The root and the path's segments below it, or <see langword="null"/> when no such root contains the path.</returns>
    private (HeldRoot Root, IReadOnlyList<string> Relative)? RootFor(ResolvedPath path, bool fileRoots)
    {
        var text = path.Text;
        HeldRoot? best = null;
        var bestDepth = -1;
        foreach (var root in Roots.Where(root => root.IsFile == fileRoots))
        {
            foreach (var (rootText, depth) in root.Spellings)
            {
                if (depth > bestDepth && FsPath.IsUnderNormalized(rootText, text, Rules, IdentityRules.Current) &&
                    (!root.IsFile || root.Admits(path.Segments.Skip(depth).ToList())))
                {
                    best = root;
                    bestDepth = depth;
                }
            }
        }

        return best is null ? null : (best, path.Segments.Skip(bestDepth).ToList());
    }

    /// <summary>
    ///     Finds the deepest root whose real path contains a real path.
    /// </summary>
    /// <param name="realPath">The real path of an opened entry.</param>
    /// <returns>The root, or <see langword="null"/> when the real path is under no root.</returns>
    public HeldRoot? RootForRealPath(string realPath)
    {
        ArgumentNullException.ThrowIfNull(realPath);
        ResolvedPath resolved;
        try
        {
            resolved = FsPath.Resolve(BaseDirectory, realPath, Rules);
        }
        catch (PathException)
        {
            return null;
        }

        return Roots
            .Where(root => FsPath.IsUnderNormalized(root.RealPath, resolved.Text, Rules, IdentityRules.Current) &&
                           (!root.IsFile || root.Admits(resolved.Segments.Skip(root.RealSegments.Count).ToList())))
            .OrderByDescending(root => root.RealSegments.Count)
            .FirstOrDefault();
    }

    /// <summary>
    ///     Decides whether an entry is one of the held roots, by identity.
    /// </summary>
    /// <remarks>
    ///     A folder that is itself a held root may be on another mount than the folder that contains it: the caller
    ///     allowed it explicitly, so a contained walk may cross into it (threat model R3).
    /// </remarks>
    /// <param name="identity">The identity of an opened entry.</param>
    /// <returns>True when a held root has that identity.</returns>
    public bool IsRoot(FileIdentity identity) => Roots.Any(root => root.Identity == identity);

    /// <summary>
    ///     Closes the held root handles.
    /// </summary>
    public void Dispose()
    {
        foreach (var root in Roots)
        {
            root.Dispose();
        }
    }

    /// <summary>
    ///     Opens one root and captures its real path.
    /// </summary>
    /// <remarks>
    ///     The root is opened following links, only to learn what it is. A folder is held as it always was. A regular file
    ///     becomes a file root, which is held exactly as a folder root that contains only that file: the folder that
    ///     holds it is opened the same way (the folders above it are followed once and trusted, as above a folder root)
    ///     and the file's name is the one name admitted below it. The name is the one written, so a link at it is not
    ///     followed here: the link mode decides it on every access, as for a link inside a folder root. The root is local
    ///     only when both the file and the folder held for it are on a known local file system, and a file given by a
    ///     short (8.3) alias is refused (every later access spells the long name, which the alias would not admit).
    ///     Every handle opened here is closed on every failure.
    /// </remarks>
    /// <param name="primitives">The primitives.</param>
    /// <param name="baseDirectory">The normalized base folder.</param>
    /// <param name="root">The root as given.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The held root.</returns>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.NotFound"/> for a missing root or one that is neither a regular file nor a
    ///     folder, and with <see cref="PathFault.ShortName"/> for a file written with a short (8.3) name on Windows.
    /// </exception>
    private static HeldRoot OpenRoot(IFileSystemPrimitives primitives, string baseDirectory, string root, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(root);
        var requested = FsPath.Resolve(baseDirectory, root, rules);

        // Open the root following links (folders above and at a root are trusted). Every handle opened below is closed
        // unless it is handed to the held root: 'folder' is the handle to keep, 'file' only the probe of a file root
        FsHandle? file = null;
        var folder = OpenOrNotFound(primitives, requested.Text, root);
        var handedOver = false;
        try
        {
            // A root must be a folder or a regular file; a file root is held as its folder
            var facts = primitives.GetInfo(folder);
            string? leaf = null;
            var fileIsLocal = true;
            if (facts.Kind == EntryKind.File && requested.Segments.Count > 0)
            {
                // The file's own locality is kept: the folder that holds it describes only itself, and the file can be on
                // another file system than its folder (a mounted single file)
                leaf = requested.Segments[^1];
                fileIsLocal = facts.Locality == FileSystemLocality.Local;

                // A short (8.3) alias would be held as the leaf, but every later access spells the long name (an alias is
                // refused as ShortName) and is then not admitted, so the file would be unreadable; refuse it up front
                if (rules.IsWindows && PathSyntax.IsShortNameShape(leaf))
                {
                    throw new PathException(PathFault.ShortName, root);
                }

                requested = new ResolvedPath(requested.Root, requested.Segments.Take(requested.Segments.Count - 1).ToList(), rules);
                var holder = OpenOrNotFound(primitives, requested.Text, root);
                file = folder;
                folder = holder;
                facts = primitives.GetInfo(folder);
            }

            if (facts.Kind != EntryKind.Folder)
            {
                throw new PathException(PathFault.NotFound, root, NotARootHint);
            }

            var realText = primitives.GetRealPath(folder) ?? requested.Text;
            var real = FsPath.Resolve(baseDirectory, realText, rules);

            // A root written as a network path is never local, whatever its server reports; a file root is local only
            // when both the file and the folder held for it are
            var local = fileIsLocal && facts.Locality == FileSystemLocality.Local &&
                        !requested.Root.StartsWith(@"\\", StringComparison.Ordinal);
            var held = new HeldRoot(requested, real, folder, local, leaf)
            {
                Identity = leaf is null ? facts.Identity : null,
                AllowedPath = leaf is null ? real.Text : FsPath.Join(real.Text, [leaf], rules),
            };

            // The held root owns the folder handle from here on
            handedOver = true;
            return held;
        }
        finally
        {
            file?.Dispose();
            if (!handedOver)
            {
                folder.Dispose();
            }
        }
    }

    /// <summary>
    ///     Opens a path as a root, following links, mapping an operating-system failure to a missing root.
    /// </summary>
    /// <param name="primitives">The primitives.</param>
    /// <param name="path">The normalized path to open.</param>
    /// <param name="root">The root as given.</param>
    /// <returns>The open handle.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.NotFound"/> when the path cannot be opened.</exception>
    private static FsHandle OpenOrNotFound(IFileSystemPrimitives primitives, string path, string root)
    {
        try
        {
            return primitives.OpenRoot(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PathException(PathFault.NotFound, root, NotARootHint, ex);
        }
    }
}

/// <summary>
///     One allowed root: its requested and real spellings and its held folder handle; for a file root, the folder that
///     holds the file and the file's name.
/// </summary>
internal sealed class HeldRoot : IDisposable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HeldRoot"/> class.
    /// </summary>
    /// <param name="requested">The root as requested, resolved against the base (for a file root, its folder).</param>
    /// <param name="real">The real path of the opened root (for a file root, its folder).</param>
    /// <param name="handle">The held folder handle.</param>
    /// <param name="isLocal">True when the root is on a known local file system and not written as a network path.</param>
    /// <param name="leafName">The name of the one file a file root admits, or <see langword="null"/> for a folder root.</param>
    public HeldRoot(ResolvedPath requested, ResolvedPath real, FsHandle handle, bool isLocal, string? leafName = null)
    {
        RequestedPath = requested.Text;
        RealPath = real.Text;
        RealSegments = real.Segments;
        Handle = handle;
        IsLocal = isLocal;
        LeafName = leafName;
        AllowedPath = RealPath;
        Spellings = [(RequestedPath, requested.Segments.Count), (RealPath, real.Segments.Count)];
    }

    /// <summary>
    ///     Gets the root as requested, resolved against the base and normalized (for a file root, its folder).
    /// </summary>
    public string RequestedPath { get; }

    /// <summary>
    ///     Gets the real path of the root captured from its handle when the scope was created (for a file root, its
    ///     folder).
    /// </summary>
    public string RealPath { get; }

    /// <summary>
    ///     Gets the real path the root allows: the folder root's real path, or the file's real path for a file root.
    /// </summary>
    public string AllowedPath { get; init; }

    /// <summary>
    ///     Gets the segments of the real path.
    /// </summary>
    public IReadOnlyList<string> RealSegments { get; }

    /// <summary>
    ///     Gets the held folder handle every walk under this root starts from.
    /// </summary>
    public FsHandle Handle { get; }

    /// <summary>
    ///     Gets the name of the one file a file root admits below its folder; <see langword="null"/> for a folder root.
    /// </summary>
    public string? LeafName { get; }

    /// <summary>
    ///     Gets a value indicating whether the root is a single file, treated as a folder root that contains only that file.
    /// </summary>
    public bool IsFile => LeafName is not null;

    /// <summary>
    ///     Gets a value indicating whether the root is on a known local file system (for a file root, the file and its
    ///     folder both) and not written as a network path;
    ///     a scope keeps a root that is not local only when it accepted reduced guarantees.
    /// </summary>
    public bool IsLocal { get; }

    /// <summary>
    ///     Gets the identity of the root folder, read from its handle when the scope was created, or
    ///     <see langword="null"/> when unknown or for a file root (its folder is not granted).
    /// </summary>
    /// <remarks>
    ///     A contained walk never crosses onto another mount, except into a folder that is itself a held root: the
    ///     caller allowed that folder explicitly (see <see cref="RootSet.IsRoot"/>).
    /// </remarks>
    public FileIdentity? Identity { get; init; }

    /// <summary>
    ///     Gets both spellings of the root with their segment counts, for mapping written paths onto the root.
    /// </summary>
    public IReadOnlyList<(string Text, int Depth)> Spellings { get; }

    /// <summary>
    ///     Decides whether the segments below the root's folder are inside the root: always for a folder root, and for a
    ///     file root exactly its one name.
    /// </summary>
    /// <param name="relative">The segments below the root's folder.</param>
    /// <returns>True when the root contains them.</returns>
    public bool Admits(IReadOnlyList<string> relative) =>
        LeafName is null ||
        (relative.Count == 1 &&
         string.Equals(PathIdentity.Prepare(relative[0]), PathIdentity.Prepare(LeafName), PathIdentity.Comparison));

    /// <summary>
    ///     Closes the held handle.
    /// </summary>
    public void Dispose() => Handle.Dispose();
}
