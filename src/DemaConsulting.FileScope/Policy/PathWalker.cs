namespace DemaConsulting.FileScope;

/// <summary>
///     The single handle-based resolution walk that applies the link mode on every operating system.
/// </summary>
/// <remarks>
///     A check of a path followed by an open of the same path is a time-of-check to time-of-use race: a link created
///     or swapped in between redirects the open. In the contained modes this walk therefore never opens a path: it
///     starts from a held root handle and opens one name at a time relative to the folder handle it already holds,
///     without following links. A link is refused (block) or followed only by walking its target from a held handle
///     (within), so every entry it opens was reached from inside a root, and every folder it opens is classified by
///     file-system locality, so a network or userspace file system mounted inside a root is refused unless the scope
///     accepted reduced guarantees, in which case the opened entry's decision is marked
///     <see cref="PathDecision.ReducedGuarantees"/> so the caller learns that this operation crossed such a file system.
///     Every entry it opens (each folder passed, the final entry, a listed child, and each folder of the settled chain)
///     must also be on the mount of the folder it was opened from, unless it is itself a held root, so a bind mount or
///     another local volume mounted inside a root is refused with <see cref="PathFault.MountCrossing"/> (threat model
///     R3), with or without reduced guarantees.
///     A kernel fast path is used where the primitives offer one; it may open, refuse, or
///     defer to the walk, but never widen access or cross a mount. After the walk the
///     opened handle's facts are decided by <see cref="AccessEvaluator"/> as defense in depth, from observations on
///     the handle only: facts, real path, and facts again, so a name removed after the open is never trusted. Each
///     call is independent; the walker is thread-safe while its root set is open.
/// </remarks>
internal sealed class PathWalker
{
    /// <summary>The most links one walk follows (the Linux symbolic-link limit).</summary>
    internal const int MaxLinks = 40;

    /// <summary>How often a name that stops being a link between classification and reading is classified again.</summary>
    private const int MaxRetries = 8;

    /// <summary>The prefix of an NT object path in a Windows link target.</summary>
    private const string NtPrefix = @"\??\";

    /// <summary>The prefix of a Win32 extended-length path in a Windows link target.</summary>
    private const string ExtendedPrefix = @"\\?\";

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathWalker"/> class.
    /// </summary>
    /// <param name="roots">The scope's roots, link mode, and primitives.</param>
    /// <param name="evaluator">The decision unit.</param>
    /// <param name="useKernelFastPath">False to always walk component by component (tests and diagnosis).</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public PathWalker(RootSet roots, AccessEvaluator evaluator, bool useKernelFastPath = true)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(evaluator);
        Roots = roots;
        Evaluator = evaluator;
        UseKernelFastPath = useKernelFastPath;
    }

    /// <summary>
    ///     Gets the scope's roots, link mode, and primitives.
    /// </summary>
    public RootSet Roots { get; }

    /// <summary>
    ///     Gets the decision unit.
    /// </summary>
    public AccessEvaluator Evaluator { get; }

    /// <summary>
    ///     Gets a value indicating whether the kernel fast path is used when the primitives offer one.
    /// </summary>
    public bool UseKernelFastPath { get; }

    /// <summary>
    ///     Gets the primitives of the scope.
    /// </summary>
    private IFileSystemPrimitives Primitives => Roots.Primitives;

    /// <summary>
    ///     Opens a path as written, resolved against the scope's base folder, and decides on it.
    /// </summary>
    /// <param name="path">The path as the caller wrote it. Must not be null.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <returns>
    ///     The open handle with its facts and real path when allowed; otherwise the refusal (any handle opened on the
    ///     way has been closed).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public WalkResult TryOpen(string path, OpenIntent intent)
    {
        var (resolved, written) = CheckPath(path);
        if (!written.IsAllowed)
        {
            return WalkResult.Refused(written);
        }

        // The follow mode trusts links and opens by path; the contained modes walk from a held root
        if (!Roots.IsContained)
        {
            return OpenFollowing(resolved!, intent, path);
        }

        var (root, relative) = Roots.RootFor(resolved!)!.Value;
        return Resolve(root, relative, intent, path);
    }

    /// <summary>
    ///     Resolves a path as written against the scope's base folder and makes the lexical decision on it, before any
    ///     I/O.
    /// </summary>
    /// <remarks>
    ///     Shared by every operation of the scope, so reads, listings, metadata queries, and changes refuse the same
    ///     written forms with the same faults.
    /// </remarks>
    /// <param name="path">The path as the caller wrote it. Must not be null.</param>
    /// <returns>
    ///     The resolved path and the allowed decision; or the refusal (a parse fault or a <see cref="AccessEvaluator.CheckWritten"/>
    ///     refusal), with the resolved path when it could be resolved. An allowed path in a contained mode is under a root.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    public (ResolvedPath? Resolved, PathDecision Decision) CheckPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // Lexical decisions come first: invalid forms are refused before any I/O
        ParsedPath parsed;
        ResolvedPath? resolved = null;
        try
        {
            parsed = PathSyntax.Parse(path, Roots.Rules);
            if (PathNormalizer.FaultOf(parsed.Form) == PathFault.None)
            {
                resolved = FsPath.Resolve(Roots.BaseDirectory, path, Roots.Rules);
            }
        }
        catch (PathException ex)
        {
            return (null, ex.ToDecision());
        }

        return (resolved, Evaluator.CheckWritten(parsed, resolved, path));
    }

    /// <summary>
    ///     Opens a path as written and throws when it is refused.
    /// </summary>
    /// <param name="path">The path as the caller wrote it. Must not be null.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <returns>The open handle, owned by the caller.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal.</exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public FsHandle Open(string path, OpenIntent intent)
    {
        var result = TryOpen(path, intent);
        return result.Decision.IsAllowed ? result.Handle! : throw result.Decision.ToException();
    }

    /// <summary>
    ///     Resolves normalized segments below a held root, applying the link mode, and decides on the opened entry.
    /// </summary>
    /// <remarks>
    ///     A link refused on the way is named in the refusal (<see cref="PathDecision.LinkPath"/>) by the caller's own
    ///     text through it: the segments of <paramref name="relative"/> after the link, plus
    ///     <paramref name="inputTrailing"/>, are the surviving segments of <paramref name="input"/> after it. When the
    ///     kernel fast path refuses a link without saying which, the path is walked again component by component to find
    ///     it; if that walk does not meet the same refusal (the link changed in between), the refusal names no link.
    /// </remarks>
    /// <param name="root">The held root to start from.</param>
    /// <param name="relative">The collapsed segments below the root (no '.' or '..').</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <param name="input">The path as the caller wrote it, for decisions.</param>
    /// <param name="inputTrailing">
    ///     How many written segments of <paramref name="input"/> follow the last of <paramref name="relative"/>: zero when
    ///     the walk resolves the whole path, more when it reaches only a folder of it (the parent of a change's target).
    /// </param>
    /// <param name="writtenTail">
    ///     How many of the last segments of <paramref name="relative"/> are written segments of <paramref name="input"/>;
    ///     the segments before them came from a link of the path to the root and are not named in a refusal. Every
    ///     segment by default, which is the case of a path that was written below its root.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public WalkResult Resolve(
        HeldRoot root,
        IReadOnlyList<string> relative,
        OpenIntent intent,
        string input,
        int inputTrailing = 0,
        int writtenTail = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(input);

        // A walk from a root that is not local, or on the name-based fallback, runs with reduced guarantees whatever
        // it opens
        var reduced = StartsReduced(root);

        // The root itself is reopened, so the caller always owns the returned handle; the folder that holds a file root is
        // not part of its grant
        if (relative.Count == 0)
        {
            return root.IsFile
                ? WalkResult.Refused(PathDecision.Refuse(PathFault.OutsideRoots, input))
                : Decide(Primitives.ReopenDirectory(root.Handle), root, relative, intent, input, reduced, crossed: false, requestedFromListing: false);
        }

        // The kernel fast path may open, refuse, or defer; it never widens access, and it never crosses a mount (Linux
        // RESOLVE_NO_XDEV fails on any mount crossing, including a bind mount, and macOS defers when the opened entry is
        // on another device than the root), so what it opens is on the root's mount; that is checked again against the
        // root's mount as defense in depth. A file root skips it: one name gains nothing, and a kernel that follows a
        // relative link beneath the folder would reach a sibling
        if (UseKernelFastPath && !root.IsFile && (Primitives.Capabilities & PrimitiveCapabilities.KernelResolve) != 0)
        {
            var fast = Primitives.TryKernelResolve(root.Handle, string.Join('/', relative), Roots.Mode, intent);
            switch (fast.Status)
            {
                case KernelStatus.Opened:
                    {
                        var crossed = fast.Handle!.CloseOnFailure(handle => Crosses(root.Handle, handle));
                        return Decide(fast.Handle, root, relative, intent, input, reduced, crossed, requestedFromListing: false);
                    }
                case KernelStatus.Refused:
                    return RefusedByKernel(root, relative, intent, input, inputTrailing);
                default:
                    break;
            }
        }

        var walk = Walk(root, relative, intent, input, inputTrailing, writtenTail, toParent: false, out _);
        return walk.Handle is null
            ? WalkResult.Refused(walk.Decision)
            : Decide(walk.Handle, walk.Root!, relative, intent, input, reduced || walk.Decision.ReducedGuarantees, walk.Crossed, requestedFromListing: false);
    }

    /// <summary>
    ///     Builds the refusal of a path whose link the kernel fast path refused, naming the link when a walk finds it.
    /// </summary>
    /// <remarks>
    ///     The fast path reports only that some component is a link (<c>ELOOP</c>). Refusals are rare, so the path is
    ///     walked again component by component, which applies the same link mode and finds the first link; its refusal,
    ///     with the link named, is returned. When the walk does not end in a named link refusal (the link was removed or
    ///     replaced in between, or it lies above the written path), any handle it opened is closed and the fast path's
    ///     refusal is returned without a link path, as before; so is it when the walk fails with an operating-system
    ///     denial or error because the files changed in between, so the caller always gets the link refusal. A link whose
    ///     own name the deny patterns refuse is <see cref="PathFault.Denied"/> instead (decision C14, G7), which the walk
    ///     decides before it refuses the link.
    /// </remarks>
    /// <param name="root">The held root.</param>
    /// <param name="relative">The collapsed segments below the root.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="inputTrailing">How many written segments follow the last of <paramref name="relative"/>.</param>
    /// <returns>A refused result with <see cref="PathFault.LinkRefused"/>.</returns>
    private WalkResult RefusedByKernel(HeldRoot root, IReadOnlyList<string> relative, OpenIntent intent, string input, int inputTrailing)
    {
        (FsHandle? Handle, HeldRoot? Root, PathDecision Decision, bool Crossed) walk;
        try
        {
            walk = Walk(root, relative, intent, input, inputTrailing, int.MaxValue, toParent: false, out _);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Only naming the link failed: the kernel's refusal stands
            return WalkResult.Refused(PathDecision.RefuseLink(input, linkPath: null));
        }

        if (walk.Handle is null && walk.Decision.Fault == PathFault.LinkRefused && walk.Decision.LinkPath is not null)
        {
            return WalkResult.Refused(walk.Decision);
        }

        // A link whose own name the deny patterns refuse is Denied before it is a link (decision C14, G7)
        if (walk.Handle is null && walk.Decision.Fault == PathFault.Denied)
        {
            return WalkResult.Refused(walk.Decision);
        }

        walk.Handle?.Dispose();
        return WalkResult.Refused(PathDecision.RefuseLink(input, linkPath: null));
    }

    /// <summary>
    ///     Resolves the folder and the final name that a change to a name below a held root would be made at, following
    ///     the link mode when that name is a link.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The resolve-to-parent-and-final-name mode of the walk. Every folder is opened one name at a time relative
    ///         to the folder held before it, without following a link, exactly as <see cref="Resolve"/> does. The final
    ///         name is not opened but looked at, relative to its held folder and without following it: when it is not a
    ///         link (a file, a folder, or nothing yet) the folder that holds it is returned with the name, so the caller
    ///         changes the name with one operation relative to that held handle. When it is a link, the mode decides: the
    ///         block mode refuses it (<see cref="PathFault.LinkRefused"/>, naming the link in the caller's text), and the
    ///         within mode reads it with <c>ReadLink</c> on the held folder, splices its target into the names still to
    ///         walk (relative targets continue from the link's folder, <c>..</c> pops the held folders, absolute targets
    ///         are walked by names from their file-system root and restarted from the held handle of the root whose folder
    ///         the walk stands in, by identity), and loops on the new final
    ///         name, so a chain of links is resolved by the same loop, bounded by <see cref="MaxLinks"/>, and a loop is
    ///         refused. A target that lies under no root is <see cref="PathFault.OutsideRoots"/>; no folder is created
    ///         from a link's text, so a dangling link resolves to a name that does not exist yet in a folder that does.
    ///         A walk that ends with no name left (a link to <c>.</c>, <c>..</c>, or a root) is refused with
    ///         <see cref="PathFault.NotRegularFile"/>. The kernel fast path is never used.
    ///     </para>
    ///     <para>
    ///         The result is decided as a change: the scope must allow changes and the root the target was reached under
    ///         must not be a file root (<see cref="AccessEvaluator.CheckChangeUnder"/>, so a link whose
    ///         target is the file of a file root is <see cref="PathFault.Denied"/>), then the folder is decided on as
    ///         the end of a walk is (locality, mount boundary, settled confirmation, real path under a root).
    ///     </para>
    /// </remarks>
    /// <param name="root">The held root to start from.</param>
    /// <param name="relative">The collapsed segments of the name below the root, ending with the name (no '.' or '..').</param>
    /// <param name="input">The path as the caller wrote it, for decisions.</param>
    /// <returns>
    ///     The folder (owned by the caller), the final name that is not a link, the root they were reached under, and the
    ///     allowed decision, marked <see cref="PathDecision.ReducedGuarantees"/> when a step ran with reduced guarantees;
    ///     otherwise the refusal, with no handle left open.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public ParentWalk ResolveParent(HeldRoot root, IReadOnlyList<string> relative, string input)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(input);

        if (relative.Count == 0)
        {
            return ParentWalk.Refused(PathDecision.Refuse(PathFault.NotRegularFile, input));
        }

        var walk = Walk(root, relative, OpenIntent.ReadFolder, input, inputTrailing: 0, int.MaxValue, toParent: true, out var name);
        if (walk.Handle is null)
        {
            return ParentWalk.Refused(walk.Decision);
        }

        // The target is under a folder root of a scope that allows changes; the folder that holds a file root is not a
        // grant of the file root, so a link to it is refused here and never written
        var change = Evaluator.CheckChangeUnder(input, walk.Root);
        if (!change.IsAllowed)
        {
            walk.Handle.Dispose();
            return ParentWalk.Refused(change);
        }

        var decided = Decide(
            walk.Handle,
            walk.Root,
            requested: null,
            OpenIntent.ReadFolder,
            input,
            StartsReduced(root) || walk.Decision.ReducedGuarantees,
            crossed: false,
            requestedFromListing: false);
        return decided.Handle is null
            ? ParentWalk.Refused(decided.Decision)
            : new ParentWalk(decided.Handle, name!, walk.Root, decided.Decision);
    }

    /// <summary>
    ///     Reads the metadata of a name in a held folder without following a link, reporting a denial for the path as
    ///     the caller wrote it.
    /// </summary>
    /// <param name="folder">The held folder.</param>
    /// <param name="name">The name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The metadata, or <see langword="null"/> when the name does not exist.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown, naming the path as written, when reading the metadata is denied.</exception>
    public ChildMetadata? StatName(FsHandle folder, string name, string input)
    {
        try
        {
            return Primitives.StatChild(folder, name);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"Access to '{input}' is denied by the operating system.", ex);
        }
    }

    /// <summary>
    ///     Opens one name relative to a held folder without following a link, and decides on the opened entry as a walk
    ///     decides on the entry it ends on.
    /// </summary>
    /// <remarks>
    ///     A recursive walk lists a folder it holds and then opens each listed name; opening the name relative to that
    ///     folder's handle, without following, means a name swapped for a link after the listing is reported as a link
    ///     and never opened, and a folder swapped elsewhere cannot redirect the open. The opened entry is decided exactly
    ///     as <see cref="Resolve"/> decides the end of a walk (kind, file-system locality, mount boundary, settled name
    ///     confirmation, real path under a root, hard links, and in the block mode the spelling), so a child decision
    ///     cannot be weaker than a path decision; a child on another local mount than the folder (a mount point inside
    ///     the walked tree) is refused with <see cref="PathFault.MountCrossing"/> unless it is itself a held root. The
    ///     spelling is classified by <see cref="AccessEvaluator.CheckOpened"/> as for a path walk. By default the names
    ///     come from the folder's own listing (<paramref name="requestedFromListing"/>): in the block mode a child whose
    ///     real path no longer spells its requested names is refused with <see cref="PathFault.Changed"/>, never
    ///     <see cref="PathFault.ShortName"/>, because the entry or a folder above it was renamed or exchanged. A caller
    ///     that wrote the names itself passes false, and the mismatch is classified exactly as <see cref="Resolve"/>
    ///     classifies it (<see cref="PathFault.ShortName"/> for a written segment shaped as a short-name alias). A walk
    ///     from a root that is not local, or on the name-based fallback, is marked reduced.
    /// </remarks>
    /// <param name="folder">The held folder; it stays owned by the caller.</param>
    /// <param name="root">The root the folder was reached under, or <see langword="null"/> in the follow mode.</param>
    /// <param name="requested">The requested segments of the child below <paramref name="root"/> (the folder's segments and the name).</param>
    /// <param name="name">The single name to open.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <param name="input">The path of the child as reported to the caller, for decisions.</param>
    /// <param name="requestedFromListing">
    ///     True (the default) when the requested names come from a folder listing, as in a recursive walk; false when the
    ///     caller wrote them, as for the final name of a conditional deletion.
    /// </param>
    /// <returns>
    ///     The status of the open and the result: with <see cref="ChildStatus.Opened"/>, the decided result (the handle is
    ///     owned by the caller when allowed; in the block mode a child renamed or exchanged after it was listed or opened
    ///     is refused with <see cref="PathFault.Changed"/>, and a written short-name alias with
    ///     <see cref="PathFault.ShortName"/> when <paramref name="requestedFromListing"/> is false); with <see cref="ChildStatus.Link"/>, a refusal with
    ///     <see cref="PathFault.LinkRefused"/> whose <see cref="PathDecision.LinkPath"/> is <paramref name="input"/> (nothing was opened); with <see cref="ChildStatus.NotFound"/> or
    ///     <see cref="ChildStatus.NotDirectory"/>, a refusal with <see cref="PathFault.NotFound"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument other than <paramref name="root"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies opening the name.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public (ChildStatus Status, WalkResult Result) OpenChild(
        FsHandle folder,
        HeldRoot? root,
        IReadOnlyList<string> requested,
        string name,
        OpenIntent intent,
        string input,
        bool requestedFromListing = true)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(input);

        // The name decided is the name acted on: a name that does not satisfy the native name contract (a listed name
        // of bytes that are not valid UTF-8, for one) is refused before anything is opened; the status is Opened with a
        // refused decision, as for any other refusal of a decided entry, so no caller reads it as a vanished name
        var nameDecision = Evaluator.CheckName(name, input);
        if (!nameDecision.IsAllowed)
        {
            return (ChildStatus.Opened, WalkResult.Refused(nameDecision));
        }

        var child = Primitives.OpenChild(folder, name, intent);
        if (child.Status == ChildStatus.Opened)
        {
            // The child must be on its folder's mount unless it is a held root (decided after its locality)
            var crossed = child.Handle!.CloseOnFailure(handle => Crosses(folder, handle));
            var reduced = root is not null && StartsReduced(root);
            return (child.Status, Decide(child.Handle, root, requested, intent, input, reduced, crossed, requestedFromListing));
        }

        return child.Status switch
        {
            ChildStatus.Link => (child.Status, WalkResult.Refused(PathDecision.RefuseLink(input, input))),
            ChildStatus.AccessDenied => throw new UnauthorizedAccessException($"Access to '{input}' is denied by the operating system."),
            _ => (child.Status, WalkResult.Refused(PathDecision.Refuse(PathFault.NotFound, input))),
        };
    }

    /// <summary>
    ///     Decides whether an entry opened from a folder in a contained walk crossed onto another mount.
    /// </summary>
    /// <remarks>
    ///     Compares the mount of the entry with the mount of the folder it was opened from, so by induction every entry
    ///     of a walk is on the mount of the held root the walk started from (or landed under). A crossing into a
    ///     folder that is itself a held root is not reported: the caller allowed that folder explicitly. A mount that
    ///     cannot be read is reported as a crossing (fail closed); whether a crossing is refused is decided by
    ///     <see cref="AccessEvaluator.CheckMount"/> after the locality of the entry. Primitives that cannot report mounts
    ///     (<see cref="PrimitiveCapabilities.HandleMount"/>) run a contained scope only with reduced guarantees, and
    ///     then no crossing is reported. The follow mode never reports one.
    /// </remarks>
    /// <param name="folder">The held folder the entry was opened from (the root, for an entry the kernel fast path opened).</param>
    /// <param name="entry">The opened entry.</param>
    /// <returns>True when the entry is on another mount than the folder and is not a held root.</returns>
    /// <exception cref="IOException">Thrown when the identity of an entry on another mount cannot be read.</exception>
    private bool Crosses(FsHandle folder, FsHandle entry)
    {
        if (!Roots.IsContained || (Primitives.Capabilities & PrimitiveCapabilities.HandleMount) == 0)
        {
            return false;
        }

        var folderMount = Primitives.GetMountId(folder);
        if (folderMount is not null && folderMount == Primitives.GetMountId(entry))
        {
            return false;
        }

        return !Roots.IsRoot(Primitives.GetInfo(entry).Identity);
    }

    /// <summary>
    ///     Decides whether a contained walk from a root runs with reduced guarantees before it opens anything.
    /// </summary>
    /// <remarks>
    ///     The file-system class of a root is known before anything is walked, so a caller that cannot report a
    ///     reduction can refuse it as a gate (<see cref="ParentWalker"/>) instead of after the walk.
    /// </remarks>
    /// <param name="root">The root the walk starts from or landed under.</param>
    /// <returns>
    ///     True in the contained modes when the root is not on a known local file system or the primitives are the
    ///     name-based fallback without race-safe reads; false otherwise.
    /// </returns>
    public bool StartsReduced(HeldRoot root) =>
        Roots.IsContained &&
        (!root.IsLocal ||
         (Primitives.Capabilities & PrimitiveCapabilities.RaceSafeRead) != PrimitiveCapabilities.RaceSafeRead);

    /// <summary>
    ///     Opens a resolved path in the follow mode (trusted: links are followed by the operating system).
    /// </summary>
    /// <remarks>
    ///     Used by <see cref="TryOpen"/> and by the Writing subsystem to reach the folders of an output in the follow mode.
    ///     It never applies roots, so it refuses to run for a contained scope.
    /// </remarks>
    /// <param name="resolved">The resolved path.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The open handle when allowed; otherwise the refusal.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the scope is contained.</exception>
    public WalkResult OpenFollowing(ResolvedPath resolved, OpenIntent intent, string input)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(input);
        if (Roots.IsContained)
        {
            throw new InvalidOperationException("A contained scope never opens by path.");
        }

        FsHandle handle;
        try
        {
            handle = intent == OpenIntent.Facts ? Primitives.OpenForFacts(resolved.Text) : Primitives.OpenRoot(resolved.Text);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return WalkResult.Refused(PathDecision.Refuse(PathFault.NotFound, input));
        }

        return Decide(handle, null, null, intent, input, reduced: false, crossed: false, requestedFromListing: false);
    }

    /// <summary>
    ///     Decides on an opened handle and closes it when refused.
    /// </summary>
    /// <remarks>
    ///     Every observation is taken on the held handle, never by path. In the contained modes the facts are read,
    ///     then the real path, then (when the decision relies on a link count of one) the folder of that real path is
    ///     synchronized so no removal in progress there is half done, and the final name is looked up in that folder,
    ///     relative to its handle and without following a link, and must be the held file; then the facts and the real
    ///     path are read again. The two fact readings must agree, and so must the two real paths of a decision that
    ///     relies on one link; a link added or a name removed between the open and the decision is then seen by the
    ///     real path, the name lookup, or the second facts, or refused as changed. The decision uses the last
    ///     observation. The follow mode reads the facts and the real path once. An allowed decision is marked
    ///     <see cref="PathDecision.ReducedGuarantees"/> when the walk, the opened entry, or a folder of the settled
    ///     chain ran with reduced guarantees.
    /// </remarks>
    /// <param name="handle">The opened handle.</param>
    /// <param name="root">The root the walk ended under, or <see langword="null"/> in the follow mode.</param>
    /// <param name="requested">The requested segments below the root, or <see langword="null"/>.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="reduced">True when the walk that opened the handle already ran with reduced guarantees.</param>
    /// <param name="crossed">
    ///     True when the handle is on another mount than the folder it was opened from and is not a held root (see
    ///     <see cref="Crosses"/>); decided after the entry's locality.
    /// </param>
    /// <param name="requestedFromListing">
    ///     True when the requested segments are names read from a folder listing (see <see cref="OpenChild"/>), so a
    ///     spelling mismatch is a rename, never an alias; passed to <see cref="AccessEvaluator.CheckOpened"/>, which
    ///     classifies a block-mode mismatch as <see cref="PathFault.Changed"/> or <see cref="PathFault.ShortName"/>.
    /// </param>
    /// <returns>The result.</returns>
    private WalkResult Decide(
        FsHandle handle,
        HeldRoot? root,
        IReadOnlyList<string>? requested,
        OpenIntent intent,
        string input,
        bool reduced,
        bool crossed,
        bool requestedFromListing)
    {
        try
        {
            // Facts and real path, all on the same handle; an entry not on a known local file system is refused before
            // the confirmation, whose settle step relies on the local kernel's folder lock, and an entry on another
            // local mount than its folder is refused before it is used
            var facts = Primitives.GetInfo(handle);
            var realPath = Primitives.GetRealPath(handle);
            var decision = PathDecision.Allow(input);
            if (Roots.IsContained)
            {
                decision = Evaluator.CheckLocality(facts.Locality, input);
                reduced |= decision.ReducedGuarantees;
                if (decision.IsAllowed)
                {
                    decision = Evaluator.CheckMount(crossed, facts.Locality, input);
                }

                if (decision.IsAllowed)
                {
                    (decision, facts, realPath) = Confirm(handle, facts, realPath, intent, input);
                    reduced |= decision.ReducedGuarantees;
                }
            }

            if (decision.IsAllowed)
            {
                decision = Evaluator.CheckOpened(facts, realPath, root, requested, intent, input, requestedFromListing);
            }

            if (!decision.IsAllowed)
            {
                handle.Dispose();
                return WalkResult.Refused(decision);
            }

            return new WalkResult(handle, decision.WithReducedGuarantees(reduced), facts, realPath);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Confirms the first observations of an opened handle by settling removals in progress and confirming the name
    ///     in its folder (where the decision relies on a link count of one) and observing the facts and the real path
    ///     again.
    /// </summary>
    /// <param name="handle">The opened handle.</param>
    /// <param name="facts">The facts read first.</param>
    /// <param name="realPath">The real path read first, or <see langword="null"/>.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.NetworkRefused"/> when, for a decision that relies on one link, a folder of
    ///     the settled chain is not on a known local file system; with <see cref="PathFault.Changed"/> when the facts
    ///     disagree or, for such a decision, the folder cannot be settled, the name in it is not the held file, or the
    ///     real paths disagree; and the last observations.
    /// </returns>
    private (PathDecision Decision, EntryFacts Facts, string? RealPath) Confirm(
        FsHandle handle,
        EntryFacts facts,
        string? realPath,
        OpenIntent intent,
        string input)
    {
        // A link count of one observed while a removal of the opened name is still in progress would hide the other
        // link: wait for removals in the folder that holds the name, then confirm in that folder that the name is
        // still the held file, before observing again
        var relies = realPath is not null && Evaluator.ReliesOnSingleLink(facts, intent);
        var settled = !relies || Primitives.PinsOpenedName(intent)
            ? PathDecision.Allow(input)
            : SettleAndConfirmName(realPath!, facts.Identity, input);

        // The second observations must describe the same entry and, where the decision relies on a single link, under
        // the same live name; a file with several links may report any of them on macOS, so its name may differ
        var again = Primitives.GetInfo(handle);
        var realAgain = Primitives.GetRealPath(handle);
        var decision = settled.IsAllowed
            ? Evaluator.CheckUnchanged(facts, again, input).WithReducedGuarantees(settled.ReducedGuarantees)
            : settled;
        if (decision.IsAllowed && relies && !string.Equals(realPath, realAgain, StringComparison.Ordinal))
        {
            decision = PathDecision.Refuse(PathFault.Changed, input);
        }

        return (decision, again, realAgain);
    }

    /// <summary>
    ///     Opens the folder that a real path names as its parent, walking from the root that contains it without
    ///     following links, synchronizes it, and confirms that the final name of the real path in that folder is the
    ///     held file.
    /// </summary>
    /// <remarks>
    ///     The final name is opened relative to the synchronized folder handle without following a link, and its
    ///     identity must equal the identity of the held handle. A reported real path is never trusted as a path: it may
    ///     name a removed name (macOS reports a cached one) or have been confirmed through a folder swapped for a link,
    ///     and only a lookup relative to a folder reached from a root without following links shows whether the name is
    ///     live there and is the held file. A name that is missing, is a link, cannot be opened, or is another file
    ///     fails the confirmation, which is refused as changed. The folder lock serializes only changes made through the
    ///     local kernel, so every folder of the chain must be on a known local file system (a file system mounted over a
    ///     folder of the chain after the walk passed it is caught here) and on the mount of the folder above it (a local
    ///     mount placed over a folder of the chain is refused with <see cref="PathFault.MountCrossing"/>), unless the
    ///     scope accepted reduced guarantees for a file system that is not local,
    ///     in which case the confirmation is a best effort and the result is marked as reduced.
    /// </remarks>
    /// <param name="realPath">The real path of an opened entry.</param>
    /// <param name="identity">The identity of the opened entry, fixed for its handle.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Allowed when the folder was synchronized and its entry of the final name is the held file, or when the real
    ///     path is under no root (the decision then refuses it anyway), marked
    ///     <see cref="PathDecision.ReducedGuarantees"/> when a folder of the chain is not local and reduced guarantees
    ///     were accepted; refused with
    ///     <see cref="PathFault.NetworkRefused"/> when a folder of the chain is not on a known local file system; refused
    ///     with <see cref="PathFault.MountCrossing"/> when a folder of the chain is on another local mount than the folder
    ///     above it and is not a held root; refused with <see cref="PathFault.Changed"/> otherwise.
    /// </returns>
    private PathDecision SettleAndConfirmName(string realPath, FileIdentity identity, string input)
    {
        var root = Roots.RootForRealPath(realPath);
        if (root is null)
        {
            return PathDecision.Allow(input);
        }

        // The segments between the root and the entry's name, as the real path spells them; roots are folders, so a
        // real path no deeper than its root names no entry below it and fails closed
        var parsed = PathSyntax.Parse(realPath, Roots.Rules);
        var segments = PathNormalizer.CollapseSegments(parsed.Segments, rooted: true);
        if (segments.Count <= root.RealSegments.Count)
        {
            return PathDecision.Refuse(PathFault.Changed, input);
        }

        var between = segments.Skip(root.RealSegments.Count).Take(segments.Count - root.RealSegments.Count - 1).ToList();

        // A component of the real path that cannot be sent as it is (bytes that are not valid UTF-8 are reported as an
        // unpaired surrogate) is never looked up under another spelling: the entry's name is refused
        foreach (var component in segments.Skip(root.RealSegments.Count))
        {
            var componentDecision = Evaluator.CheckName(component, input);
            if (!componentDecision.IsAllowed)
            {
                return componentDecision;
            }
        }
        var held = new List<FsHandle>();
        var reduced = false;
        try
        {
            var folder = root.Handle;
            foreach (var name in between)
            {
                var child = Primitives.OpenChild(folder, name, OpenIntent.ReadFolder);
                if (child.Status != ChildStatus.Opened)
                {
                    return PathDecision.Refuse(PathFault.Changed, input);
                }

                held.Add(child.Handle!);
                var childLocality = Primitives.GetLocality(child.Handle!);
                var locality = Evaluator.CheckLocality(childLocality, input);
                if (!locality.IsAllowed)
                {
                    return locality;
                }

                // A folder of the chain mounted over after the walk passed it is caught here too
                var mount = Evaluator.CheckMount(Crosses(folder, child.Handle!), childLocality, input);
                if (!mount.IsAllowed)
                {
                    return mount;
                }

                reduced |= locality.ReducedGuarantees;
                folder = child.Handle!;
            }

            Primitives.SynchronizeFolder(folder);
            return NameIsHeldFile(folder, segments[segments.Count - 1], identity)
                ? PathDecision.Allow(input).WithReducedGuarantees(reduced)
                : PathDecision.Refuse(PathFault.Changed, input);
        }
        finally
        {
            foreach (var handle in held)
            {
                handle.Dispose();
            }
        }
    }

    /// <summary>
    ///     Decides whether a name in a held folder is, without following a link, the entry of a given identity.
    /// </summary>
    /// <param name="folder">The held folder.</param>
    /// <param name="name">The name in the folder.</param>
    /// <param name="identity">The identity of the held entry.</param>
    /// <returns>
    ///     True when the name opens without following a link and has the identity; false when it is missing, is a
    ///     link, cannot be opened or read, or is another entry.
    /// </returns>
    private bool NameIsHeldFile(FsHandle folder, string name, FileIdentity identity)
    {
        try
        {
            var leaf = Primitives.OpenChild(folder, name, OpenIntent.Facts);
            if (leaf.Status != ChildStatus.Opened)
            {
                return false;
            }

            using var handle = leaf.Handle!;
            return Primitives.GetInfo(handle).Identity == identity;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An entry that cannot be inspected is not confirmed
            return false;
        }
    }

    /// <summary>
    ///     Walks segments one name at a time from a held root, never following a link except by walking its target.
    /// </summary>
    /// <param name="start">The root to start from.</param>
    /// <param name="relative">The segments below the root.</param>
    /// <param name="intent">What the caller will do with the final entry.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="inputTrailing">How many written segments of <paramref name="input"/> follow the last of <paramref name="relative"/>.</param>
    /// <param name="writtenTail">
    ///     How many of the last segments of <paramref name="relative"/> are written segments of <paramref name="input"/>
    ///     (every segment for a path written below its root); a link before them is not named.
    /// </param>
    /// <param name="toParent">
    ///     True to walk to the folder that holds the final name instead of opening it: the final name is looked at with
    ///     <see cref="IFileSystemPrimitives.StatChild"/>, and a link there (and in every target the walk then meets) is
    ///     resolved by the same loop, so a chain of links ends at the name that is not a link.
    /// </param>
    /// <param name="finalName">
    ///     With <paramref name="toParent"/>, the final name that is not a link (it may not exist) when the walk succeeds;
    ///     <see langword="null"/> otherwise.
    /// </param>
    /// <returns>
    ///     The final handle (with <paramref name="toParent"/>, the folder that holds <paramref name="finalName"/>, which a
    ///     root reached with no folder below it makes a reopened root handle), the root it was reached under, and whether
    ///     the final entry crossed onto another mount than
    ///     the folder it was opened from (see <see cref="Crosses"/>), or a refusal (with
    ///     <see cref="PathFault.MountCrossing"/> when a folder passed is on another local mount than its folder, with
    ///     <see cref="PathFault.NotRegularFile"/> when a walk to a parent ends with no name left, and with
    ///     <see cref="PathFault.LinkRefused"/> naming the refused link in the caller's text when it is a written
    ///     component, see <see cref="PathDecision.LinkPath"/>); an
    ///     allowed decision is marked <see cref="PathDecision.ReducedGuarantees"/> when a folder passed is not local, or a
    ///     link target landed under a root that is not local, and reduced guarantees were accepted.
    /// </returns>
    private (FsHandle? Handle, HeldRoot? Root, PathDecision Decision, bool Crossed) Walk(
        HeldRoot start,
        IReadOnlyList<string> relative,
        OpenIntent intent,
        string input,
        int inputTrailing,
        int writtenTail,
        bool toParent,
        out string? finalName)
    {
        finalName = null;
        var root = start;
        var stack = new List<FsHandle>();
        var queue = new LinkedList<string>(relative);
        var links = 0;
        var retries = 0;
        var reduced = false;

        // Until a link target is spliced in, the queue holds exactly the segments of 'relative' after the current name,
        // so a link's written text can be found; the first link met is the one a loop refusal names
        var spliced = false;
        string? firstLinkPath = null;
        try
        {
            while (queue.Count > 0)
            {
                var name = queue.First!.Value;
                queue.RemoveFirst();
                if (name.Length == 0 || name == ".")
                {
                    continue;
                }

                // '..' from a link target returns to a held handle; above the root it would leave the root
                if (name == "..")
                {
                    if (stack.Count == 0)
                    {
                        return (null, null, PathDecision.Refuse(PathFault.OutsideRoots, input), false);
                    }

                    stack[^1].Dispose();
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }

                // The name decided is the name acted on: a name that does not satisfy the native name contract (it comes
                // from a link target, which the written path never showed to the policy) is refused before it is looked up
                var nameDecision = Evaluator.CheckName(name, input);
                if (!nameDecision.IsAllowed)
                {
                    return (null, null, nameDecision, false);
                }

                // A file root's folder holds one name that can be looked at: a relative link target at that name must not
                // reach a sibling (and what the name opens must be the file, which the decision on the entry confirms)
                if (stack.Count == 0 && !root.Selects([name]))
                {
                    return (null, null, PathDecision.Refuse(PathFault.OutsideRoots, input), false);
                }

                // Open the single name relative to the folder held last, without following it
                var folder = stack.Count == 0 ? root.Handle : stack[^1];
                var last = queue.Count == 0;
                ChildResult child;
                if (toParent && last)
                {
                    // The final name of a walk to the folder of a change is looked at, never opened: whatever is not a
                    // link (a file, a folder, or nothing yet) ends the walk at its folder, which the caller owns from
                    // here; a link is resolved like any other, and its target's final name is looked at in turn
                    if (StatName(folder, name, input) is not { Kind: EntryKind.Link })
                    {
                        FsHandle parent;
                        if (stack.Count == 0)
                        {
                            parent = Primitives.ReopenDirectory(root.Handle);
                        }
                        else
                        {
                            parent = stack[^1];
                            stack.RemoveAt(stack.Count - 1);
                        }

                        finalName = name;
                        return (parent, root, PathDecision.Allow(input).WithReducedGuarantees(reduced), false);
                    }

                    child = new ChildResult(null, ChildStatus.Link);
                }
                else
                {
                    child = Primitives.OpenChild(folder, name, last ? intent : OpenIntent.ReadFolder);
                }

                switch (child.Status)
                {
                    case ChildStatus.Opened when last:
                        {
                            // The final entry's mount is decided with its locality, by the decision on the handle
                            var crossed = child.Handle!.CloseOnFailure(handle => Crosses(folder, handle));
                            return (child.Handle, root, PathDecision.Allow(input).WithReducedGuarantees(reduced), crossed);
                        }

                    case ChildStatus.Opened:
                        {
                            // Every folder passed must be on a known local file system: a mount inside a root can switch
                            // to a network or userspace file system at any folder. Then it must be on the mount of the
                            // folder it was opened from: a bind mount or another local volume mounted inside a root
                            // would show folders from outside every root
                            stack.Add(child.Handle!);
                            var childLocality = Primitives.GetLocality(child.Handle!);
                            var locality = Evaluator.CheckLocality(childLocality, input);
                            if (!locality.IsAllowed)
                            {
                                return (null, null, locality, false);
                            }

                            var mount = Evaluator.CheckMount(Crosses(folder, child.Handle!), childLocality, input);
                            if (!mount.IsAllowed)
                            {
                                return (null, null, mount, false);
                            }

                            reduced |= locality.ReducedGuarantees;
                            continue;
                        }

                    case ChildStatus.NotFound:
                    case ChildStatus.NotDirectory:
                        return (null, null, PathDecision.Refuse(PathFault.NotFound, input), false);

                    case ChildStatus.AccessDenied:
                        throw new UnauthorizedAccessException($"Access to '{input}' is denied by the operating system.");

                    default:
                        break;
                }

                // A link: refused in block mode; in within mode its target is walked from a held handle. A written link
                // is named by the caller's text through it: the names still queued, and the written names after the
                // walked segments, are the surviving segments of the input after it
                var linkPath = spliced || queue.Count >= writtenTail
                    ? null
                    : PathSyntax.PrefixThroughSegment(input, queue.Count + inputTrailing, Roots.Rules);
                if (links == 0)
                {
                    firstLinkPath = linkPath;
                }

                var linkDecision = Evaluator.CheckLink(input, linkPath);
                if (!linkDecision.IsAllowed)
                {
                    // The deny patterns come first (decision C14, G7): a link's own name that the scope denies is Denied,
                    // never LinkRefused, as for a change, whose final name is decided before its metadata is read. The
                    // check runs only when a link is about to be refused (the within and follow modes follow it, and
                    // decide the real path of what it opens)
                    var denied = Evaluator.CheckDeniedName(folder, [name], input);
                    return (null, null, denied.IsAllowed ? linkDecision : denied, false);
                }

                var target = Primitives.ReadLink(folder, name);
                if (target is null)
                {
                    // The name stopped being a link after it was classified; classify it again
                    if (++retries > MaxRetries)
                    {
                        return (null, null, PathDecision.Refuse(PathFault.Changed, input), false);
                    }

                    queue.AddFirst(name);
                    continue;
                }

                if (++links > MaxLinks)
                {
                    return (null, null, PathDecision.RefuseLink(
                        input,
                        firstLinkPath,
                        $"remove the link loop (a walk follows at most {MaxLinks} links)"), false);
                }

                var (splice, mappedRoot) = Splice(target, queue, stack, input, linkPath, ref links);
                if (!splice.IsAllowed)
                {
                    return (null, null, splice, false);
                }

                spliced = true;
                root = mappedRoot ?? root;
                reduced |= mappedRoot is not null && StartsReduced(mappedRoot);
            }

            // The walk ended on a folder reached through '.' or '..' segments of a link target, which was checked when
            // it was passed (or is the root); the folder that holds a file root is not part of its grant. A walk to the
            // folder of a change that ends with no name left (a link to '.', '..', or a root) has no entry to change
            if (toParent)
            {
                return (null, null, PathDecision.Refuse(PathFault.NotRegularFile, input), false);
            }

            if (stack.Count == 0)
            {
                return root.IsFile
                    ? (null, null, PathDecision.Refuse(PathFault.OutsideRoots, input), false)
                    : (Primitives.ReopenDirectory(root.Handle), root, PathDecision.Allow(input).WithReducedGuarantees(reduced), false);
            }

            var final = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            return (final, root, PathDecision.Allow(input).WithReducedGuarantees(reduced), false);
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
    ///     Splices a link target into the remaining segments.
    /// </summary>
    /// <remarks>
    ///     A relative target continues from the link's folder. An absolute target is walked name by name from its
    ///     file-system root by the same walk that classifies nested roots (<see cref="RootSet.Land"/>, which reads the links
    ///     on its way under the same limit), and the root it lands under is the root that holds the first folder the walk
    ///     stands in with the identity of an open root (<see cref="RootSet.RootAt"/>); the walk then continues below that
    ///     folder from the root's held handle, so the target can only select another entry under a root, whatever it
    ///     spells (a case variant, a short name, an alias of the root, a junction to a folder above it) and no text of the
    ///     target is compared with the text of a root. Network, device, drive-relative, and root-relative targets, and
    ///     absolute targets that cannot be walked by names or that land under no root, are refused: false refusals, never
    ///     escapes. A refusal of a link the caller wrote names that
    ///     link in its hint (the caller's own text through it, never the link's target), so the caller can tell which
    ///     component leads outside the roots; the decision's <see cref="PathDecision.LinkPath"/> stays reserved for
    ///     <see cref="PathFault.LinkRefused"/>, so only the message changes.
    /// </remarks>
    /// <param name="target">The link target as stored.</param>
    /// <param name="queue">The remaining segments.</param>
    /// <param name="stack">The held folder handles below the current root.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="linkPath">The caller's text through the link, or <see langword="null"/> when it cannot be named.</param>
    /// <param name="links">The links the walk has followed; the links read while walking an absolute target are added.</param>
    /// <returns>
    ///     Allowed when spliced, with the root an absolute target landed under (or <see langword="null"/> when the
    ///     walk continues under the current root); otherwise the refusal.
    /// </returns>
    private (PathDecision Decision, HeldRoot? Root) Splice(
        string target,
        LinkedList<string> queue,
        List<FsHandle> stack,
        string input,
        string? linkPath,
        ref int links)
    {
        var interpreted = InterpretTarget(target, Roots.Rules);
        if (interpreted is null)
        {
            return (RefuseLeavingRoots(input, linkPath), null);
        }

        HeldRoot? landedRoot = null;
        IEnumerable<string> segments;
        if (interpreted.Value.Absolute is { } absolute)
        {
            // Walk the target by names to the first folder that is an open root, by identity; the walk restarts from that
            // root's held handle with the names still to be walked
            if (Roots.Land(absolute, MaxLinks - links) is not { } landed)
            {
                return (RefuseLeavingRoots(input, linkPath), null);
            }

            links += landed.Links;
            foreach (var handle in stack)
            {
                handle.Dispose();
            }

            stack.Clear();
            landedRoot = landed.Root;
            segments = landed.Below;
        }
        else
        {
            segments = interpreted.Value.Relative!;
        }

        foreach (var segment in segments.Reverse())
        {
            queue.AddFirst(segment);
        }

        return (PathDecision.Allow(input), landedRoot);
    }

    /// <summary>
    ///     Builds the <see cref="PathFault.OutsideRoots"/> refusal of a link whose target is under no root.
    /// </summary>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="linkPath">The caller's text through the link, or <see langword="null"/> when it cannot be named.</param>
    /// <returns>
    ///     The refusal; its hint names the link (<see cref="LeavesRootsHint"/>) when it can be named, and is the
    ///     catalog's default fix otherwise. <see cref="PathDecision.LinkPath"/> is never set.
    /// </returns>
    private static PathDecision RefuseLeavingRoots(string input, string? linkPath) =>
        PathDecision.Refuse(PathFault.OutsideRoots, input, linkPath is null ? null : LeavesRootsHint(linkPath));

    /// <summary>
    ///     Describes a link of the caller's text that leads outside the roots, for a message.
    /// </summary>
    /// <param name="linkPath">The caller's text through the link.</param>
    /// <returns>The description, which reveals nothing of the link's target.</returns>
    internal static string LeavesRootsHint(string linkPath) =>
        $"the symbolic link or junction {PathMessages.Quote(linkPath)} leads outside the allowed roots";

    /// <summary>
    ///     Interprets a link target under the lexical rules of the primitives.
    /// </summary>
    /// <param name="target">The link target as stored.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>
    ///     The absolute target as a resolved path, or the relative target's segments; <see langword="null"/> for a
    ///     target form that is never followed.
    /// </returns>
    internal static (ResolvedPath? Absolute, IReadOnlyList<string>? Relative)? InterpretTarget(string target, PathRules rules)
    {
        if (target.Length == 0)
        {
            return null;
        }

        // Windows stores absolute targets as NT paths ('\??\C:\x'); network ('UNC\...') and volume targets are refused
        var text = target;
        var mustBeAbsolute = false;
        if (rules.IsWindows && (text.StartsWith(NtPrefix, StringComparison.Ordinal) ||
                                text.StartsWith(ExtendedPrefix, StringComparison.Ordinal)))
        {
            text = text[NtPrefix.Length..];
            if (text.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            mustBeAbsolute = true;
        }

        ParsedPath parsed;
        try
        {
            parsed = PathSyntax.Parse(text, rules);
        }
        catch (PathException)
        {
            return null;
        }

        // A component that selects an alternate data stream is never followed
        if ((parsed.Hazards & PathHazards.AlternateStream) != 0)
        {
            return null;
        }

        return parsed.Form switch
        {
            PathForm.FullyQualified or PathForm.ExtendedLength =>
                (new ResolvedPath(parsed.Root, PathNormalizer.CollapseSegments(parsed.Segments, rooted: true), rules), null),
            PathForm.Relative when !mustBeAbsolute => (null, parsed.Segments),
            _ => null,
        };
    }
}

/// <summary>
///     The folder that a change to a name is made in, open and decided on, with the name's final component.
/// </summary>
/// <param name="Folder">The open folder when allowed, owned by the caller; otherwise <see langword="null"/>.</param>
/// <param name="Name">The final name, which is not a link, in <paramref name="Folder"/>; empty when refused.</param>
/// <param name="Root">The root the folder was reached under when allowed; otherwise <see langword="null"/>.</param>
/// <param name="Decision">The decision; an allowed decision is marked reduced when a step ran with reduced guarantees.</param>
internal sealed record ParentWalk(FsHandle? Folder, string Name, HeldRoot? Root, PathDecision Decision)
{
    /// <summary>
    ///     Creates a refused result.
    /// </summary>
    /// <param name="decision">The refusal.</param>
    /// <returns>A result without a folder.</returns>
    public static ParentWalk Refused(PathDecision decision) => new(null, string.Empty, null, decision);
}

/// <summary>
///     The outcome of a walk: an open handle with its facts and real path, or a refusal.
/// </summary>
/// <param name="Handle">The open handle when allowed, owned by the caller; otherwise <see langword="null"/>.</param>
/// <param name="Decision">
///     The decision; an allowed decision of a contained walk is marked <see cref="PathDecision.ReducedGuarantees"/>
///     when any step of the walk ran with reduced guarantees.
/// </param>
/// <param name="Facts">The facts of the handle when allowed.</param>
/// <param name="RealPath">The real path of the handle when allowed and available.</param>
internal sealed record WalkResult(FsHandle? Handle, PathDecision Decision, EntryFacts? Facts, string? RealPath)
{
    /// <summary>
    ///     Creates a refused result.
    /// </summary>
    /// <param name="decision">The refusal.</param>
    /// <returns>A result without a handle.</returns>
    public static WalkResult Refused(PathDecision decision) => new(null, decision, null, null);
}
