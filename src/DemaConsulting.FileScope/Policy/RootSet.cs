namespace DemaConsulting.FileScope;

/// <summary>
///     The allowed roots of a scope, captured as real paths when the scope is created and, in the contained link
///     modes, held open by handle for the scope's lifetime.
/// </summary>
/// <remarks>
///     A boundary checked only by path text moves when a folder above a root is renamed or replaced by a link.
///     Capturing each root's real path from its open handle, and starting every contained walk from that held handle,
///     keeps the boundary where it was when the scope was created. This is also where a contained scope fails closed:
///     a platform without race-safe read operations is refused unless the caller explicitly accepts reduced
///     guarantees. Immutable after creation and safe for concurrent use; <see cref="Dispose"/> closes the held handles
///     and must not race with walks that use them.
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
    /// <param name="roots">The held roots.</param>
    private RootSet(IFileSystemPrimitives primitives, string baseDirectory, LinkMode mode, bool hasRaceSafety, IReadOnlyList<HeldRoot> roots)
    {
        Primitives = primitives;
        BaseDirectory = baseDirectory;
        Mode = mode;
        HasRaceSafety = hasRaceSafety;
        Roots = roots;
    }

    /// <summary>
    ///     Gets the primitives every walk of this scope uses (the managed primitives when reduced guarantees were accepted).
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
    ///     Gets a value indicating whether every operation is race-safe; false only when reduced guarantees were accepted.
    /// </summary>
    public bool HasRaceSafety { get; }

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
    ///     nested roots are kept. In the contained modes the root handles stay open until <see cref="Dispose"/>.
    /// </remarks>
    /// <param name="primitives">The platform primitives.</param>
    /// <param name="baseDirectory">The fully qualified base folder.</param>
    /// <param name="roots">The roots, relative to the base or fully qualified; required in the contained modes.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="acceptReducedGuarantees">
    ///     True to accept a contained scope on primitives that lack race-safe reads; the scope then uses the managed
    ///     primitives and reports <see cref="HasRaceSafety"/> as false.
    /// </param>
    /// <returns>The open root set.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.Unsupported"/> when the base is not fully qualified or the platform lacks
    ///     race-safe reads without the opt-in; with <see cref="PathFault.InvalidOption"/> when roots are given in the
    ///     follow mode or missing in a contained mode; with <see cref="PathFault.NotFound"/> when a root does not exist
    ///     or is not a folder; and with a form fault for a root that cannot be resolved.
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

            return new RootSet(primitives, normalizedBase, mode, hasRaceSafety: true, []);
        }

        if (rootList.Count == 0)
        {
            throw new PathException(PathFault.InvalidOption, string.Empty, "give at least one root for the within and block modes");
        }

        // Fail closed: a contained scope needs race-safe reads unless the caller explicitly accepts less
        var hasRaceSafety = (primitives.Capabilities & PrimitiveCapabilities.RaceSafeRead) == PrimitiveCapabilities.RaceSafeRead;
        if (!hasRaceSafety)
        {
            if (!acceptReducedGuarantees)
            {
                throw new PathException(
                    PathFault.Unsupported,
                    normalizedBase,
                    "this platform lacks race-safe file operations; accept reduced guarantees explicitly to use name-based checks");
            }

            primitives = ManagedPrimitives.Instance;
            rules = primitives.Rules;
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

        return new RootSet(primitives, normalizedBase, mode, hasRaceSafety, held);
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
            return new HeldRoot(requested, real, handle, facts.Locality == FileSystemLocality.Network || requested.Root.StartsWith(@"\\", StringComparison.Ordinal));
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
    /// <param name="isNetwork">True when the root is on a network share.</param>
    public HeldRoot(ResolvedPath requested, ResolvedPath real, FsHandle handle, bool isNetwork)
    {
        RequestedPath = requested.Text;
        RealPath = real.Text;
        RealSegments = real.Segments;
        Handle = handle;
        IsNetwork = isNetwork;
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
    ///     Gets a value indicating whether the root is a network root, under which network entries are allowed.
    /// </summary>
    public bool IsNetwork { get; }

    /// <summary>
    ///     Gets both spellings of the root with their segment counts, for mapping written paths onto the root.
    /// </summary>
    public IReadOnlyList<(string Text, int Depth)> Spellings { get; }

    /// <summary>
    ///     Closes the held handle.
    /// </summary>
    public void Dispose() => Handle.Dispose();
}
