namespace DemaConsulting.FileScope;

/// <summary>
///     Reaches, and when asked creates, the folder that holds the target of a change, and returns that folder as a
///     verified open handle with the target's final name.
/// </summary>
/// <remarks>
///     A change made by path resolves the path again at the moment of the change, so a folder replaced by a link in
///     between redirects it. Every change of the Writing subsystem is therefore made relative to the folder handle this
///     unit returns. In the contained modes the folder is reached with <see cref="PathWalker"/> from the held handle of the
///     root that contains the target, so the link mode applies to every segment and every folder is decided on its handle;
///     a missing folder is created relative to the verified handle of its parent and then reached again through the
///     walker, so a link swapped in after the creation is seen as the link it is. In the follow mode the folders are
///     opened by path, following links, as the trusted mode does everywhere. Stateless apart from its walker and
///     thread-safe while the walker's root set is open.
/// </remarks>
internal sealed class ParentWalker
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ParentWalker"/> class.
    /// </summary>
    /// <param name="walker">The walker of the scope, which also carries its roots, evaluator, and primitives.</param>
    /// <param name="durability">
    ///     What the scope's writes promise after a power loss: <see cref="Durability.Durable"/> (the default) flushes the
    ///     parent of every folder created on the way, <see cref="Durability.Relaxed"/> flushes nothing.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="walker"/> is null.</exception>
    public ParentWalker(PathWalker walker, Durability durability = Durability.Durable)
    {
        ArgumentNullException.ThrowIfNull(walker);
        Walker = walker;
        Durability = durability;
    }

    /// <summary>
    ///     Gets the walker of the scope.
    /// </summary>
    public PathWalker Walker { get; }

    /// <summary>
    ///     Gets what the scope's writes promise after a power loss or an operating-system crash, which the writer reads
    ///     too.
    /// </summary>
    public Durability Durability { get; }

    /// <summary>
    ///     Gets the scope's roots, link mode, and primitives.
    /// </summary>
    private RootSet Roots => Walker.Roots;

    /// <summary>
    ///     Gets the primitives of the scope.
    /// </summary>
    private IFileSystemPrimitives Primitives => Roots.Primitives;

    /// <summary>
    ///     Reaches the folder that holds a target path and returns it open, with the target's final name.
    /// </summary>
    /// <remarks>
    ///     In order, so that the first fault in this order is the one reported (the design's *Fault Precedence*): the
    ///     lexical decision of <see cref="PathWalker.CheckPath"/>; the gates, decided before any folder is opened (a file
    ///     root is refused with <see cref="PathFault.Denied"/>, because it is read-only: every change would be made in
    ///     the folder that holds the file; and, when <paramref name="refuseReduced"/> is set, a root that runs with
    ///     reduced guarantees is refused with <see cref="PathDecision.RefuseUnreported"/>); the final name must name an
    ///     entry below a root in the contained modes, or below a volume root in the follow mode (a root itself is refused
    ///     with <see cref="PathFault.NotRegularFile"/>, or returned as the root outcome when <paramref name="allowRoot"/>
    ///     is set); then the walk, in which the first fault wins: the folder is
    ///     opened with the folder intent and, when it is missing and
    ///     <paramref name="createMissing"/> is set, every missing folder is created relative to the verified handle of its
    ///     parent and reached again; with <see cref="Durability.Durable"/> that parent is flushed after each creation
    ///     (<see cref="IFileSystemPrimitives.FlushFolder"/>), so a durable write never loses a created folder's name in a
    ///     power loss. When <paramref name="refuseReduced"/> is set, a reach that ran with reduced guarantees
    ///     is refused with <see cref="PathDecision.RefuseUnreported"/> as soon as the reduced folder is reached, before
    ///     any folder is created inside it, so a caller whose result cannot report the reduction changes nothing. Last,
    ///     the final-name rule, before any change is made at the name and before the first folder is created: the final
    ///     name must not end with a dot or a space under Windows rules
    ///     (<see cref="PathFault.InvalidName"/>, because Windows would strip it and write another file), and must not be a
    ///     reserved device name under Windows rules (<see cref="PathFault.ReservedName"/>, because Windows would open the
    ///     device). Then the deny patterns (<see cref="AccessEvaluator.CheckDeniedName"/>) decide the final name, as the real
    ///     path of the held folder plus the name, also before any change and whether or not the name exists; for a path
    ///     with missing folders they decide the whole chain to be created plus the final name once, before the first
    ///     folder is created. A denied folder above is refused earlier, by the walk, whatever the name is.
    /// </remarks>
    /// <param name="path">The target path as the caller wrote it. Must not be null.</param>
    /// <param name="createMissing">True to create missing folders on the way.</param>
    /// <param name="refuseReduced">
    ///     True to refuse, with <see cref="PathFault.NetworkRefused"/>, a reach that ran with reduced guarantees, before
    ///     any folder is created in a folder reached with reduced guarantees.
    /// </param>
    /// <param name="allowRoot">
    ///     True to return a root spelled directly (the final name would have no segments) as an allowed result with
    ///     <see cref="ParentResult.IsRoot"/> set and no folder, without any I/O, instead of refusing it with
    ///     <see cref="PathFault.NotRegularFile"/>; the gates above still decide first.
    /// </param>
    /// <returns>
    ///     The open folder (owned by the caller) and the final name with the allowed decision, marked
    ///     <see cref="PathDecision.ReducedGuarantees"/> when any walk ran with reduced guarantees, together with the root
    ///     the folder was reached under and the target's segments below it (so the caller can open the final name with
    ///     <see cref="PathWalker.OpenChild"/> without walking again); or the refusal, with no handle left open.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a walk or a creation.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public ParentResult Reach(string path, bool createMissing, bool refuseReduced, bool allowRoot = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        var gate = Gate(path, refuseReduced);
        return gate.Refusal is { } refusal
            ? ParentResult.Refused(refusal)
            : ReachGated(gate, path, createMissing, refuseReduced, allowRoot);
    }

    /// <summary>
    ///     Decides the gates of a reach from the scope and the root, before any folder is opened: the lexical decision, the
    ///     rule that a file root is read-only, and the refusal of a root that runs with reduced guarantees for a caller
    ///     that cannot report it.
    /// </summary>
    /// <remarks>
    ///     Split from <see cref="Reach"/> so that an operation with two paths (a move) decides the gates of both before it
    ///     walks either, as the design's *Fault Precedence* asks: a gate fault of the second path is reported before a
    ///     fault of the walk of the first. The result is the input of <see cref="ReachGated"/>.
    /// </remarks>
    /// <param name="path">The target path as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True when the caller cannot report a reduction.</param>
    /// <returns>The gate: the refusal, or the resolved path with the root and the segments below it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    public ReachGate Gate(string path, bool refuseReduced)
    {
        ArgumentNullException.ThrowIfNull(path);

        // The lexical decision is the walker's, so writes refuse the same forms as reads
        var (resolved, written) = Walker.CheckPath(path);
        if (!written.IsAllowed)
        {
            return ReachGate.Refused(written);
        }

        // The segments the parent is opened from: below the root in the contained modes, below the volume root otherwise
        HeldRoot? root = null;
        IReadOnlyList<string> segments = resolved!.Segments;
        if (Roots.IsContained)
        {
            (root, segments) = Roots.RootFor(resolved)!.Value;
        }

        // The gates are decided from the scope and the root before any folder is opened. Every change is an atomic
        // replacement or an exclusive creation in the folder that holds the target, which would put other files into a
        // file root's grant: the evaluator refuses a change to a file root (Denied)
        if (root is { IsFile: true })
        {
            return ReachGate.Refused(Walker.Evaluator.CheckChange(path, resolved));
        }

        // The file-system class of the root is the other gate: a caller that cannot report a reduction refuses a root
        // that runs with reduced guarantees before anything is walked, so no fault met later hides it
        return RefusesUnreportedRoot(root, refuseReduced)
            ? ReachGate.Refused(PathDecision.RefuseUnreported(path))
            : new ReachGate(resolved, root, segments, null);
    }

    /// <summary>
    ///     Reaches the folder that holds a target path whose gates were decided by <see cref="Gate"/>, as
    ///     <see cref="Reach"/> does after its gates.
    /// </summary>
    /// <param name="gate">The allowed gate of <paramref name="path"/>.</param>
    /// <param name="path">The target path as the caller wrote it.</param>
    /// <param name="createMissing">True to create missing folders on the way.</param>
    /// <param name="refuseReduced">True to refuse a reach that ran with reduced guarantees.</param>
    /// <param name="allowRoot">True to return a root spelled directly as the root outcome (see <see cref="Reach"/>).</param>
    /// <param name="beforeCreate">
    ///     Called once with the deepest folder that exists, verified and open, and the names below it that lead to the
    ///     target (the folders still to be created, then the final name), just before the first missing folder would
    ///     be created and after every fault of the walk, the final-name rule, and the deny patterns were decided; it
    ///     returns an allowed decision to go on or a refusal, which ends the reach with nothing created. Not called when
    ///     no folder has to be created. For an operation that must decide everything before it changes anything (a move).
    /// </param>
    /// <returns>The result of <see cref="Reach"/>.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a walk or a creation.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public ParentResult ReachGated(
        ReachGate gate,
        string path,
        bool createMissing,
        bool refuseReduced,
        bool allowRoot = false,
        Func<FsHandle, IReadOnlyList<string>, PathDecision>? beforeCreate = null)
    {
        var resolved = gate.Resolved!;
        var root = gate.Root;
        var segments = gate.Segments;

        if (segments.Count == 0)
        {
            // A root spelled directly names no entry below it: refused, unless the caller asked for that outcome (a
            // folder that must exist is satisfied by a root), which opens nothing
            return allowRoot
                ? new ParentResult(null, string.Empty, PathDecision.Allow(path).WithReducedGuarantees(root is not null && Walker.StartsReduced(root)))
                {
                    Root = root,
                    IsRoot = true,
                }
                : ParentResult.Refused(PathDecision.Refuse(PathFault.NotRegularFile, path));
        }

        // The walk comes next: the first fault met on the way from the root wins, before the final-name rule, so a
        // refused folder is reported as that folder whatever the name is. Only a missing folder needs the creating walk
        var name = segments[^1];
        var parents = segments.Take(segments.Count - 1).ToList();
        var direct = OpenFolder(resolved, root, parents, path, inputTrailing: 1);
        if (direct.Decision.IsAllowed)
        {
            // A caller that cannot report a reduction refuses it before any change
            if (refuseReduced && direct.Decision.ReducedGuarantees)
            {
                direct.Handle!.Dispose();
                return ParentResult.Refused(PathDecision.RefuseUnreported(path));
            }

            // Then the final-name rule, before any change is made at the name
            var nameFault = FinalNameFault(name);
            if (nameFault != PathFault.None)
            {
                direct.Handle!.Dispose();
                return ParentResult.Refused(PathDecision.Refuse(nameFault, path));
            }

            // Then the deny patterns on the name, as the real path of the held folder plus the name (G7 step 3): before
            // anything is changed or the name's metadata is read, whether or not the name exists
            var denied = CheckDenied(direct.Handle!, [name], path);
            if (!denied.IsAllowed)
            {
                direct.Handle!.Dispose();
                return ParentResult.Refused(denied);
            }

            return new ParentResult(direct.Handle, name, direct.Decision) { Root = root, Requested = segments };
        }

        return direct.Decision.Fault == PathFault.NotFound && createMissing
            ? CreateMissing(resolved, root, parents, name, path, refuseReduced, beforeCreate)
            : ParentResult.Refused(direct.Decision);
    }

    /// <summary>
    ///     Reaches the folder and the final name that a write of a target path replaces, following the scope's link mode
    ///     when the target's name is a link.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A write replaces a name, so what a link at the target's name means is the scope's link mode (decision C13).
    ///         In order: <see cref="Reach"/>, which creates the folders of the path the caller wrote and decides on them
    ///         as for any change; in the follow mode that result is returned as it is (a link at the final name is
    ///         replaced as a name, the trusted mode's behavior), and so is the result for a final name that is not a link
    ///         or does not exist. A link at the final name, read with <see cref="IFileSystemPrimitives.StatChild"/>
    ///         relative to the verified folder and without following it, is resolved with
    ///         <see cref="PathWalker.ResolveParent"/>: the block mode refuses it (<see cref="PathFault.LinkRefused"/>,
    ///         naming it), and the within mode walks its target from held handles and returns the target's folder and
    ///         name, provided the target lies under a folder root of the scope (<see cref="PathFault.OutsideRoots"/>
    ///         otherwise, and <see cref="PathFault.Denied"/> for the file of a file root). The link stays: the caller
    ///         replaces the target's name. Folders are never created from a link's text, so <c>createMissing</c> applies
    ///         only to the folders of the written path; the final name that the walk ends at must pass the same lexical
    ///         name rules as a written one (<see cref="FinalNameFault"/>), because its text came from a link.
    ///     </para>
    ///     <para>
    ///         The folder of the link is released before the target's is returned, so the caller owns exactly one folder.
    ///         <see cref="ParentResult.Requested"/> is empty for a target reached through a link: the callers of a write
    ///         do not need it.
    ///     </para>
    /// </remarks>
    /// <param name="path">The target path as the caller wrote it. Must not be null.</param>
    /// <param name="createMissing">True to create the missing folders of the written path.</param>
    /// <param name="refuseReduced">
    ///     True to refuse, with <see cref="PathFault.NetworkRefused"/>, a reach that ran with reduced guarantees, before
    ///     any folder is created in a folder reached with reduced guarantees and before any change is made at a target.
    /// </param>
    /// <param name="allowRoot">True to return a root spelled directly as the root outcome (see <see cref="Reach"/>).</param>
    /// <returns>
    ///     The open folder (owned by the caller) and the name to replace with the allowed decision, marked
    ///     <see cref="PathDecision.ReducedGuarantees"/> when any walk ran with reduced guarantees, together with the root
    ///     the folder was reached under; or the refusal, with no handle left open.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a walk, a creation, or reading the name's metadata.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public ParentResult ReachWriteTarget(string path, bool createMissing, bool refuseReduced, bool allowRoot = false)
    {
        var parent = Reach(path, createMissing, refuseReduced, allowRoot);
        if (!parent.Decision.IsAllowed || parent.IsRoot || !Roots.IsContained)
        {
            return parent;
        }

        // Only a link at the final name is resolved: any other entry, or none, is changed where it stands
        bool isLink;
        try
        {
            isLink = Walker.StatName(parent.Folder!, parent.Name, path) is { Kind: EntryKind.Link };
        }
        catch
        {
            parent.Dispose();
            throw;
        }

        if (!isLink)
        {
            return parent;
        }

        // The link's own folder is released whatever the outcome: the caller owns only the target's
        using (parent)
        {
            // The link is decided by the mode: refused at Block, walked from held handles at Within. The walk starts from
            // the root the written path was resolved below, with the written segments (the pair the reach was made from,
            // which is also what a folder link of the path is followed from, to the root it lands under), so the final
            // link is read in the folder the written path leads to and never in one that the segments spell under another
            // root. Nothing is carried over from the reach but the decision: the target is decided by its own walk
            var target = Walker.ResolveParent(parent.Root!, parent.Requested, path);
            if (!target.Decision.IsAllowed)
            {
                return ParentResult.Refused(target.Decision);
            }

            // The target is walked like any path: a reduction that the caller cannot report, met on the way, comes
            // before the final-name rule of the target's name
            var reduced = target.Decision.ReducedGuarantees || parent.Decision.ReducedGuarantees;
            var nameFault = FinalNameFault(target.Name);
            if (!(refuseReduced && reduced) && nameFault == PathFault.None)
            {
                // The target's folder was decided on its real path by the walk; the target's name is decided on that real
                // path plus the name, so a write through a link to a denied name is refused
                var denied = CheckDenied(target.Folder!, [target.Name], path);
                if (denied.IsAllowed)
                {
                    return new ParentResult(target.Folder, target.Name, target.Decision.WithReducedGuarantees(reduced))
                    {
                        Root = target.Root,
                        ViaLink = true,
                    };
                }

                target.Folder!.Dispose();
                return ParentResult.Refused(denied);
            }

            target.Folder!.Dispose();
            return ParentResult.Refused(
                refuseReduced && reduced ? PathDecision.RefuseUnreported(path) : PathDecision.Refuse(nameFault, path));
        }
    }

    /// <summary>
    ///     Reaches a folder that is itself the target of an operation (not the parent of a final name) and returns it
    ///     open.
    /// </summary>
    /// <remarks>
    ///     For an operation on the entries of one folder, such as the stale-temporary cleanup. In order: the lexical
    ///     decision of <see cref="PathWalker.CheckPath"/>; then the folder itself is opened with the folder intent from the
    ///     held root that contains it in the contained modes (a folder root itself is allowed, because only its entries
    ///     are touched; a file root is refused with <see cref="PathFault.Denied"/>) or by path in the follow mode, so the
    ///     link mode applies to every segment exactly as for any other
    ///     operation, and nothing is created. When <paramref name="refuseReduced"/> is set, a folder reached with reduced
    ///     guarantees is refused with <see cref="PathDecision.RefuseUnreported"/> before the caller uses it.
    /// </remarks>
    /// <param name="path">The folder path as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse, with <see cref="PathFault.NetworkRefused"/>, a folder reached with reduced guarantees.</param>
    /// <returns>
    ///     The open folder (owned by the caller) with an empty <see cref="ParentResult.Name"/> and the allowed decision,
    ///     marked <see cref="PathDecision.ReducedGuarantees"/> when the walk ran with reduced guarantees, together with the
    ///     root it was reached under and its own segments below that root (so the caller can open each entry with
    ///     <see cref="PathWalker.OpenChild"/>); or the refusal (for example <see cref="PathFault.NotFound"/> for a missing
    ///     folder or a file), with no handle left open.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the walk.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public ParentResult ReachFolder(string path, bool refuseReduced)
    {
        ArgumentNullException.ThrowIfNull(path);

        // The lexical decision is the walker's, so this refuses the same forms as every other operation
        var (resolved, written) = Walker.CheckPath(path);
        if (!written.IsAllowed)
        {
            return ParentResult.Refused(written);
        }

        // The folder's segments below the root in the contained modes, below the volume root otherwise
        HeldRoot? root = null;
        IReadOnlyList<string> segments = resolved!.Segments;
        if (Roots.IsContained)
        {
            (root, segments) = Roots.RootFor(resolved)!.Value;
        }

        // The entries of a file root are never touched: nothing below it exists and its folder is not granted
        if (root is { IsFile: true })
        {
            return ParentResult.Refused(Walker.Evaluator.CheckChange(path, resolved));
        }

        // The file-system class of the root is a gate, decided before anything is walked, as for a change
        if (RefusesUnreportedRoot(root, refuseReduced))
        {
            return ParentResult.Refused(PathDecision.RefuseUnreported(path));
        }

        var opened = OpenFolder(resolved, root, segments, path, inputTrailing: 0);
        if (!opened.Decision.IsAllowed)
        {
            return ParentResult.Refused(opened.Decision);
        }

        // A caller that cannot report a reduction refuses it before it uses the folder
        if (refuseReduced && opened.Decision.ReducedGuarantees)
        {
            opened.Handle!.Dispose();
            return ParentResult.Refused(PathDecision.RefuseUnreported(path));
        }

        return new ParentResult(opened.Handle, string.Empty, opened.Decision) { Root = root, Requested = segments };
    }

    /// <summary>
    ///     Decides whether a caller that cannot report a reduction must refuse the root of a reach before walking
    ///     anything, because the root itself does not run with full guarantees.
    /// </summary>
    /// <param name="root">The held root of the reach, or <see langword="null"/> in the follow mode.</param>
    /// <param name="refuseReduced">True when the caller cannot report a reduction.</param>
    /// <returns>True when the caller cannot report it and the root runs with reduced guarantees.</returns>
    private bool RefusesUnreportedRoot(HeldRoot? root, bool refuseReduced) =>
        refuseReduced && root is not null && Walker.StartsReduced(root);

    /// <summary>
    ///     Decides whether names below a verified folder are denied by the scope's deny patterns, closing the folder when
    ///     the decision cannot be taken.
    /// </summary>
    /// <remarks>
    ///     The rule of the final name (G7 step 3): it asks <see cref="AccessEvaluator.CheckDeniedName"/>, which matches the
    ///     real path of the held folder plus the names, so the decision never rests on the caller's text. It decides
    ///     nothing in a scope without deny patterns.
    /// </remarks>
    /// <param name="folder">The verified folder that holds the first name.</param>
    /// <param name="names">The names below the folder, in order.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions; the folder is closed first.</exception>
    private PathDecision CheckDenied(FsHandle folder, IReadOnlyList<string> names, string input)
    {
        try
        {
            return Walker.Evaluator.CheckDeniedName(folder, names, input);
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Decides whether a final name of a change is refused under the scope's lexical rules.
    /// </summary>
    /// <param name="name">The final name.</param>
    /// <returns>
    ///     <see cref="PathFault.InvalidName"/> for a trailing dot or space and <see cref="PathFault.ReservedName"/> for a
    ///     reserved device name under Windows rules; <see cref="PathFault.None"/> otherwise.
    /// </returns>
    private PathFault FinalNameFault(string name)
    {
        if (!Roots.Rules.IsWindows)
        {
            return PathFault.None;
        }

        if (name[^1] is '.' or ' ')
        {
            return PathFault.InvalidName;
        }

        return PortableName.IsReserved(name) ? PathFault.ReservedName : PathFault.None;
    }

    /// <summary>
    ///     Opens, with the folder intent, the folder named by segments below the held root (contained modes) or below the
    ///     volume root of the target (follow mode).
    /// </summary>
    /// <param name="resolved">The resolved target path.</param>
    /// <param name="root">The held root in the contained modes, or <see langword="null"/> in the follow mode.</param>
    /// <param name="segments">The folder's segments below the root or the volume root.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="inputTrailing">
    ///     How many written segments of <paramref name="input"/> follow the folder (one for the parent of the final name),
    ///     so a link refused on the way is named by the caller's text through it (<see cref="PathDecision.LinkPath"/>).
    /// </param>
    /// <returns>The walk result: the open folder or the refusal.</returns>
    private WalkResult OpenFolder(ResolvedPath resolved, HeldRoot? root, IReadOnlyList<string> segments, string input, int inputTrailing) =>
        root is not null
            ? Walker.Resolve(root, segments, OpenIntent.ReadFolder, input, inputTrailing)
            : Walker.OpenFollowing(new ResolvedPath(resolved.Root, segments, resolved.Rules), OpenIntent.ReadFolder, input);

    /// <summary>
    ///     Reaches the parent folder one segment at a time, creating every missing folder relative to the verified handle
    ///     of its parent and reaching it again through the walker.
    /// </summary>
    /// <param name="resolved">The resolved target path.</param>
    /// <param name="root">The held root in the contained modes, or <see langword="null"/> in the follow mode.</param>
    /// <param name="parents">The parent folder's segments below the root or the volume root.</param>
    /// <param name="name">The target's final name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="refuseReduced">True to refuse a folder reached with reduced guarantees before creating anything in it.</param>
    /// <param name="beforeCreate">
    ///     The decision to take, with the deepest existing folder, once before the first folder would be created (see
    ///     <see cref="ReachGated"/>), or <see langword="null"/>.
    /// </param>
    /// <returns>The open parent folder and the final name, or the refusal.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a creation.</exception>
    private ParentResult CreateMissing(
        ResolvedPath resolved,
        HeldRoot? root,
        IReadOnlyList<string> parents,
        string name,
        string input,
        bool refuseReduced,
        Func<FsHandle, IReadOnlyList<string>, PathDecision>? beforeCreate)
    {
        var start = OpenFolder(resolved, root, [], input, inputTrailing: parents.Count + 1);
        if (!start.Decision.IsAllowed)
        {
            return ParentResult.Refused(start.Decision);
        }

        // Nothing is created in a folder reached with reduced guarantees when the caller cannot report it
        if (refuseReduced && start.Decision.ReducedGuarantees)
        {
            start.Handle!.Dispose();
            return ParentResult.Refused(PathDecision.RefuseUnreported(input));
        }

        var current = start.Handle;
        var reduced = start.Decision.ReducedGuarantees;
        var nameFault = FinalNameFault(name);
        var notify = beforeCreate;
        var chainChecked = false;
        try
        {
            for (var depth = 1; depth <= parents.Count; depth++)
            {
                // Reach the next folder; when it is missing, create it in the folder already verified and reach it again,
                // so whatever now has the name is decided by the walker under the link mode
                var prefix = parents.Take(depth).ToList();
                var next = OpenFolder(resolved, root, prefix, input, inputTrailing: parents.Count + 1 - depth);
                if (!next.Decision.IsAllowed && next.Decision.Fault == PathFault.NotFound)
                {
                    // The walk to here met no fault: the final-name rule comes before the first change
                    if (nameFault != PathFault.None)
                    {
                        return ParentResult.Refused(PathDecision.Refuse(nameFault, input));
                    }

                    // Then the deny patterns, once, on the whole chain still to be created plus the final name, so a denied
                    // name creates no folder at all
                    var chain = parents.Skip(depth - 1).Append(name).ToList();
                    if (!chainChecked)
                    {
                        chainChecked = true;
                        var denied = CheckDenied(current!, chain, input);
                        if (!denied.IsAllowed)
                        {
                            return ParentResult.Refused(denied);
                        }
                    }

                    // The caller's own decision, with everything else decided: nothing has been created yet
                    var proceed = notify?.Invoke(current!, chain);
                    notify = null;
                    if (proceed is { IsAllowed: false } refused)
                    {
                        return ParentResult.Refused(refused);
                    }

                    switch (Primitives.CreateFolder(current!, prefix[^1]))
                    {
                        case ChangeStatus.AccessDenied:
                            throw new UnauthorizedAccessException($"Access to '{input}' is denied by the operating system.");
                        case ChangeStatus.NotFound:
                            return ParentResult.Refused(PathDecision.Refuse(PathFault.Changed, input));
                        case ChangeStatus.Done:
                            // A durable write must not lose the new folder's name in a power loss: flush its parent
                            if (Durability == Durability.Durable)
                            {
                                Primitives.FlushFolder(current!);
                            }

                            next = OpenFolder(resolved, root, prefix, input, inputTrailing: parents.Count + 1 - depth);
                            break;
                        default:
                            next = OpenFolder(resolved, root, prefix, input, inputTrailing: parents.Count + 1 - depth);
                            break;
                    }
                }

                if (!next.Decision.IsAllowed)
                {
                    return ParentResult.Refused(next.Decision);
                }

                // Check the reached folder before it becomes the folder that the next creation is made in
                if (refuseReduced && next.Decision.ReducedGuarantees)
                {
                    next.Handle!.Dispose();
                    return ParentResult.Refused(PathDecision.RefuseUnreported(input));
                }

                reduced |= next.Decision.ReducedGuarantees;
                current!.Dispose();
                current = next.Handle;
            }

            // A reach that created nothing (the folders appeared in between) ends with the final-name rule too, and with the
            // deny patterns on the final name, unless the chain was already decided before a creation
            if (nameFault != PathFault.None)
            {
                return ParentResult.Refused(PathDecision.Refuse(nameFault, input));
            }

            if (!chainChecked)
            {
                var denied = CheckDenied(current!, [name], input);
                if (!denied.IsAllowed)
                {
                    return ParentResult.Refused(denied);
                }
            }
            // Ownership of the last folder passes to the caller
            var parent = current;
            current = null;
            return new ParentResult(parent, name, PathDecision.Allow(input).WithReducedGuarantees(reduced))
            {
                Root = root,
                Requested = [.. parents, name],
            };
        }
        finally
        {
            current?.Dispose();
        }
    }
}

/// <summary>
///     The gates of a reach, decided before any folder is opened (see <see cref="ParentWalker.Gate"/>).
/// </summary>
/// <param name="Resolved">The resolved target path when the gates allow it; otherwise <see langword="null"/>.</param>
/// <param name="Root">The held root the target lies under in the contained modes, or <see langword="null"/> in the follow mode.</param>
/// <param name="Segments">The target's segments below the root (contained modes) or the volume root (follow mode).</param>
/// <param name="Refusal">The refusal of a gate, or <see langword="null"/> when every gate allows the reach.</param>
internal sealed record ReachGate(ResolvedPath? Resolved, HeldRoot? Root, IReadOnlyList<string> Segments, PathDecision? Refusal)
{
    /// <summary>
    ///     Creates a refused gate.
    /// </summary>
    /// <param name="decision">The refusal.</param>
    /// <returns>A gate without a path.</returns>
    public static ReachGate Refused(PathDecision decision) => new(null, null, [], decision);
}

/// <summary>
///     The folder that holds the target of a change, open and verified, with the target's final name.
/// </summary>
/// <param name="Folder">The open folder when allowed, owned by the caller; otherwise <see langword="null"/>.</param>
/// <param name="Name">The target's final name in the folder; empty when refused.</param>
/// <param name="Decision">
///     The decision; an allowed decision is marked <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder
///     ran with reduced guarantees.
/// </param>
internal sealed record ParentResult(FsHandle? Folder, string Name, PathDecision Decision) : IDisposable
{
    /// <summary>
    ///     Creates a refused result.
    /// </summary>
    /// <param name="decision">The refusal.</param>
    /// <returns>A result without a folder.</returns>
    public static ParentResult Refused(PathDecision decision) => new(null, string.Empty, decision);

    /// <summary>
    ///     Gets the held root the folder was reached under in the contained modes, or <see langword="null"/> in the follow
    ///     mode and when refused.
    /// </summary>
    public HeldRoot? Root { get; init; }

    /// <summary>
    ///     Gets a value indicating whether the path named a root itself, which a reach asked to allow it returns without a
    ///     folder (<see cref="Folder"/> is <see langword="null"/>, <see cref="Name"/> is empty); false otherwise.
    /// </summary>
    public bool IsRoot { get; init; }

    /// <summary>
    ///     Gets a value indicating whether the folder and name are the target of a link at the written final name, which
    ///     <see cref="ParentWalker.ReachWriteTarget"/> resolved in the within mode (the link stays; the name is the
    ///     target's); false otherwise.
    /// </summary>
    public bool ViaLink { get; init; }

    /// <summary>
    ///     Gets the target's segments, ending with <see cref="Name"/>, below <see cref="Root"/> in the contained modes or
    ///     below the volume root in the follow mode (from <see cref="ParentWalker.ReachFolder"/>, the reached folder's own
    ///     segments, as its name is empty); empty when refused.
    /// </summary>
    /// <remarks>
    ///     A caller that opens the final name relative to <see cref="Folder"/> passes them to
    ///     <see cref="PathWalker.OpenChild"/>, which decides on the opened entry as a walk to it would (in the block mode
    ///     its real path must spell them).
    /// </remarks>
    public IReadOnlyList<string> Requested { get; init; } = [];

    /// <summary>
    ///     Closes the folder handle, if any.
    /// </summary>
    public void Dispose() => Folder?.Dispose();
}
