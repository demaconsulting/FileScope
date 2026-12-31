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
///     the file, only the file's name selects what is looked at below it, and the entry found there must be the file
///     itself, by file identity, captured when the root was opened. A root that lies inside another root of the scope, by the
///     identity of the folders its path passes, is opened from that root's held handle (under the link mode), because the
///     path to it runs through content that the contained
///     modes do not trust. A scope with more than one root refuses a root whose placement cannot be traced (its path
///     crosses a link to a network, device, or volume target, an empty or looping link, or a folder that cannot be
///     searched) with <see cref="PathFault.InvalidOption"/>, before any root is opened; a single root is opened as
///     written. The root set only opens and classifies the roots:
///     the fail-closed decisions (primitives without race-safe operations, roots not on a known local file system) are
///     made by <see cref="Scope"/> when a scope is created, which is the only constructor of a root set outside the
///     tests, so a caller must apply them before relying on a contained root set. Immutable after creation and safe for
///     concurrent use; <see cref="Dispose"/> closes the held handles and must not race with walks that use them.
/// </remarks>
internal sealed class RootSet : IDisposable
{
    /// <summary>The hint of the refusal of a root that is neither a regular file nor a folder.</summary>
    private const string NotARootHint = "pass an existing regular file or folder as a root";

    /// <summary>The fix of the refusal of a root inside another root that is opened through a link the scope refuses.</summary>
    private const string NestedRootHint =
        "this root is inside another root of the scope, so it is opened through that root under the scope's link mode, " +
        "and a link on its way is refused or leads outside the roots; name the root by its real path";

    /// <summary>The fix of the refusal of a root inside another root that is on another mounted file system.</summary>
    private const string NestedRootMountHint =
        "a root inside another root must be on the same mounted file system as the folder that contains it";

    /// <summary>The fix of the refusal of roots whose placement does not settle.</summary>
    private const string UnstablePlacementHint =
        "the folders on the paths of the roots keep changing, so it cannot be told which root lies inside which; create the scope again once they are stable";

    /// <summary>Builds the fix of the refusal of a root of a scope with more than one root whose placement cannot be traced.</summary>
    /// <param name="number">The one-based position of the root in the list the host gave.</param>
    /// <returns>The hint, which names the root by position (the exception carries the root as written).</returns>
    private static string UntraceableRootHint(int number) =>
        $"root {number} cannot be traced: its path crosses a link to a network, device, or volume target, an empty or " +
        "looping link, or a folder that cannot be searched, and a scope with more than one root must know where every " +
        "root lies before it opens any; name a path that can be traced, for example the real path of the root";

    /// <summary>The fix of the refusal of a root that is not the folder it was placed at.</summary>
    private const string RootChangedHint =
        "the folder this root names changed while the scope was being created; create the scope again once the folders on the path are stable";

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
    ///     Each root is resolved against the base folder. Every root of a scope with two or more roots is first placed by
    ///     a walk by names that follows no link (see <see cref="OpenRoots"/>); when the path of any root cannot be traced
    ///     that way, the scope is refused with <see cref="PathFault.InvalidOption"/> before any root is opened. Only the
    ///     outermost roots are then opened
    ///     through the primitives by path (following links, because folders above and at a root the host names are
    ///     trusted) and replaced by the real path of the open handle. A root that lies inside another root of the scope
    ///     is not trusted that way: the path to it runs through content of the other root, so it is never opened by
    ///     path; it is reached from the held handle of that root, under the scope's link mode, and any
    ///     refusal fails the creation of the scope. Which root lies inside which is decided by the file system, by the
    ///     identity of the folders the path of each root passes, and never by comparing the text of two roots (see
    ///     <see cref="OpenRoots"/>).
    ///     A root that is an
    ///     existing regular file becomes a file root: the folder that holds it is held instead, as for a folder root, and
    ///     the file's name (as written, never followed) is the one name admitted below it. Duplicate roots are kept, and
    ///     are not nested (a root that is the same folder as another is opened as the host wrote it); the roots are held
    ///     in the order given, whatever order they were opened in. In the contained modes the root handles stay open until <see cref="Dispose"/>. A root is
    ///     classified as local (<see cref="HeldRoot.IsLocal"/>) only when its file system is positively identified as
    ///     local (for a file root, both the file's and its folder's) and it is not written as a network path, because the
    ///     policy's hard-link and removed-name refusals rely
    ///     on the local kernel serializing name changes. Nothing is refused for that classification or for the
    ///     primitives' capabilities here: <see cref="Scope"/> refuses them when it creates a contained scope, unless the
    ///     caller accepted reduced guarantees, and <see cref="HasRaceSafety"/> reports them. Every handle opened is
    ///     closed when any root is refused.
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
    ///     name on Windows or a nested root has a short name in its path; with <see cref="PathFault.InvalidOption"/>
    ///     also, naming the root, when the scope has more than one root and the path of a root cannot be traced (it crosses a link to a
    ///     network, device, or volume target, an empty or looping link, or a folder that cannot be searched); and with a form fault for a root that cannot be resolved. A root named inside a
    ///     file root does not exist and is <see cref="PathFault.NotFound"/>.
    /// </exception>
    /// <exception cref="PathAccessException">
    ///     Thrown when a root inside another root is refused: with <see cref="PathFault.LinkRefused"/> in the block mode
    ///     for a link on its way, naming the link when it is one of the names the root was written with; with
    ///     <see cref="PathFault.OutsideRoots"/> in the within mode when a
    ///     link on its way leads outside every open root; with <see cref="PathFault.MountCrossing"/> when it is on
    ///     another mounted file system than the folder that contains it; with <see cref="PathFault.Changed"/> when the
    ///     folder it names changed while the scope was being created; and with the other decisions of a walk.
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
        var held = new HeldRoot?[rootList.Count];
        try
        {
            OpenRoots(primitives, normalizedBase, mode, rootList, held);
        }
        catch
        {
            foreach (var root in held)
            {
                root?.Dispose();
            }

            throw;
        }

        // Race safety needs every race-safe operation and every root on a known local file system
        var heldRoots = held.Select(root => root!).ToList();
        var raceSafe = (primitives.Capabilities & PrimitiveCapabilities.RaceSafe) == PrimitiveCapabilities.RaceSafe &&
                       heldRoots.All(root => root.IsLocal);
        return new RootSet(primitives, normalizedBase, mode, raceSafe, acceptReducedGuarantees, heldRoots);
    }

    /// <summary>
    ///     Opens every root and stores each held root at the index it was given: a root that lies inside another root of
    ///     the scope is reached only by a contained walk from that root, under the scope's link mode, and only the
    ///     outermost roots are opened by path, as the host wrote them.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The file system, never the spelling, decides which root lies inside which: two spellings of one folder (an
    ///         alias, a junction, a short name, a case variant, an extended or network form) are one folder, and the
    ///         order the roots are given in changes nothing. A path opened by name follows every link on it, and the
    ///         path to a nested root runs through content of its container that the contained modes do not trust: a
    ///         link planted there can name another machine (a symbolic link to a network share contacts the server, and
    ///         may authenticate to it, at the moment it is opened) or a device. So no path is opened until the roots are
    ///         placed, and then only the outermost roots are. The roots are opened in three steps.
    ///     </para>
    ///     <para>
    ///         <b>Place.</b> The path of every root is walked name by name from the file-system root, never by path and
    ///         never following a link (see <see cref="Place"/>): the identity of every folder the walk stands in is
    ///         read from its handle, and a link is not opened, so nothing a link names is touched. A root whose path
    ///         has no link is placed at once; it is a folder root, or a file root, and a folder root is a candidate
    ///         container. A walk that stands in a candidate with a name still to be walked below it stops there: the root
    ///         is nested in that root, and everything below that point is content of that root, however the path
    ///         reached it. A walk that meets a link before it stands in any candidate is the host's own path, or it is
    ///         content of a root that is not placed yet: the roots are placed again as candidates are found, and only
    ///         when no root can be placed without it is the link of one root, the one whose link comes first on its
    ///         path, read and its target walked by names, as the host's own path. Only the file system tells; no
    ///         text of a root is compared with another. A root whose path cannot be traced this way (a network, device,
    ///         or volume target, an empty or looping link, a folder that cannot be searched) refuses the scope with
    ///         <see cref="PathFault.InvalidOption"/> once the placement is stable, before any root is opened by path.
    ///     </para>
    ///     <para>
    ///         <b>Open.</b> Only the roots placed outermost are opened by path, exactly as the host wrote them: that is
    ///         the host's own input, and a root that is itself a link, or passes one, is followed. What the open reaches
    ///         must be what the placement found (<see cref="PathFault.Changed"/> otherwise).
    ///     </para>
    ///     <para>
    ///         <b>Nest.</b> A root that lies inside another is never opened by path: it is reached by a walk from the
    ///         held handle of the root that contains it (see <see cref="OpenNestedRoot"/>), under the scope's link mode
    ///         and every other rule of a walk, where a link below an outer root is decided before it is followed. The
    ///         walk also tells what the root is, a folder or a file. A scope with a single root has nothing to place and
    ///         is opened as the host wrote it, whatever its path crosses.
    ///     </para>
    /// </remarks>
    /// <param name="primitives">The primitives.</param>
    /// <param name="baseDirectory">The normalized base folder.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="roots">The roots as given.</param>
    /// <param name="held">
    ///     Receives the held root of every root, by index; a root that is open when an exception is thrown is in it, so
    ///     the caller closes them.
    /// </param>
    /// <exception cref="PathException">See <see cref="Open"/>.</exception>
    /// <exception cref="PathAccessException">See <see cref="Open"/>.</exception>
    private static void OpenRoots(
        IFileSystemPrimitives primitives,
        string baseDirectory,
        LinkMode mode,
        IReadOnlyList<string> roots,
        HeldRoot?[] held)
    {
        var rules = primitives.Rules;
        var requested = roots.Select(root =>
        {
            ArgumentNullException.ThrowIfNull(root);
            return FsPath.Resolve(baseDirectory, root, rules);
        }).ToList();

        // Place: where every root lies, by the identity of the folders its path stands in, before any path is opened
        var placed = roots.Count > 1 ? Place(primitives, requested, roots) : null;

        // Open by path only the outermost roots, exactly as the host wrote them, and check that the open reached what the
        // placement found
        var nested = new List<int>();
        for (var index = 0; index < roots.Count; index++)
        {
            if (placed?[index].Container is not null)
            {
                nested.Add(index);
                continue;
            }

            held[index] = OpenRoot(primitives, baseDirectory, requested[index], roots[index], rules);
            if (placed is not null && (held[index]!.FolderIdentity != placed[index].End || held[index]!.IsFile != placed[index].IsFile))
            {
                throw PathDecision.Refuse(PathFault.Changed, roots[index], RootChangedHint).ToException();
            }
        }

        if (nested.Count == 0)
        {
            return;
        }

        // The walker sees only the roots opened so far (a link target lands under a root only if that root is open).
        // Hard links are decided per access, as for any file root, and reduced guarantees are decided by the caller
        // from each root's locality, so neither refuses a root here. This view owns no handle and is never disposed.
        var opened = Enumerable.Range(0, roots.Count).Where(index => held[index] is not null).Select(index => held[index]!).ToList();
        var view = new RootSet(primitives, baseDirectory, mode, hasRaceSafety: false, acceptsReducedGuarantees: true, opened);
        var walker = new PathWalker(view, new AccessEvaluator(view, allowHardLinks: true), useKernelFastPath: false);

        // The shallowest root first, so that a link of a deeper root may lead into it. The container of every nested root
        // is an outermost root, which is held: a candidate is only an outermost root that was opened above
        foreach (var index in nested.OrderBy(index => requested[index].Segments.Count))
        {
            var landing = placed![index];
            var container = opened.First(root => root.Identity == landing.Container);
            held[index] = OpenNestedRoot(
                walker,
                container,
                requested[index],
                roots[index],
                new Nesting(landing.Container!.Value, landing.Remaining, landing.Written, landing.ViaLastLink));
            if (held[index] is null)
            {
                // A file named by a link that lands under another root: what the link names is under that root and was
                // just walked from it, but the root's own name, the link, is in a folder that is inside no root. It is an
                // outermost file root, opened as the host wrote it, and the open must reach that folder
                held[index] = OpenRoot(primitives, baseDirectory, requested[index], roots[index], rules);
                if (held[index]!.FolderIdentity != landing.Holder || !held[index]!.IsFile)
                {
                    throw PathDecision.Refuse(PathFault.Changed, roots[index], RootChangedHint).ToException();
                }
            }

            opened.Add(held[index]!);
        }
    }

    /// <summary>
    ///     Places every root of a scope with two or more roots: finds the roots that lie inside another root, by the
    ///     identity of the folders their paths stand in, and never follows a link below another root.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Only a folder root that is not itself inside another root can contain a root, and a root is walked without
    ///         following a link (see <see cref="TraceMode.RootStrict"/>): the walk reads the identity of every folder it
    ///         stands in and stops in front of the first link, so a link below a root is never read, let alone opened,
    ///         whoever planted it. The roots are walked again whenever a new container is found (a root that was placed as
    ///         outermost may be inside a root that was found later), until the set of containers is stable.
    ///     </para>
    ///     <para>
    ///         A root whose walk stopped at a link, standing in no known container, is the host's own path (a folder
    ///         alias such as <c>/var</c> on macOS, a junction), or it is content of a container that is not known yet,
    ///         because that container is itself written through a link. Only the file system could tell, and only by
    ///         reading a link, so when no root can be placed without it the link of one root is read and its target
    ///         walked by names (<see cref="TraceMode.RootFollowing"/>): the root whose first link comes after the fewest
    ///         names, then the shortest path, then the first given, which is the root the others are most likely to be
    ///         inside of. The walk never follows a network, device, or volume target (see
    ///         <see cref="PathWalker.InterpretTarget"/>), so it does not touch another machine, and it stops in front of
    ///         the first container it stands in. What stays is the case where the host names an outer root only through
    ///         a link of its own and another root's path runs through a link below that outer root with fewer names
    ///         before it: its target is walked by names (not opened by path) before the outer root is known.
    ///     </para>
    ///     <para>
    ///         The walk of a root that is a file ends in the folder that holds it. A root that is missing is
    ///         refused as such (<see cref="PathFault.NotFound"/>). A path that cannot be walked by names (a link to a
    ///         network, device, or volume target, an empty or looping link, a folder the process cannot search) cannot be
    ///         traced, and its identity is not known without opening it by path, which no root may be before every root
    ///         is placed. The scope is then refused with <see cref="PathFault.InvalidOption"/>, naming the first such
    ///         root as the host wrote it, once the placement is stable: while the walk of a root cannot end, other roots
    ///         are placed first, and the root is walked again whenever the containers change, because a container found
    ///         later can stop the walk before the part that cannot be walked. A link above or at an outer root that can
    ///         be traced is the host's own input and keeps working. Nothing is opened by path before this decision, so
    ///         no path below an outer root is ever attempted for such a root.
    ///     </para>
    /// </remarks>
    /// <param name="primitives">The primitives.</param>
    /// <param name="requested">Each root as given, resolved against the base.</param>
    /// <param name="roots">The roots as given.</param>
    /// <returns>Where each root lies, by index: nested in a container, or outermost with the folder it ends in.</returns>
    /// <exception cref="PathException">Thrown when a root is missing, cannot be traced, or cannot be placed.</exception>
    private static Landing[] Place(IFileSystemPrimitives primitives, IReadOnlyList<ResolvedPath> requested, IReadOnlyList<string> roots)
    {
        var count = roots.Count;
        var landings = new Landing[count];
        var following = new bool[count];
        IReadOnlySet<FileIdentity> candidates = new HashSet<FileIdentity>();

        // Each pass places every root again with the containers known so far; the set of containers only changes when a
        // root's link is followed, which is done at most once for every root, so the passes are bounded
        for (var pass = 0; pass <= (4 * count) + 4; pass++)
        {
            var known = candidates;
            for (var index = 0; index < count; index++)
            {
                // A path that cannot be walked by names (a link to a network, device, or volume target, a folder the process
                // cannot search, a loop) is marked here and is not decided yet: a later pass may know a container that the
                // walk stops in before the part it cannot walk. It is refused below, once the placement is stable
                var landing = Trace(
                    primitives,
                    requested[index],
                    (identity, below) => below.Count > 0 && known.Contains(identity),
                    PathWalker.MaxLinks,
                    following[index] ? TraceMode.RootFollowing : TraceMode.RootStrict) ??
                    new Landing(null, [], 0, default, 0, Unwalkable: true);
                if (landing.Missing)
                {
                    throw new PathException(PathFault.NotFound, roots[index], NotARootHint);
                }

                landings[index] = landing;
            }

            var outermost = landings
                .Where(landing => landing is { Container: null, IsFile: false, BlockedAt: null, Unwalkable: false })
                .Select(landing => landing.End)
                .ToHashSet();
            if (!outermost.SetEquals(candidates))
            {
                candidates = outermost;
                continue;
            }

            var blocked = Enumerable.Range(0, count).Where(index => landings[index].BlockedAt is not null).ToList();
            if (blocked.Count == 0)
            {
                // The placement is stable. A scope with more than one root must know where every root lies before it
                // opens any of them by path, so a root that cannot be traced is refused, naming that root as given:
                // nothing has been opened by path yet, and nothing below an outer root ever is for such a root
                var untraced = Array.FindIndex(landings, landing => landing.Unwalkable);
                if (untraced >= 0)
                {
                    throw new PathException(PathFault.InvalidOption, roots[untraced], UntraceableRootHint(untraced + 1));
                }

                return landings;
            }

            following[blocked
                .OrderBy(index => landings[index].BlockedAt)
                .ThenBy(index => requested[index].Segments.Count)
                .First()] = true;
        }

        throw new PathException(PathFault.InvalidOption, roots[0], UnstablePlacementHint);
    }

    /// <summary>
    ///     Finds which open root an absolute link target lands under, by the identity of the folders the target's path
    ///     stands in.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The target is walked name by name from its file-system root by the walk that places roots
    ///         (see <see cref="Trace"/>), and it lands under the root that holds the first folder the walk stands in
    ///         with a root's identity (see <see cref="RootAt"/>). However the target is spelled (a case variant, a short
    ///         name, an extended form, an alias of the root, a junction or symbolic link to the root or to a folder above
    ///         it) it lands where the folders say; no text of the target is compared with the text of a root, so a
    ///         sibling whose name starts with a root's name lands nowhere. The caller continues from the root's held
    ///         handle with the names returned, which is how the walk stays race-free.
    ///     </para>
    ///     <para>
    ///         Unlike a root's own path, a target ending at a root's folder (no name left) lands under that root. A
    ///         target that cannot be walked by names (a network, device, or volume target, a folder that cannot be
    ///         opened, a name that is gone, a loop, or more links than allowed) lands nowhere, and so does one that stands
    ///         in no open root: the caller refuses it.
    ///     </para>
    /// </remarks>
    /// <param name="absolute">The absolute target, as <see cref="PathWalker.InterpretTarget"/> reads it.</param>
    /// <param name="maxLinks">The most links the walk of the target may read.</param>
    /// <returns>Where the target lands, or <see langword="null"/> when it lands under no open root.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public Landed? Land(ResolvedPath absolute, int maxLinks)
    {
        ArgumentNullException.ThrowIfNull(absolute);
        var landing = Trace(Primitives, absolute, (identity, below) => RootAt(identity, below) is not null, maxLinks);
        return landing?.Container is { } container && RootAt(container, landing.Remaining) is { } root
            ? new Landed(root, landing.Remaining, landing.Links)
            : null;
    }

    /// <summary>
    ///     Walks a path name by name from its file-system root and stops at the first folder the caller is interested in,
    ///     by identity.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The one walk that decides where a path lies relative to the open roots without comparing path text, shared
    ///         by the placement of roots (<see cref="Place"/>) and by the landing of an absolute link target
    ///         (<see cref="Land"/>). Every step opens one name relative to the folder held before, without following
    ///         a link, so the walk stands in every folder the path passes: a link met on the way is read and its target is
    ///         walked name by name too (a relative target from the link's folder, an absolute one from its own file-system
    ///         root, <c>..</c> back to the folder held before), within the link limit. The identity of each folder is read
    ///         from its handle and offered to the caller, and the first folder of interest is where the walk stops; the
    ///         names still to be walked are returned so that the caller continues from the handle it holds for that folder
    ///         (a held root), under its own rules. The folders above it are never decided on here.
    ///     </para>
    ///     <para>
    ///         The walk of a root that is being placed (<see cref="TraceMode.RootStrict"/>) does not even read a link: it
    ///         stops in front of the first one and reports it, so that nothing a link names is touched until the caller
    ///         knows whether the link is the host's own or is below another root. A root's last name may be a file, which
    ///         ends the walk in the folder that holds it, and a name that is missing is reported as missing.
    ///     </para>
    ///     <para>
    ///         A path that cannot be walked by names (a link target of a form that is never followed, a folder that cannot
    ///         be opened, a name that is gone, or more links than allowed) is reported as such, so that the caller fails
    ///         closed.
    ///     </para>
    /// </remarks>
    /// <param name="primitives">The primitives.</param>
    /// <param name="path">The path, fully qualified and normalized.</param>
    /// <param name="isOfInterest">
    ///     Tells whether the folder the walk just stood in, given by identity with the names still to be walked below it,
    ///     is a folder of interest. It is not asked when the next name is <c>..</c>, because the walk then leaves the
    ///     folder again and the folder contains nothing of the path.
    /// </param>
    /// <param name="maxLinks">The most links the walk may read.</param>
    /// <param name="mode">How the path is read.</param>
    /// <returns>Where the walk stopped, or <see langword="null"/> when the path cannot be walked by names.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    private static Landing? Trace(
        IFileSystemPrimitives primitives,
        ResolvedPath path,
        Func<FileIdentity, IReadOnlyList<string>, bool> isOfInterest,
        int maxLinks,
        TraceMode mode = TraceMode.Target)
    {
        var rules = primitives.Rules;
        var start = OpenFileSystemRoot(primitives, path.Root);
        if (start is null)
        {
            return null;
        }

        var stack = new List<FsHandle> { start };
        try
        {
            // The last 'written' names of the queue are the names the path was written with; links add names before them
            var queue = new LinkedList<string>(path.Segments);
            var written = queue.Count;
            var links = 0;
            var entered = true;
            FileIdentity? writtenHolder = null;
            while (true)
            {
                // A folder just entered: it is of interest when the caller says so, a '..' next leaves it again
                if (entered)
                {
                    entered = false;
                    while (queue.Count > 0 && queue.First!.Value is "" or ".")
                    {
                        queue.RemoveFirst();
                    }

                    written = Math.Min(written, queue.Count);
                    var entry = primitives.GetInfo(stack[^1]).Identity;
                    var below = queue.ToList();
                    if ((below.Count == 0 || below[0] != "..") && isOfInterest(entry, below))
                    {
                        return new Landing(entry, below, written, entry, links, Holder: writtenHolder, ViaLastLink: mode != TraceMode.Target && written == 0);
                    }
                }

                if (queue.Count == 0)
                {
                    return new Landing(null, [], 0, primitives.GetInfo(stack[^1]).Identity, links);
                }

                // The folder that holds the last name the path was written with is where a root that is a file lies
                if (mode != TraceMode.Target && queue.Count == 1 && written == 1)
                {
                    writtenHolder = primitives.GetInfo(stack[^1]).Identity;
                }

                var name = queue.First!.Value;
                queue.RemoveFirst();
                written = Math.Min(written, queue.Count);
                if (name is "" or ".")
                {
                    continue;
                }

                // '..' returns to the folder held before; the file-system root is its own parent
                if (name == "..")
                {
                    if (stack.Count > 1)
                    {
                        stack[^1].Dispose();
                        stack.RemoveAt(stack.Count - 1);
                    }

                    continue;
                }

                // A folder is only passed through here (names looked up in it, links read in it, its identity read), so
                // it is opened for search when the platform can and the process may not read it
                var child = primitives.OpenFolderToSearch(stack[^1], name);
                if (child.Status == ChildStatus.Opened)
                {
                    stack.Add(child.Handle!);
                    entered = true;
                    continue;
                }

                // A walk that leaves links unfollowed stops in front of the first one, without reading it: nothing a
                // link names is touched, whoever planted it
                if (mode == TraceMode.RootStrict && child.Status == ChildStatus.Link)
                {
                    return new Landing(null, [], 0, primitives.GetInfo(stack[^1]).Identity, links, BlockedAt: path.Segments.Count - queue.Count - 1);
                }

                // A root as written can be a file, which is where its walk ends: the folder that holds the name is its
                // place. A name that is gone, or a file with names below it, is a root that is missing
                if (mode != TraceMode.Target && child.Status is ChildStatus.NotFound or ChildStatus.NotDirectory)
                {
                    return child.Status == ChildStatus.NotDirectory && queue.Count == 0
                        ? new Landing(null, [], 0, writtenHolder ?? primitives.GetInfo(stack[^1]).Identity, links, IsFile: true)
                        : new Landing(null, [], 0, primitives.GetInfo(stack[^1]).Identity, links, Missing: true);
                }

                // Anything but a link is a path that cannot be walked; a link is read and its target walked in turn
                var target = child.Status == ChildStatus.Link ? primitives.ReadLink(stack[^1], name) : null;
                var interpreted = target is null || ++links > maxLinks ? null : PathWalker.InterpretTarget(target, rules);
                if (interpreted is null)
                {
                    return null;
                }

                IEnumerable<string> segments;
                if (interpreted.Value.Absolute is { } absolute)
                {
                    var restart = OpenFileSystemRoot(primitives, absolute.Root);
                    if (restart is null)
                    {
                        return null;
                    }

                    foreach (var handle in stack)
                    {
                        handle.Dispose();
                    }

                    stack.Clear();
                    stack.Add(restart);
                    entered = true;
                    segments = absolute.Segments;
                }
                else
                {
                    segments = interpreted.Value.Relative!;
                }

                foreach (var segment in segments.Reverse())
                {
                    queue.AddFirst(segment);
                }
            }
        }
        finally
        {
            foreach (var handle in stack)
            {
                handle.Dispose();
            }
        }
    }

    /// <summary>
    ///     Opens the file-system root a walk by names starts from.
    /// </summary>
    /// <param name="primitives">The primitives.</param>
    /// <param name="fileSystemRoot">The root of a path, such as <c>/</c> or <c>C:\</c>.</param>
    /// <returns>The open handle, or <see langword="null"/> when it cannot be opened.</returns>
    private static FsHandle? OpenFileSystemRoot(IFileSystemPrimitives primitives, string fileSystemRoot)
    {
        try
        {
            return primitives.OpenRoot(fileSystemRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Where a walk by names stopped.
    /// </summary>
    /// <param name="Container">The identity of the folder of interest the walk stood in, or <see langword="null"/> when none.</param>
    /// <param name="Remaining">The names still to be walked below the container, which may hold '..' from a link.</param>
    /// <param name="Written">How many of the last of those names are names the path was written with.</param>
    /// <param name="End">
    ///     The identity of the folder the walk stopped in; for a root that is a file (<paramref name="IsFile"/>), the
    ///     folder that holds its last written name; for a walk that stopped at a link (<paramref name="BlockedAt"/>), the
    ///     folder that holds the link.
    /// </param>
    /// <param name="Links">How many links the walk read.</param>
    /// <param name="IsFile">True when the root's last name is a file, which makes it a file root.</param>
    /// <param name="BlockedAt">
    ///     How many names were walked before a link that a walk which leaves links unfollowed met, or
    ///     <see langword="null"/> when it met none.
    /// </param>
    /// <param name="Missing">True when a name of a root is missing, or a name that is not a folder has names below it.</param>
    /// <param name="Holder">
    ///     The identity of the folder that holds the last name the root was written with, when the walk got that far.
    /// </param>
    /// <param name="ViaLastLink">
    ///     True when the walk stood in its container while walking the target of a link that is the last name the root was
    ///     written with: the container then holds what the link names, and the root's own name, a link, is in the folder
    ///     <paramref name="Holder"/>, which is not inside any root.
    /// </param>
    /// <param name="Unwalkable">
    ///     True when the path of the root cannot be walked by names, so it cannot be traced: the placement refuses the
    ///     scope once it is stable (a scope with a single root is not placed at all).
    /// </param>
    private sealed record Landing(
        FileIdentity? Container,
        IReadOnlyList<string> Remaining,
        int Written,
        FileIdentity End,
        int Links,
        bool IsFile = false,
        int? BlockedAt = null,
        bool Missing = false,
        FileIdentity? Holder = null,
        bool ViaLastLink = false,
        bool Unwalkable = false);

    /// <summary>
    ///     How <see cref="Trace"/> reads a path.
    /// </summary>
    private enum TraceMode
    {
        /// <summary>A link target or the real path of a folder: links are read and walked, and only a folder can be walked.</summary>
        Target,

        /// <summary>A root as written, links left unfollowed: the walk stops at the first link, which is not read.</summary>
        RootStrict,

        /// <summary>A root as written, links read and walked by names (the host's own path), a last name that is a file ends the walk.</summary>
        RootFollowing,
    }

    /// <summary>
    ///     Where a root lies inside another root: the identity of the folder that contains it and the names to walk below
    ///     that folder.
    /// </summary>
    /// <param name="Container">The identity of the folder root that contains the root.</param>
    /// <param name="Remaining">The names still to be walked below the container, which may hold '..' from a link.</param>
    /// <param name="Written">How many of the last of those names are the names the root was written with.</param>
    /// <param name="ViaLastLink">
    ///     True when the names are the target of a link that is the last name the root was written with (see
    ///     <see cref="Landing.ViaLastLink"/>).
    /// </param>
    private sealed record Nesting(FileIdentity Container, IReadOnlyList<string> Remaining, int Written, bool ViaLastLink);

    /// <summary>
    ///     Finds the root that holds a folder the file system says a walk stands in, by identity.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The decision about where a path lands (an absolute link target, see <see cref="Land"/>), made by what
    ///         the folder is and never by how its path was spelled. A folder root holds the folder with its identity. A
    ///         file root holds the folder that holds its file, but grants only its one file, so it is the root of that
    ///         folder only when the names below it can select that file (<see cref="HeldRoot.Selects"/>); the walk that
    ///         continues from it then confirms that the entry it opens is the file, by identity (see
    ///         <see cref="HeldRoot.LeafIdentity"/>). A folder root is preferred, so a file root only
    ///         adds its file to the grant and never narrows a folder root; of equal roots (duplicates, or one folder
    ///         spelled twice) the first given is taken.
    ///     </para>
    ///     <para>
    ///         The root is where the walk continues, from the root's held handle, so a name below it is opened relative to
    ///         a handle the scope has held since it was created. The spelling of a root (<see cref="HeldRoot.Spellings"/>)
    ///         never takes part: it only chooses the root for a path the caller wrote (see <see cref="RootFor(ResolvedPath)"/>).
    ///     </para>
    /// </remarks>
    /// <param name="identity">The identity of the folder the walk stands in.</param>
    /// <param name="below">The names still to be walked below the folder.</param>
    /// <returns>The root, or <see langword="null"/> when no root holds the folder with those names below it.</returns>
    public HeldRoot? RootAt(FileIdentity identity, IReadOnlyList<string> below)
    {
        ArgumentNullException.ThrowIfNull(below);
        return Roots.FirstOrDefault(root => root.Identity == identity) ??
               Roots.FirstOrDefault(root => root.IsFile && root.FolderIdentity == identity && root.Selects(below));
    }

    /// <summary>
    ///     Finds the deepest root that contains a path the caller wrote, matching the root's requested or real spelling.
    /// </summary>
    /// <remarks>
    ///     This is the lexical reading of a path the caller wrote: it chooses the root a walk of that path starts from,
    ///     and refuses a path that is under no root as written (<see cref="PathFault.OutsideRoots"/>). It never decides
    ///     where a link target lands (that is <see cref="RootAt"/>, by identity), and it can only choose among the
    ///     roots: whatever root it chooses, the walk opens every name below it relative to that root's held handle. A
    ///     file root is a folder root that contains only its file: the path of that one file selects it and nothing
    ///     else does (see <see cref="HeldRoot.Selects"/>), and the entry the walk then opens must be the file by identity.
    ///     A folder root that contains the path is preferred, so a file root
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
                    (!root.IsFile || root.Selects(path.Segments.Skip(depth).ToList())))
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
                           (!root.IsFile || root.Selects(resolved.Segments.Skip(root.RealSegments.Count).ToList())))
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
    ///     Decides whether an entry is the file of a file root, by identity.
    /// </summary>
    /// <remarks>
    ///     What a file root grants is its file, by identity (<see cref="HeldRoot.LeafIdentity"/>), however the entry was
    ///     reached or spelled.
    /// </remarks>
    /// <param name="identity">The identity of an entry.</param>
    /// <returns>True when a file root was opened on a file with that identity.</returns>
    public bool IsFileRootLeaf(FileIdentity identity) => Roots.Any(root => root.IsFile && root.LeafIdentity == identity);

    /// <summary>
    ///     Decides whether an open folder is the folder with a given identity or lies inside it, from the folders the file
    ///     system says its path stands in.
    /// </summary>
    /// <remarks>
    ///     The path of the folder is read from its handle now and walked name by name from the file-system root (see
    ///     <see cref="Trace"/>), and the identity of every folder the walk stands in is compared; no text is compared with
    ///     the text of any other path, so every spelling of a folder, a link or junction on the way, an alias, and a case or
    ///     short-name variant are the folders they are. A folder whose path cannot be read or walked by names (no real
    ///     path, a name that is gone, a folder that cannot be opened) is unknown, never a no.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="ancestor">The identity of the folder that may hold it, or be it.</param>
    /// <returns>True when the folder is, or lies inside, the folder with that identity; false when it does not; <see langword="null"/> when that cannot be told.</returns>
    public bool? StandsInside(FsHandle folder, FileIdentity ancestor)
    {
        ArgumentNullException.ThrowIfNull(folder);
        try
        {
            if (Primitives.GetRealPath(folder) is not { } realPath)
            {
                return null;
            }

            var landing = Trace(Primitives, FsPath.Resolve(BaseDirectory, realPath, Rules), (identity, _) => identity == ancestor, PathWalker.MaxLinks);
            return landing is null ? null : landing.Container is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PathException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Decides whether a folder is, or holds somewhere below it, a root of the scope, by identity.
    /// </summary>
    /// <remarks>
    ///     A folder that holds a root (the root's folder, or any folder above it, including the folder that holds a file
    ///     root's file) cannot be moved, replaced, or deleted without moving or destroying the root away from the path the
    ///     scope's callers know it by (decision C16). Decided
    ///     from the folders each root's held handle stands in now (<see cref="StandsInside"/>), never from path text, so a
    ///     root reached by another spelling, a link, or a nested root is found; a root whose place cannot be told is
    ///     treated as held (fail closed). The follow mode holds no roots.
    /// </remarks>
    /// <param name="folder">The identity of the folder.</param>
    /// <returns>True when the folder is a root, or holds one, or the place of a root is unknown; false otherwise.</returns>
    public bool HoldsRoot(FileIdentity folder) =>
        Roots.Any(root => StandsInside(root.Handle, folder) is not false);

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
    ///     Opens one root as the host wrote it and captures its real path.
    /// </summary>
    /// <remarks>
    ///     The root is opened following links, because it is an outermost root: the path the host names, with every
    ///     link on it, is the host's own input and is trusted (a root that is a link to a share contacts the share; naming
    ///     a root authorizes opening it as written). A root that lies inside another root is never opened here, because
    ///     the path to it runs through content that is not trusted (see <see cref="OpenRoots"/> and
    ///     <see cref="OpenNestedRoot"/>). A folder is held as it always was. A regular file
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
    /// <param name="requested">The root as given, resolved against the base.</param>
    /// <param name="root">The root as given.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The held root.</returns>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.NotFound"/> for a missing root or one that is neither a regular file nor a
    ///     folder, and with <see cref="PathFault.ShortName"/> for a file written with a short (8.3) name on Windows.
    /// </exception>
    private static HeldRoot OpenRoot(
        IFileSystemPrimitives primitives,
        string baseDirectory,
        ResolvedPath requested,
        string root,
        PathRules rules)
    {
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
            FileIdentity? leafIdentity = null;
            var fileIsLocal = true;
            if (facts.Kind == EntryKind.File && requested.Segments.Count > 0)
            {
                // The file's own locality is kept: the folder that holds it describes only itself, and the file can be on
                // another file system than its folder (a mounted single file). Its identity is the grant: the entry that
                // has the name must be this file
                leaf = requested.Segments[^1];
                leafIdentity = facts.Identity;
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

            // A root written as a network path is never local, whatever its server reports; a file root is local only
            // when both the file and the folder held for it are
            var local = fileIsLocal && facts.Locality == FileSystemLocality.Local &&
                        !requested.Root.StartsWith(@"\\", StringComparison.Ordinal);

            // The file's handle is kept while the root is held where holding it blocks nobody (a name is not pinned by an
            // open handle, as on Linux and macOS): an inode is not given to another file while a handle holds it, so the
            // identity that is the grant cannot be inherited by a file that replaces this one. Where a held handle would
            // pin the name (Windows) it is not kept, so the file can still be replaced, and a file system there does not
            // give a new file the identity of a deleted one
            var pin = primitives.OpenedNamesPinned ? null : file;
            var held = Capture(baseDirectory, rules, requested, folder, primitives.GetRealPath(folder), local, leaf, facts.Identity, leafIdentity, pin);

            // The held root owns the folder handle (and the pin) from here on
            handedOver = true;
            file = pin is null ? file : null;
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
    ///     Opens one root that lies inside another root of the scope from the held handle of that root, and captures its
    ///     real path.
    /// </summary>
    /// <remarks>
    ///     The path to a nested root runs through content of its container, so it is not trusted: the names below the
    ///     container (see <see cref="Nesting"/>) are walked from its held handle, one name at a time and never by path,
    ///     under the scope's link mode and every other rule of a walk (a link at Block, or at Within a link whose target
    ///     is under no open root, a short name, a mount crossing). A refusal fails the creation of the scope. What the root
    ///     is, a file or a folder, is told by that walk and never by opening the path first: the entry is looked at from
    ///     the container's handle, so a link at it is decided by the link mode when the scope is created. A folder is
    ///     held; for a regular file the walk first covers its own name (it must still be a file), and then holds the
    ///     folder that holds the file, as for an outer file root, whose name stays decided by the link mode on every
    ///     access. The folder that is held must be the folder that was looked at first. The root is local only
    ///     when no step of the walks was marked as reduced, which is the case when every folder passed and the entry
    ///     itself are on a known local file system.
    /// </remarks>
    /// <param name="walker">The walker over the roots open so far.</param>
    /// <param name="container">The held root with the identity of the folder that contains the root.</param>
    /// <param name="requested">The root as given, resolved against the base.</param>
    /// <param name="root">The root as given.</param>
    /// <param name="nesting">Where the root lies: the names below its container.</param>
    /// <returns>
    ///     The held root, or <see langword="null"/> when the root is a file named by a link that lands under the container
    ///     (see <see cref="Nesting.ViaLastLink"/>), which is not nested.
    /// </returns>
    /// <exception cref="PathException">Thrown when the root is refused as an input fault, and with <see cref="PathFault.NotFound"/> for a missing root or one that is neither a regular file nor a folder.</exception>
    /// <exception cref="PathAccessException">Thrown when the walk refuses the root, or the folder changed while it was walked.</exception>
    private static HeldRoot? OpenNestedRoot(PathWalker walker, HeldRoot container, ResolvedPath requested, string root, Nesting nesting)
    {
        var primitives = walker.Roots.Primitives;
        var rules = primitives.Rules;

        // Names that reach content under another spelling than the one a walk checks are refused, as for any written path
        var hazards = PathSyntax.Parse(root, rules).Hazards;
        if ((hazards & PathHazards.ShortName) != 0)
        {
            throw new PathException(PathFault.ShortName, root);
        }

        if ((hazards & PathHazards.TrailingDotOrSpace) != 0)
        {
            throw new PathException(PathFault.InvalidName, root);
        }

        // What the root is (a file or a folder) is told by the walk itself: the entry it reaches is looked at first, from
        // the container's held handle, under the scope's link mode; nothing was opened by path to find out
        var below = nesting.Remaining;
        var written = nesting.Written;
        var folderPath = requested;
        var reduced = false;
        string? leaf = null;
        FileIdentity? leafIdentity = null;
        FileIdentity? probedFolder = null;
        FsHandle? pin = null;
        try
        {
            var probe = WalkNestedRoot(walker, container, below, OpenIntent.Facts, root, trailing: 0, written);
            if (nesting.ViaLastLink && probe.Facts!.Kind == EntryKind.File)
            {
                // The root's own name is a link in a folder outside every root, and what it names is a file under the
                // container: not nested, a file root named by a link (the caller opens it as written)
                probe.Handle!.Dispose();
                return null;
            }

            if (probe.Facts!.Kind == EntryKind.File && requested.Segments.Count > 0)
            {
                // For a file root the names end with its own, which was just walked and is now left to the folder that
                // holds it; its name is the leaf, as written
                leaf = requested.Segments[^1];
                pin = primitives.OpenedNamesPinned ? null : probe.Handle;
                if (pin is null)
                {
                    probe.Handle!.Dispose();
                }

                reduced = probe.Decision.ReducedGuarantees;
                leafIdentity = probe.Facts.Identity;
                below = below.Take(below.Count - 1).ToList();
                written--;
                folderPath = new ResolvedPath(requested.Root, requested.Segments.Take(requested.Segments.Count - 1).ToList(), rules);
            }
            else
            {
                probe.Handle!.Dispose();
                if (probe.Facts.Kind != EntryKind.Folder)
                {
                    throw new PathException(PathFault.NotFound, root, NotARootHint);
                }

                probedFolder = probe.Facts.Identity;
            }

            // Hold the folder: the root itself, or the folder that holds a file root
            var folder = WalkNestedRoot(walker, container, below, OpenIntent.ReadFolder, root, leaf is null ? 0 : 1, written);
            var local = !reduced && !folder.Decision.ReducedGuarantees;
            var held = folder.Handle!.CloseOnFailure(handle =>
            {
                // The folder the walk reached must be the one it looked at first, or the path changed in between
                if (probedFolder is not null && folder.Facts!.Identity != probedFolder)
                {
                    throw PathDecision.Refuse(PathFault.Changed, root, RootChangedHint).ToException();
                }

                return Capture(walker.Roots.BaseDirectory, rules, folderPath, handle, folder.RealPath, local, leaf, folder.Facts!.Identity, leafIdentity, pin);
            });

            // The held root owns the pin of the file from here on, as it owns the folder handle (see OpenRoot)
            pin = null;
            return held;
        }
        finally
        {
            pin?.Dispose();
        }
    }

    /// <summary>
    ///     Walks the names of a nested root from its container and decides on what the walk opens.
    /// </summary>
    /// <param name="walker">The walker over the roots open so far.</param>
    /// <param name="container">The held root to walk from.</param>
    /// <param name="relative">The names below the container.</param>
    /// <param name="intent">What the root will be used for: its facts, or to hold it as a folder.</param>
    /// <param name="root">The root as given, for the refusal.</param>
    /// <param name="trailing">How many written names of the root follow the last of <paramref name="relative"/>.</param>
    /// <param name="written">How many of the last of <paramref name="relative"/> are written names of the root.</param>
    /// <returns>The opened entry, owned by the caller.</returns>
    /// <exception cref="PathException">Thrown when the path is refused as an input fault or is missing.</exception>
    /// <exception cref="PathAccessException">Thrown when the walk refuses the path.</exception>
    private static WalkResult WalkNestedRoot(
        PathWalker walker,
        HeldRoot container,
        IReadOnlyList<string> relative,
        OpenIntent intent,
        string root,
        int trailing,
        int written)
    {
        WalkResult result;
        try
        {
            result = walker.Resolve(container, relative, intent, root, trailing, written);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PathException(PathFault.NotFound, root, NotARootHint, ex);
        }

        if (result.Decision.IsAllowed)
        {
            return result;
        }

        // Say that the root is nested and that naming its real path is the fix; a link at Block is named as the walk
        // found it. The decisions about a missing root and about the form or kind of a root are the ones of any root
        var decision = result.Decision;
        Exception refusal = decision.Fault switch
        {
            PathFault.NotFound => new PathException(PathFault.NotFound, root, NotARootHint),
            PathFault.LinkRefused => PathDecision.RefuseLink(decision.Input, decision.LinkPath, NestedRootHint).ToException(),
            PathFault.OutsideRoots => PathDecision.Refuse(PathFault.OutsideRoots, decision.Input, NestedOutsideRootsHint(decision)).ToException(),
            PathFault.MountCrossing => PathDecision.Refuse(PathFault.MountCrossing, decision.Input, NestedRootMountHint).ToException(),
            _ => decision.ToException(),
        };
        throw refusal;
    }

    /// <summary>
    ///     Builds the fix of the refusal of a nested root whose walk led outside the roots.
    /// </summary>
    /// <remarks>
    ///     The walker names the link of the caller's text in the hint of such a refusal when it can (it never names the
    ///     link's target); the nested-root message keeps that naming, so it names the root (the input) and the link.
    ///     Without a nameable link the hint is the generic one of a nested root.
    /// </remarks>
    /// <param name="decision">The walk's <see cref="PathFault.OutsideRoots"/> refusal.</param>
    /// <returns>The hint for the refusal of the nested root.</returns>
    private static string NestedOutsideRootsHint(PathDecision decision) =>
        decision.Hint is { } hint && hint != PathMessages.ResolveHint(PathFault.OutsideRoots, decision.Input, null)
            ? $"this root is inside another root of the scope, so it is opened through that root under the scope's link mode, and {hint}; name the root by its real path"
            : NestedRootHint;

    /// <summary>
    ///     Captures the real path of an open root folder and builds the held root.
    /// </summary>
    /// <param name="baseDirectory">The normalized base folder.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <param name="requested">The root as requested (for a file root, its folder).</param>
    /// <param name="folder">The open folder handle, which the held root owns from here on.</param>
    /// <param name="realText">The real path of the folder, or <see langword="null"/> when unavailable.</param>
    /// <param name="local">True when the root is on a known local file system and not written as a network path.</param>
    /// <param name="leaf">The name of the one file of a file root, or <see langword="null"/> for a folder root.</param>
    /// <param name="identity">The identity of the folder.</param>
    /// <param name="leafIdentity">The identity of the file of a file root, or <see langword="null"/> for a folder root.</param>
    /// <param name="pin">The open handle of the file of a file root that the root keeps, or <see langword="null"/>.</param>
    /// <returns>The held root.</returns>
    private static HeldRoot Capture(
        string baseDirectory,
        PathRules rules,
        ResolvedPath requested,
        FsHandle folder,
        string? realText,
        bool local,
        string? leaf,
        FileIdentity identity,
        FileIdentity? leafIdentity,
        FsHandle? pin)
    {
        var real = FsPath.Resolve(baseDirectory, realText ?? requested.Text, rules);
        return new HeldRoot(requested, real, folder, local, leaf)
        {
            Identity = leaf is null ? identity : null,
            FolderIdentity = identity,
            LeafIdentity = leafIdentity,
            LeafPin = pin,
            AllowedPath = leaf is null ? real.Text : FsPath.Join(real.Text, [leaf], rules),
        };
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
///     Where an absolute link target lands: the open root whose folder the walk of the target stands in, by identity.
/// </summary>
/// <param name="Root">The root the walk continues from, by its held handle.</param>
/// <param name="Below">The names still to be walked below the root's folder, which may hold '..' from a link.</param>
/// <param name="Links">How many links the walk of the target read.</param>
internal sealed record Landed(HeldRoot Root, IReadOnlyList<string> Below, int Links);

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
    /// <param name="leafName">The name of the file of a file root, which selects it, or <see langword="null"/> for a folder root.</param>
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
    ///     Gets the name of the file of a file root, as the root was written, which selects what is looked at below the
    ///     root's folder (see <see cref="Selects"/>); <see langword="null"/> for a folder root. The name grants nothing:
    ///     the grant is the file, by <see cref="LeafIdentity"/>.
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
    ///     Gets the identity of the folder this root holds: the root folder's, or for a file root the folder that holds
    ///     the file (which is not granted, so <see cref="Identity"/> is <see langword="null"/>).
    /// </summary>
    /// <remarks>
    ///     What the file system says this root is, whatever it was written as: the identity the roots of a scope are
    ///     compared by when it is decided which root lies inside which.
    /// </remarks>
    public FileIdentity FolderIdentity { get; init; }

    /// <summary>
    ///     Gets the identity of the file of a file root, read from the file's own handle when the root was opened (a
    ///     root written as a link is the file the link led to); <see langword="null"/> for a folder root.
    /// </summary>
    /// <remarks>
    ///     What a file root grants: an entry opened below its folder is inside the root only if it has this identity (see
    ///     <see cref="AccessEvaluator.CheckOpened"/>), so the grant is the file and never its name. The name
    ///     (<see cref="LeafName"/>) only selects which written paths are looked at.
    /// </remarks>
    public FileIdentity? LeafIdentity { get; init; }

    /// <summary>
    ///     Gets the open handle of the file of a file root, kept for the root's lifetime where holding it blocks nobody
    ///     (Linux and macOS), or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    ///     Nothing is read through it. An inode is not given to another file while a handle holds it, so a file that
    ///     replaces the root's file after the scope was created never has <see cref="LeafIdentity"/>, even on a file
    ///     system that reuses the inodes of deleted files immediately. Where a held handle would pin the file's name
    ///     (Windows) it is not kept, so the file can still be replaced.
    /// </remarks>
    public FsHandle? LeafPin { get; init; }

    /// <summary>
    ///     Gets both spellings of the root with their segment counts, for mapping written paths onto the root.
    /// </summary>
    public IReadOnlyList<(string Text, int Depth)> Spellings { get; }

    /// <summary>
    ///     Decides whether the segments below the root's folder select an entry this root can contain: any for a folder
    ///     root, and for a file root exactly one name, the file's name by the platform's rule for names.
    /// </summary>
    /// <remarks>
    ///     A lexical selection that can only refuse, never a grant. It chooses which written paths are looked at, so that
    ///     every other name in a file root's folder is outside the roots before any I/O, whether it exists or not (a
    ///     sibling is never told apart by what the folder holds). What a file root grants is decided on the entry that
    ///     is opened, by its identity (<see cref="LeafIdentity"/>), so a name this accepts that has another file now (the
    ///     file replaced, or a case variant that a file system tells apart from the file's name) is refused, and a rule
    ///     for names that differs from the file system's directory can no longer admit a different file.
    /// </remarks>
    /// <param name="relative">The segments below the root's folder.</param>
    /// <returns>True when the root can contain an entry at them.</returns>
    public bool Selects(IReadOnlyList<string> relative) =>
        LeafName is null ||
        (relative.Count == 1 &&
         string.Equals(PathIdentity.Prepare(relative[0]), PathIdentity.Prepare(LeafName), PathIdentity.Comparison));

    /// <summary>
    ///     Closes the held handles.
    /// </summary>
    public void Dispose()
    {
        Handle.Dispose();
        LeafPin?.Dispose();
    }
}
