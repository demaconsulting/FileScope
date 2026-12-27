namespace DemaConsulting.FileScope;

/// <summary>
///     The allowed roots of a scope, captured as real paths when the scope is created and, in the contained link
///     modes, held open by handle for the scope's lifetime.
/// </summary>
/// <remarks>
///     A boundary checked only by path text moves when a folder above a root is renamed or replaced by a link.
///     Capturing each root's real path from its open handle, and starting every contained walk from that held handle,
///     keeps the boundary where it was when the scope was created. A root is a folder (everything below it is allowed)
///     or a single regular file (exactly that file is allowed and nothing else in its folder): a file root is held as
///     the file's own handle, which cannot list or open anything, plus its parent folder's handle and its name, so
///     every walk that reaches it opens that one name relative to the held parent and checks its identity. The root set only opens and classifies the roots:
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
    ///     existing regular file becomes a file root (see <see cref="HeldRoot.IsFile"/>); a root that names a link to a
    ///     file or folder is followed once, here, and the real path of its target is captured. Duplicate and
    ///     nested roots are kept. In the contained modes the root handles stay open until <see cref="Dispose"/>. A root is
    ///     classified as local (<see cref="HeldRoot.IsLocal"/>) only when its file system is positively identified as
    ///     local and it is not written as a network path, because the policy's hard-link and removed-name refusals rely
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
    ///     with <see cref="PathFault.NotFound"/> when a root does not exist or is neither a regular file nor a folder
    ///     (a device, pipe, or socket); with <see cref="PathFault.Changed"/> when a file root is renamed, replaced, or
    ///     removed while it is being opened; and with a form fault for a root that cannot be resolved.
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
    ///     A folder root contains itself and everything below it; a file root contains exactly its own path, so the
    ///     segments below a file root are always empty and a sibling, a prefix of its name, its folder, and a path
    ///     below it are all outside it (see <see cref="HeldRoot.Contains"/>).
    /// </remarks>
    /// <param name="path">The resolved path.</param>
    /// <returns>The root and the path's segments below it, or <see langword="null"/> when no root contains the path.</returns>
    public (HeldRoot Root, IReadOnlyList<string> Relative)? RootFor(ResolvedPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var text = path.Text;
        HeldRoot? best = null;
        var bestDepth = -1;
        foreach (var root in Roots)
        {
            foreach (var (rootText, depth) in root.Spellings)
            {
                if (depth > bestDepth && root.Contains(rootText, text, Rules))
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
    public HeldRoot? RootForRealPath(string realPath) => RootsForRealPath(realPath, foldersOnly: false);

    /// <summary>
    ///     Finds the deepest folder root whose real path contains a real path, ignoring file roots.
    /// </summary>
    /// <remarks>
    ///     The settled name confirmation walks the folders between a root and an entry from the root's folder handle, so
    ///     it needs a folder root; a file root holds no folder to walk from, and a hard-linked file reached through a
    ///     folder root keeps that folder root's rules even when a file root names the same path.
    /// </remarks>
    /// <param name="realPath">The real path of an opened entry.</param>
    /// <returns>The folder root, or <see langword="null"/> when the real path is under no folder root.</returns>
    public HeldRoot? FolderRootForRealPath(string realPath) => RootsForRealPath(realPath, foldersOnly: true);

    /// <summary>
    ///     Decides whether an entry is one of the held folder roots, by identity.
    /// </summary>
    /// <remarks>
    ///     A folder that is itself a held root may be on another mount than the folder that contains it: the caller
    ///     allowed it explicitly, so a contained walk may cross into it (threat model R3). A file root is never a mount
    ///     to cross into: nothing can be opened below it, so it is not counted.
    /// </remarks>
    /// <param name="identity">The identity of an opened entry.</param>
    /// <returns>True when a held folder root has that identity.</returns>
    public bool IsRoot(FileIdentity identity) => Roots.Any(root => !root.IsFile && root.Identity == identity);

    /// <summary>
    ///     Closes the held root handles (the file and the parent folder of a file root).
    /// </summary>
    public void Dispose()
    {
        foreach (var root in Roots)
        {
            root.Dispose();
        }
    }

    /// <summary>
    ///     Finds the deepest root, or deepest folder root, whose real path contains a real path.
    /// </summary>
    /// <param name="realPath">The real path of an opened entry.</param>
    /// <param name="foldersOnly">True to ignore file roots.</param>
    /// <returns>The root, or <see langword="null"/> when the real path is under no matching root.</returns>
    private HeldRoot? RootsForRealPath(string realPath, bool foldersOnly)
    {
        ArgumentNullException.ThrowIfNull(realPath);
        string normalized;
        try
        {
            normalized = PathNormalizer.Normalize(PathSyntax.Parse(realPath, Rules));
        }
        catch (PathException)
        {
            return null;
        }

        return Roots
            .Where(root => !(foldersOnly && root.IsFile) && root.Contains(root.RealPath, normalized, Rules))
            .OrderByDescending(root => root.RealSegments.Count)
            .FirstOrDefault();
    }

    /// <summary>
    ///     Opens one root and captures its real path.
    /// </summary>
    /// <remarks>
    ///     The root is opened once, following links, and classified from that handle: a folder is held as it always was;
    ///     a regular file becomes a file root (see <see cref="OpenFileRoot"/>). Anything else (a device, pipe, or socket)
    ///     is refused like a missing root.
    /// </remarks>
    /// <param name="primitives">The primitives.</param>
    /// <param name="baseDirectory">The normalized base folder.</param>
    /// <param name="root">The root as given.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The held root.</returns>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.NotFound"/> for a missing root or one that is neither a regular file nor a
    ///     folder, and with <see cref="PathFault.Changed"/> when a file root changes while it is opened.
    /// </exception>
    private static HeldRoot OpenRoot(IFileSystemPrimitives primitives, string baseDirectory, string root, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(root);
        var requested = FsPath.Resolve(baseDirectory, root, rules);

        // Open the root following links (folders above and at a root are trusted)
        FsHandle handle;
        try
        {
            handle = primitives.OpenRoot(requested.Text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PathException(PathFault.NotFound, root, NotARootHint, ex);
        }

        try
        {
            // A root must be a folder or a regular file; its real path is what the scope compares opened entries against
            var facts = primitives.GetInfo(handle);
            if (facts.Kind == EntryKind.File)
            {
                // The first handle only classified the root; the file root holds its own handles
                var held = OpenFileRoot(primitives, baseDirectory, root, requested, facts, rules);
                handle.Dispose();
                return held;
            }

            if (facts.Kind != EntryKind.Folder)
            {
                throw new PathException(PathFault.NotFound, root, NotARootHint);
            }

            var realText = primitives.GetRealPath(handle) ?? requested.Text;
            var real = FsPath.Resolve(baseDirectory, realText, rules);
            // A root written as a network path is never local, whatever its server reports
            var local = facts.Locality == FileSystemLocality.Local && !requested.Root.StartsWith(@"\\", StringComparison.Ordinal);
            return new HeldRoot(requested, real, handle, local) { Identity = facts.Identity };
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Opens a root that is a regular file: the file's own handle, its parent folder's handle, and its name, with the
    ///     name confirmed to be that file.
    /// </summary>
    /// <remarks>
    ///     A file descriptor cannot list a folder or open a name, so the walk never starts from the file: the root entry
    ///     is opened by name relative to the held parent folder, without following a link, and must have the identity
    ///     read here. The file is opened a second time for its facts only (which, on Windows, asks for attribute access
    ///     and so never blocks another process from renaming or deleting it), and its real path gives the parent and the
    ///     name: a link written as the root is followed once, here, and the target's real path is captured. The name is
    ///     then confirmed in the parent without following a link, so a file renamed, replaced, or removed while it is
    ///     being opened is refused rather than held under a stale name.
    /// </remarks>
    /// <param name="primitives">The primitives.</param>
    /// <param name="baseDirectory">The normalized base folder.</param>
    /// <param name="root">The root as given.</param>
    /// <param name="requested">The root resolved against the base.</param>
    /// <param name="first">The facts read from the handle the root was first opened with.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The held file root.</returns>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.NotFound"/> when the file cannot be opened again, and with
    ///     <see cref="PathFault.Changed"/> when its identity or its name in its folder differs from the first reading.
    /// </exception>
    private static HeldRoot OpenFileRoot(
        IFileSystemPrimitives primitives,
        string baseDirectory,
        string root,
        ResolvedPath requested,
        EntryFacts first,
        PathRules rules)
    {
        FsHandle file;
        try
        {
            file = primitives.OpenForFacts(requested.Text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PathException(PathFault.NotFound, root, NotARootHint, ex);
        }

        FsHandle? parent = null;
        try
        {
            // The second opening must be the file the first one saw
            var facts = primitives.GetInfo(file);
            if (facts.Kind != EntryKind.File || facts.Identity != first.Identity)
            {
                throw new PathException(PathFault.Changed, root, "the root file changed while the scope was created");
            }

            // The real path names the parent folder and the file's own name (never a link)
            var realText = primitives.GetRealPath(file) ?? requested.Text;
            var real = FsPath.Resolve(baseDirectory, realText, rules);
            if (real.Segments.Count == 0)
            {
                throw new PathException(PathFault.NotFound, root, NotARootHint);
            }

            var leaf = real.Segments[^1];
            var parentPath = new ResolvedPath(real.Root, real.Segments.Take(real.Segments.Count - 1).ToList(), rules);
            try
            {
                parent = primitives.OpenRoot(parentPath.Text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new PathException(PathFault.NotFound, root, NotARootHint, ex);
            }

            // The name in the parent, opened without following a link, must be the file held
            var named = primitives.OpenChild(parent, leaf, OpenIntent.Facts);
            if (named.Status != ChildStatus.Opened)
            {
                throw new PathException(PathFault.Changed, root, "the root file changed while the scope was created");
            }

            using (var namedHandle = named.Handle!)
            {
                if (primitives.GetInfo(namedHandle).Identity != facts.Identity)
                {
                    throw new PathException(PathFault.Changed, root, "the root file changed while the scope was created");
                }
            }

            // A root written as a network path is never local, whatever its server reports
            var local = first.Locality == FileSystemLocality.Local && !requested.Root.StartsWith(@"\\", StringComparison.Ordinal);
            return new HeldRoot(requested, real, file, local)
            {
                Identity = facts.Identity,
                ParentHandle = parent,
                LeafName = leaf,
            };
        }
        catch
        {
            file.Dispose();
            parent?.Dispose();
            throw;
        }
    }
}

/// <summary>
///     One allowed root: its requested and real spellings and its held handle: a folder handle for a folder root; for a
///     file root, the file's own handle, its parent folder's handle, and its name.
/// </summary>
internal sealed class HeldRoot : IDisposable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HeldRoot"/> class.
    /// </summary>
    /// <param name="requested">The root as requested, resolved against the base.</param>
    /// <param name="real">The real path of the opened root.</param>
    /// <param name="handle">The held folder handle (for a file root, the file's own handle, which cannot be walked from).</param>
    /// <param name="isLocal">True when the root is on a known local file system and not written as a network path.</param>
    public HeldRoot(ResolvedPath requested, ResolvedPath real, FsHandle handle, bool isLocal)
    {
        RequestedPath = requested.Text;
        RealPath = real.Text;
        RealSegments = real.Segments;
        Handle = handle;
        IsLocal = isLocal;
        Spellings = [(RequestedPath, requested.Segments.Count), (RealPath, real.Segments.Count)];
    }

    /// <summary>
    ///     Gets the root as requested, resolved against the base and normalized.
    /// </summary>
    public string RequestedPath { get; }

    /// <summary>
    ///     Gets the real path of the root captured from its handle when the scope was created.
    /// </summary>
    public string RealPath { get; }

    /// <summary>
    ///     Gets the segments of the real path.
    /// </summary>
    public IReadOnlyList<string> RealSegments { get; }

    /// <summary>
    ///     Gets the held handle of the root: the folder handle every walk under a folder root starts from, or, for a file
    ///     root, the file's own handle, which can neither list nor open a name, so a code path that wrongly treats a file
    ///     root as a folder fails instead of exposing the folder that holds the file.
    /// </summary>
    public FsHandle Handle { get; }

    /// <summary>
    ///     Gets a value indicating whether the root is a single regular file rather than a folder.
    /// </summary>
    public bool IsFile => ParentHandle is not null;

    /// <summary>
    ///     Gets the held handle of the folder that holds a file root, used only to open the root entry by name; or
    ///     <see langword="null"/> for a folder root.
    /// </summary>
    public FsHandle? ParentHandle { get; init; }

    /// <summary>
    ///     Gets the real name of a file root in its parent folder; or <see langword="null"/> for a folder root.
    /// </summary>
    public string? LeafName { get; init; }

    /// <summary>
    ///     Gets a value indicating whether the root is on a known local file system and not written as a network path;
    ///     a scope keeps a root that is not local only when it accepted reduced guarantees.
    /// </summary>
    public bool IsLocal { get; }

    /// <summary>
    ///     Gets the identity of the root folder or file, read from its handle when the scope was created, or
    ///     <see langword="null"/> when unknown.
    /// </summary>
    /// <remarks>
    ///     A contained walk never crosses onto another mount, except into a folder that is itself a held root: the
    ///     caller allowed that folder explicitly (see <see cref="RootSet.IsRoot"/>). Every open of a file root's entry
    ///     must have this identity.
    /// </remarks>
    public FileIdentity? Identity { get; init; }

    /// <summary>
    ///     Gets both spellings of the root with their segment counts, for mapping written paths onto the root.
    /// </summary>
    public IReadOnlyList<(string Text, int Depth)> Spellings { get; }

    /// <summary>
    ///     Decides whether a normalized path is inside this root: for a folder root the root itself or anything below it,
    ///     for a file root exactly the file.
    /// </summary>
    /// <remarks>
    ///     The single place where a file root differs from a folder root lexically: the file's path is compared by
    ///     equality under the platform's identity rule (so a sibling, a longer name that starts with the file's name, the
    ///     folder above, and a path below the file are all outside), where a folder root also accepts a continuation after
    ///     a separator.
    /// </remarks>
    /// <param name="spelling">One normalized spelling of this root.</param>
    /// <param name="path">The normalized path to test.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>True when the path is inside the root.</returns>
    public bool Contains(string spelling, string path, PathRules rules)
    {
        if (!IsFile)
        {
            return FsPath.IsUnderNormalized(spelling, path, rules, IdentityRules.Current);
        }

        return string.Equals(
            PathIdentity.Prepare(spelling, IdentityRules.Current),
            PathIdentity.Prepare(path, IdentityRules.Current),
            PathIdentity.ComparisonFor(IdentityRules.Current));
    }

    /// <summary>
    ///     Closes the held handle, and for a file root the handle of its parent folder.
    /// </summary>
    public void Dispose()
    {
        Handle.Dispose();
        ParentHandle?.Dispose();
    }
}
