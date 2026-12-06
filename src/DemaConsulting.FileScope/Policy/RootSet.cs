namespace DemaConsulting.FileScope;

/// <summary>
///     The allowed roots of a scope, captured as real paths when the scope is created and, in the contained link
///     modes, held open by handle for the scope's lifetime.
/// </summary>
/// <remarks>
///     A boundary checked only by path text moves when a folder above a root is renamed or replaced by a link.
///     Capturing each root's real path from its open handle, and starting every contained walk from that held handle,
///     keeps the boundary where it was when the scope was created. The root set only opens and classifies the roots:
///     the fail-closed decisions (primitives without race-safe operations, roots not on a known local file system) are
///     made by <see cref="Scope"/> when a scope is created, which is the only constructor of a root set outside the
///     tests, so a caller must apply them before relying on a contained root set. Immutable after creation and safe for
///     concurrent use; <see cref="Dispose"/> closes the held handles and must not race with walks that use them.
/// </remarks>
internal sealed class RootSet : IDisposable
{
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
    ///     folders above and at a root are trusted), and replaced by the real path of the open handle. Duplicate and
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
    ///     with <see cref="PathFault.NotFound"/> when a root does not exist or is not a folder; and with a form fault for
    ///     a root that cannot be resolved.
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
                if (depth > bestDepth && FsPath.IsUnderNormalized(rootText, text, Rules, IdentityRules.Current))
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
            .Where(root => FsPath.IsUnderNormalized(root.RealPath, normalized, Rules, IdentityRules.Current))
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
    /// <param name="primitives">The primitives.</param>
    /// <param name="baseDirectory">The normalized base folder.</param>
    /// <param name="root">The root as given.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The held root.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.NotFound"/> for a missing root or a non-folder.</exception>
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
            throw new PathException(PathFault.NotFound, root, "pass an existing folder as a root", ex);
        }

        try
        {
            // A root must be a folder; its real path is what the scope compares opened entries against
            var facts = primitives.GetInfo(handle);
            if (facts.Kind != EntryKind.Folder)
            {
                throw new PathException(PathFault.NotFound, root, "pass an existing folder as a root");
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
}

/// <summary>
///     One allowed root: its requested and real spellings and its held folder handle.
/// </summary>
internal sealed class HeldRoot : IDisposable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HeldRoot"/> class.
    /// </summary>
    /// <param name="requested">The root as requested, resolved against the base.</param>
    /// <param name="real">The real path of the opened root.</param>
    /// <param name="handle">The held folder handle.</param>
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
    ///     Gets the held folder handle every walk under this root starts from.
    /// </summary>
    public FsHandle Handle { get; }

    /// <summary>
    ///     Gets a value indicating whether the root is on a known local file system and not written as a network path;
    ///     a scope keeps a root that is not local only when it accepted reduced guarantees.
    /// </summary>
    public bool IsLocal { get; }

    /// <summary>
    ///     Gets the identity of the root folder, read from its handle when the scope was created, or
    ///     <see langword="null"/> when unknown.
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
    ///     Closes the held handle.
    /// </summary>
    public void Dispose() => Handle.Dispose();
}
