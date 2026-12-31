namespace DemaConsulting.FileScope;

/// <summary>
///     The single place where FileScope decides whether a written path, a met link, or an opened entry is allowed.
/// </summary>
/// <remarks>
///     Keeping every decision here means that walks and later operations never compare paths against roots
///     themselves, so the rules are reviewed and tested in one unit. Decisions are made twice in the contained modes:
///     once on the written path before any I/O, and again on the facts of the open handle, which is what makes reads
///     safe against links created or swapped after the first check. Every fact of the second decision is observed on
///     the open handle and the facts are read again after the real path, so nothing that can change between the open
///     and the decision is trusted unconfirmed; whatever cannot be confirmed is refused. The read-only rule refuses
///     every change of a read-only scope. Name-level policy (which names a tool may touch) is not decided here: it
///     belongs to the consumer of the library. Immutable and thread-safe.
/// </remarks>
internal sealed class AccessEvaluator
{
    /// <summary>The hint of the refusal of a change through a file root.</summary>
    private const string FileRootReadOnlyHint = "a file root is read-only; add a folder root to write";

    /// <summary>The hint of the refusal of an entry that is not the file a file root was created with.</summary>
    private const string FileRootOtherFileHint =
        "a file root grants only the file it was created with, and this is another file (the file was replaced, or its name differs only by case); add a folder root to read other files";

    /// <summary>The hint of the refusal of a link at the name of an operation that acts on the name itself.</summary>
    private const string LinkNameOperationHint =
        "the block mode never touches a link, not even to remove it; use the within or follow link mode to act on the link's name";

    /// <summary>The hint of the refusal of a change to the file of a file root.</summary>
    private const string FileRootLeafHint =
        "the file of a file root is read-only and is never moved, replaced, or deleted; add a folder root to change files";

    /// <summary>The hint of the refusal of a change to a root, or to a folder that holds a root.</summary>
    private const string RootEntryHint = "a root, and a folder that holds a root, is never moved, replaced, or deleted";

    /// <summary>
    ///     Initializes a new instance of the <see cref="AccessEvaluator"/> class.
    /// </summary>
    /// <param name="roots">The scope's roots and link mode.</param>
    /// <param name="allowHardLinks">True to allow files with more than one hard link in the contained modes.</param>
    /// <param name="readOnly">True when the scope allows only reading, so every change is refused.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="roots"/> is null.</exception>
    public AccessEvaluator(RootSet roots, bool allowHardLinks = false, bool readOnly = false)
    {
        ArgumentNullException.ThrowIfNull(roots);
        Roots = roots;
        AllowHardLinks = allowHardLinks;
        ReadOnly = readOnly;
    }

    /// <summary>
    ///     Gets the scope's roots and link mode.
    /// </summary>
    public RootSet Roots { get; }

    /// <summary>
    ///     Gets a value indicating whether files with more than one hard link are allowed in the contained modes.
    /// </summary>
    public bool AllowHardLinks { get; }

    /// <summary>
    ///     Gets a value indicating whether the scope allows only reading.
    /// </summary>
    public bool ReadOnly { get; }

    /// <summary>
    ///     Decides whether the scope's access rules allow a change (a write, a creation, or a deletion).
    /// </summary>
    /// <remarks>
    ///     Agent hosts grant some folders for reading only; a read-only scope refuses every change before any I/O, in
    ///     every link mode, with <see cref="PathFault.Denied"/>, an access refusal.
    /// </remarks>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>Refused with <see cref="PathFault.Denied"/> for a read-only scope; allowed otherwise.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckChange(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ReadOnly ? PathDecision.Refuse(PathFault.Denied, input, "use a scope that allows writing") : PathDecision.Allow(input);
    }

    /// <summary>
    ///     Decides whether the scope's access rules allow a change to a resolved path, including the rule that a file root
    ///     is read-only.
    /// </summary>
    /// <remarks>
    ///     Every change this library makes is an atomic replacement through a temporary sibling or an exclusive creation
    ///     in the folder that holds the target, which would put other files into the grant of a file root. A path that
    ///     is under a file root and no folder root is therefore refused with <see cref="PathFault.Denied"/> in every
    ///     contained mode: a capability limit, never a relaxation. A path under a folder root, and every path in the
    ///     follow mode, is decided by <see cref="CheckChange(string)"/>.
    /// </remarks>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="resolved">The path resolved against the base folder, or <see langword="null"/> when not resolvable.</param>
    /// <returns>Refused with <see cref="PathFault.Denied"/> for a read-only scope or a file root; allowed otherwise.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckChange(string input, ResolvedPath? resolved) =>
        CheckChangeUnder(input, resolved is not null && Roots.IsContained ? Roots.RootFor(resolved)?.Root : null);

    /// <summary>
    ///     Decides whether the scope's access rules allow a change to a target in a folder reached under a root,
    ///     including the rule that a file root is read-only.
    /// </summary>
    /// <remarks>
    ///     The decision of <see cref="CheckChange(string, ResolvedPath?)"/> for a target whose root is already known,
    ///     which a target reached through a link is: the root the link's target was reached under, not the root of the
    ///     written path, so a link inside a folder root whose target is the file of a file root is
    ///     <see cref="PathFault.Denied"/> and never written.
    /// </remarks>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="root">The root the target was reached under, or <see langword="null"/> in the follow mode.</param>
    /// <returns>Refused with <see cref="PathFault.Denied"/> for a read-only scope or a file root; allowed otherwise.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckChangeUnder(string input, HeldRoot? root)
    {
        var decision = CheckChange(input);
        return decision.IsAllowed && root is { IsFile: true }
            ? PathDecision.Refuse(PathFault.Denied, input, FileRootReadOnlyHint)
            : decision;
    }

    /// <summary>
    ///     Decides whether the entry that a name to be replaced holds may be replaced, from the name's metadata.
    /// </summary>
    /// <remarks>
    ///     A write replaces the name, never the file in place. A hard-linked file, which can be a file outside every
    ///     root, is refused with <see cref="PathFault.HardLinkRefused"/> in the contained modes unless hard links are
    ///     allowed, as a read of it is: the write would read the metadata of that file (the permissions it keeps) and
    ///     silently break its share. With hard links allowed the name is replaced and the other names keep the old
    ///     content. This is a policy decision, not a boundary: a hard link added after it only gets its name replaced,
    ///     in a folder already verified. A link at the name is decided before, when the target is reached
    ///     (<see cref="PathWalker.ResolveParent"/>); one that is there now appeared after that and is refused as
    ///     <see cref="PathFault.Changed"/>, as every change between a decision and its use is. A folder or other entry
    ///     is the caller's refusal (<see cref="PathFault.NotRegularFile"/>), not decided here. The follow mode makes no
    ///     such decision.
    /// </remarks>
    /// <param name="existing">The metadata of the name without following a link, or <see langword="null"/> for a new name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.HardLinkRefused"/> or <see cref="PathFault.Changed"/> as above; allowed
    ///     otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckWriteName(ChildMetadata? existing, string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!Roots.IsContained || existing is null)
        {
            return PathDecision.Allow(input);
        }

        return existing.Kind switch
        {
            EntryKind.Link => PathDecision.Refuse(PathFault.Changed, input),
            EntryKind.File when existing.LinkCount > 1 && !AllowHardLinks => PathDecision.Refuse(PathFault.HardLinkRefused, input),
            _ => PathDecision.Allow(input),
        };
    }

    /// <summary>
    ///     Decides whether an operation that acts on a name itself, never on what a link at the name points at, may act
    ///     on the entry that the name holds, from the name's metadata.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The name rules of decision C14 (G1 and G2), shared by every such operation so that one place decides them
    ///         (<see cref="OutputWriter.Delete"/> and, for a link at the top name, the tree deletion, decision C18). A
    ///         name operation removes or replaces the name and never follows
    ///         a link at it, so a link is decided by the link mode as a name and not by where it points: the block mode
    ///         refuses it with <see cref="PathFault.LinkRefused"/>, naming the link in the caller's text (the block mode
    ///         never touches a link), and the within and follow modes allow it, the name alone being acted on. A
    ///         hard-linked file is refused with <see cref="PathFault.HardLinkRefused"/> in the contained modes unless
    ///         hard links are allowed, as a read of it is, because the other names of that file may lie outside every
    ///         root; with hard links allowed only that name is acted on and the other names keep the content. The follow
    ///         mode makes no hard-link decision.
    ///     </para>
    ///     <para>
    ///         A folder, a special file, and a missing name are not decided here: they are the operation's own refusals
    ///         (<see cref="PathFault.NotRegularFile"/>, <see cref="PathFault.NotFound"/>), which come first in the
    ///         fault order (decision C14, G7). This is a policy decision, not a boundary: a name that becomes a link or
    ///         gains a hard link after the decision is acted on as a name in a folder already verified, the window of
    ///         threat model R23.
    ///     </para>
    /// </remarks>
    /// <param name="existing">The metadata of the name without following a link, or <see langword="null"/> for a missing name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.LinkRefused"/> for a link at the name in the block mode, or with
    ///     <see cref="PathFault.HardLinkRefused"/> for a hard-linked file the scope does not allow; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckNameEntry(ChildMetadata? existing, string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (existing is null)
        {
            return PathDecision.Allow(input);
        }

        if (existing.Kind == EntryKind.Link && Roots.Mode == LinkMode.Block)
        {
            return PathDecision.RefuseLink(input, input, LinkNameOperationHint);
        }

        if (Roots.IsContained && existing.Kind == EntryKind.File && existing.LinkCount > 1 && !AllowHardLinks)
        {
            return PathDecision.Refuse(PathFault.HardLinkRefused, input);
        }

        return PathDecision.Allow(input);
    }

    /// <summary>
    ///     Gets a value indicating whether the scope never touches a link, so a tree that holds one is not deleted
    ///     (decision C18): the block mode.
    /// </summary>
    public bool RefusesLinkInTree => Roots.Mode == LinkMode.Block;

    /// <summary>
    ///     Decides whether a tree may be deleted when it holds a link below its top name, from the first link found.
    /// </summary>
    /// <remarks>
    ///     The tree deletion's own rule of decision C18, the counterpart of <see cref="CheckNameEntry"/> for a link that is
    ///     not at the written name but inside the tree: the block mode never touches a link, not even to remove it, so a
    ///     tree that holds a link anywhere below its top name is refused with <see cref="PathFault.LinkRefused"/> and
    ///     nothing is removed; the within and follow modes allow it, the tree deletion removing the link as a name and
    ///     never following it. The hint names the link by its path below the top name (a name the file system listed in
    ///     a tree, never a link's target); <see cref="PathDecision.LinkPath"/> stays
    ///     <see langword="null"/> because the link is not a component of the path the caller wrote.
    /// </remarks>
    /// <param name="input">The path of the tree as the caller wrote it.</param>
    /// <param name="relative">The path of the link below the top name, with <c>/</c> as the separator.</param>
    /// <returns>Refused with <see cref="PathFault.LinkRefused"/> in the block mode; allowed otherwise.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public PathDecision CheckLinkInTree(string input, string relative)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(relative);
        return RefusesLinkInTree
            ? PathDecision.RefuseLink(input, linkPath: null, LinkInTreeHint(relative))
            : PathDecision.Allow(input);
    }

    /// <summary>
    ///     Builds the hint of the refusal of a tree that holds a link.
    /// </summary>
    /// <param name="relative">The path of the link below the top name.</param>
    /// <returns>The hint.</returns>
    private static string LinkInTreeHint(string relative) =>
        $"the tree holds the symbolic link or junction {PathMessages.Quote(relative)}, and the block mode never touches a link, not even to remove it; remove the link by other means, or use the within or follow link mode, which remove it as a name";

    /// <summary>
    ///     Decides whether an entry may be deleted, replaced, or moved, by identity: no operation of a scope ever destroys
    ///     or moves a root (decision C16).
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The single place of the owner rule that a root is never changed: a folder root, the file of a file root, and
    ///         a folder that holds a root (a nested folder root anywhere below it, or the folder that holds the file of a
    ///         file root). The decision is made by file identity read from the entry's metadata and, for a folder that
    ///         holds a root, from the folders each root's held handle stands in now (<see cref="RootSet.IsRoot"/>,
    ///         <see cref="RootSet.IsFileRootLeaf"/>, <see cref="RootSet.HoldsRoot"/>), never by path text, so every
    ///         spelling, alias, link, case or short-name variant, and hard link of the file of a file root is found. The
    ///         faults are those a move already uses (decision C15): <see cref="PathFault.Denied"/> for the file of a file
    ///         root, which is read-only, and <see cref="PathFault.NotRegularFile"/> for a root or a folder that holds one.
    ///         A place that cannot be traced is treated as holding a root (fail closed), as for a move.
    ///     </para>
    ///     <para>
    ///         Every caller asks it before it changes anything: <see cref="OutputWriter.Delete"/>,
    ///         <see cref="OutputWriter.DeleteIf"/>, the replacing writes, the move, the tree deletion, and the
    ///         stale-temporary cleanup. The follow mode holds no roots, so nothing is refused there.
    ///     </para>
    /// </remarks>
    /// <param name="entry">The metadata of the entry, or <see langword="null"/> when the name is free or missing.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="holdsRoot">
    ///     True to also refuse a folder that holds a root somewhere below it: the entry that is removed or moved as a
    ///     whole (the source of a move, the top entry of a tree deletion). False for an entry that is only replaced or
    ///     named (a destination, a written name, a deleted file).
    /// </param>
    /// <returns>
    ///     Refused with <see cref="PathFault.Denied"/> for the file of a file root, or with
    ///     <see cref="PathFault.NotRegularFile"/> for a root or a folder that holds one; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckRootEntry(ChildMetadata? entry, string input, bool holdsRoot)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (entry is null)
        {
            return PathDecision.Allow(input);
        }

        if (Roots.IsFileRootLeaf(entry.Identity))
        {
            return PathDecision.Refuse(PathFault.Denied, input, FileRootLeafHint);
        }

        if (entry.Kind == EntryKind.Folder && (Roots.IsRoot(entry.Identity) || (holdsRoot && Roots.HoldsRoot(entry.Identity))))
        {
            return PathDecision.Refuse(PathFault.NotRegularFile, input, RootEntryHint);
        }

        return PathDecision.Allow(input);
    }

    /// <summary>
    ///     Checks one name component against the native name contract, as the policy decides on it.
    /// </summary>
    /// <remarks>
    ///     The refusal is the contract's fault: <see cref="PathFault.InvalidName"/>, or <see cref="PathFault.TooLong"/>
    ///     for the length rule. That includes a name that has no normalized form (on Linux and macOS an unpaired
    ///     surrogate, which is also how bytes that are not valid UTF-8 are listed): it is refused, never sent to the
    ///     operating system and never matched as written. The name is checked as an existing one
    ///     (<see cref="NameUse.Existing"/>); a name that a change creates is also checked as a proposed one where the
    ///     reach decides on it (<c>ParentWalker</c>), so no create or rename primitive refuses a name the policy allowed.
    /// </remarks>
    /// <param name="name">The component. Must not be null.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>An allowed decision when the name satisfies the contract; otherwise the refusal.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> or <paramref name="input"/> is null.</exception>
    public PathDecision CheckName(string name, string input)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(input);

        var fault = NativeComponent.Check(name, Roots.Rules, NameUse.Existing);
        return fault == PathFault.None ? PathDecision.Allow(input) : PathDecision.Refuse(fault, input);
    }

    /// <summary>
    ///     Checks the name components of a written path against the native name contract.
    /// </summary>
    /// <remarks>
    ///     '.' and '..' components are not names (the walk resolves them lexically or by identity and never sends them
    ///     to the operating system), so they are skipped; every other component is an existing-name candidate of the
    ///     root rules (see <see cref="CheckName"/>).
    /// </remarks>
    /// <param name="segments">The segments of the parsed path.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>An allowed decision, or the refusal of the first component that violates the contract.</returns>
    private PathDecision CheckComponents(IReadOnlyList<string> segments, string input)
    {
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                continue;
            }

            var decision = CheckName(segment, input);
            if (!decision.IsAllowed)
            {
                return decision;
            }
        }

        return PathDecision.Allow(input);
    }

    /// <summary>
    ///     Decides on a written path before any I/O.
    /// </summary>
    /// <remarks>
    ///     In order: forms refused in every mode (device namespace, drive-relative, root-relative, alternate streams);
    ///     in every mode, a component that does not satisfy the native name contract (<see cref="NativeComponent"/>:
    ///     <see cref="PathFault.InvalidName"/>, or <see cref="PathFault.TooLong"/> for the length rule);
    ///     in the contained modes, short names, trailing dots or spaces, and network paths not under a root that was
    ///     accepted with reduced guarantees (a root that is not local); and in the contained modes, a resolved path that
    ///     is not under any root.
    /// </remarks>
    /// <param name="path">The written path, parsed.</param>
    /// <param name="resolved">The path resolved against the base folder, or <see langword="null"/> when not resolvable.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="input"/> is null.</exception>
    public PathDecision CheckWritten(ParsedPath path, ResolvedPath? resolved, string input)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(input);

        // Forms that resolve against hidden state or bypass normal path handling are refused in every mode
        var formFault = PathNormalizer.FaultOf(path.Form);
        if (formFault != PathFault.None)
        {
            return PathDecision.Refuse(formFault, input);
        }

        if ((path.Hazards & PathHazards.AlternateStream) != 0)
        {
            return PathDecision.Refuse(PathFault.AlternateStream, input);
        }

        // Every component satisfies the native name contract before any policy decision uses it, in every link mode: a
        // name that the operating system would truncate, cut at a NUL, or read as another name (the name decided is not
        // the name acted on) is refused here
        var nameDecision = CheckComponents(path.Segments, input);
        if (!nameDecision.IsAllowed)
        {
            return nameDecision;
        }

        if (!Roots.IsContained)
        {
            return PathDecision.Allow(input);
        }

        // Name hazards reach content under a different spelling than the one checked
        if ((path.Hazards & PathHazards.ShortName) != 0)
        {
            return PathDecision.Refuse(PathFault.ShortName, input);
        }

        if ((path.Hazards & PathHazards.TrailingDotOrSpace) != 0)
        {
            return PathDecision.Refuse(PathFault.InvalidName, input);
        }

        // The resolved path must be under a root; a network path only under a root accepted with reduced guarantees
        var match = resolved is null ? null : Roots.RootFor(resolved);
        if (path.Form == PathForm.Network && match is not { Root.IsLocal: false })
        {
            return PathDecision.Refuse(PathFault.NetworkRefused, input);
        }

        return match is null ? PathDecision.Refuse(PathFault.OutsideRoots, input) : PathDecision.Allow(input);
    }

    /// <summary>
    ///     Decides whether a folder or entry may be used in a contained walk given the locality of its file system.
    /// </summary>
    /// <remarks>
    ///     The hard-link refusal, the removed-name refusal, and the settled name confirmation rely on the local kernel
    ///     serializing name changes under the folder lock and reporting identities and link counts itself. Another
    ///     client of a network file system changes names without that lock, and a userspace or unrecognized file system
    ///     reports whatever it likes, so in the contained modes every handle the walk opens must be on a positively
    ///     identified local file system, unless the scope accepted reduced guarantees. This is the single decision point
    ///     for file-system locality; the walker calls it for every folder it opens and for the opened entry. With the
    ///     opt-in a file system that is not local is allowed, but the decision is marked
    ///     <see cref="PathDecision.ReducedGuarantees"/>, so the operation that used it reports the reduction instead of
    ///     silently relying on guarantees that do not hold (threat model residual risk R15).
    /// </remarks>
    /// <param name="locality">The locality of the handle's file system.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.NetworkRefused"/> in the contained modes when the file system is not local
    ///     and reduced guarantees were not accepted; allowed and marked as reduced in the contained modes when it is not
    ///     local and reduced guarantees were accepted; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckLocality(FileSystemLocality locality, string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!Roots.IsContained || locality == FileSystemLocality.Local)
        {
            return PathDecision.Allow(input);
        }

        return Roots.AcceptsReducedGuarantees
            ? PathDecision.Allow(input).WithReducedGuarantees(true)
            : PathDecision.Refuse(PathFault.NetworkRefused, input);
    }

    /// <summary>
    ///     Decides whether an entry opened in a contained walk may be on another mount than the folder it was opened
    ///     from, given the locality of its file system.
    /// </summary>
    /// <remarks>
    ///     A bind mount or another volume mounted inside a root shows files from outside every root under a name
    ///     inside it, and the real path of such a file is reported inside the root, so neither the walk nor the
    ///     real-path check would notice. In the contained modes every opened entry must therefore be on the mount of the
    ///     folder it was opened from (by induction, the mount of the held root the walk started from), unless the crossed
    ///     folder is itself a held root (the walker decides that and does not report the crossing). This decision comes
    ///     after <see cref="CheckLocality"/>: a crossing onto a file system that is not known to be local is decided by
    ///     locality (refused with <see cref="PathFault.NetworkRefused"/>, or allowed and marked reduced with the
    ///     opt-in), and a crossing onto a known local file system is refused with <see cref="PathFault.MountCrossing"/>
    ///     even when reduced guarantees were accepted, because accepting weaker race guarantees never accepts less
    ///     containment. The follow mode trusts mounts as it trusts links.
    /// </remarks>
    /// <param name="crossed">True when the entry is on another mount than its folder and is not a held root.</param>
    /// <param name="locality">The locality of the entry's file system.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.MountCrossing"/> in the contained modes when the entry crossed onto a known
    ///     local file system; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckMount(bool crossed, FileSystemLocality locality, string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Roots.IsContained && crossed && locality == FileSystemLocality.Local
            ? PathDecision.Refuse(PathFault.MountCrossing, input)
            : PathDecision.Allow(input);
    }

    /// <summary>
    ///     Decides on a listing whose entries the primitives classified, given whether classifying an entry reached a file
    ///     system other than the listed folder's.
    /// </summary>
    /// <remarks>
    ///     A folder that does not record the types of its entries (<c>DT_UNKNOWN</c>) makes the primitives classify each
    ///     entry from the metadata of its name, which for a mount point is the metadata of the mounted root: the listing
    ///     then reached a file system that no locality decision classified. Such an entry is never trusted as local; the
    ///     listing is decided through <see cref="CheckLocality"/> as on a file system of unknown locality, so the single
    ///     decision point for locality also decides listings.
    /// </remarks>
    /// <param name="crossesFileSystem">True when classifying an entry reached another file system than the folder's.</param>
    /// <param name="input">The folder path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.NetworkRefused"/> in the contained modes when an entry crossed and reduced
    ///     guarantees were not accepted; allowed and marked reduced when they were; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public PathDecision CheckListing(bool crossesFileSystem, string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return crossesFileSystem ? CheckLocality(FileSystemLocality.Unknown, input) : PathDecision.Allow(input);
    }

    /// <summary>
    ///     Decides on a link met during a walk.
    /// </summary>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="linkPath">
    ///     The caller's text through the link component (a prefix of <paramref name="input"/>, see
    ///     <see cref="PathDecision.LinkPath"/>), or <see langword="null"/> when the link cannot be named in it.
    /// </param>
    /// <returns>
    ///     Refused with <see cref="PathFault.LinkRefused"/> in block mode, naming <paramref name="linkPath"/> in the
    ///     decision and its message; allowed otherwise.
    /// </returns>
    public PathDecision CheckLink(string input, string? linkPath) =>
        Roots.Mode == LinkMode.Block ? PathDecision.RefuseLink(input, linkPath) : PathDecision.Allow(input);

    /// <summary>
    ///     Decides whether two observations of the facts of one open handle, taken before and after its real path was
    ///     read, describe the same entry.
    /// </summary>
    /// <remarks>
    ///     The link count of a file can change at any time, through any of its names, and the real path is read
    ///     between the two observations. Requiring the kind, identity, link count, and change stamp to be unchanged
    ///     means the real path was read while the facts the decision uses held: an equal change stamp means no link
    ///     was added or removed in between, even one added and removed again, which closes the toggle on platforms
    ///     without a permanent removed-name signal. A metadata or content change in that short interval (for example
    ///     a concurrent write) is refused too, which the caller may retry. The follow mode trusts links and does not
    ///     verify the opened entry, so it allows any change.
    /// </remarks>
    /// <param name="first">The facts read before the real path.</param>
    /// <param name="second">The facts read after the real path, from the same handle.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.Changed"/> in the contained modes when the kind, identity, link count, or
    ///     change stamp differ; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public PathDecision CheckUnchanged(EntryFacts first, EntryFacts second, string input)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(input);

        var unchanged = first.Kind == second.Kind && first.Identity == second.Identity &&
                        first.LinkCount == second.LinkCount && first.ChangeStamp == second.ChangeStamp;
        return !Roots.IsContained || unchanged ? PathDecision.Allow(input) : PathDecision.Refuse(PathFault.Changed, input);
    }

    /// <summary>
    ///     Decides whether a decision on an opened entry relies on its link count of one to exclude names outside the
    ///     roots, so the observation of that count must be settled against removals in progress before it is trusted.
    /// </summary>
    /// <remarks>
    ///     A regular file read, rewritten, queried for its facts (metadata and existence), or inspected for a conditional
    ///     deletion in a contained mode is
    ///     refused when it has more than one link, unless hard links are allowed; when it reports exactly one, the
    ///     decision assumes that one link is the name the walk opened. A removal of that name that is still in progress
    ///     breaks the assumption (see <see cref="IFileSystemPrimitives.SynchronizeFolder"/>).
    /// </remarks>
    /// <param name="facts">The facts of the open handle.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <returns>True when the decision relies on the link count of one.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="facts"/> is null.</exception>
    public bool ReliesOnSingleLink(EntryFacts facts, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return Roots.IsContained && !AllowHardLinks && facts.Kind == EntryKind.File && facts.LinkCount == 1 &&
               RefusesHardLinksFor(intent);
    }

    /// <summary>
    ///     Decides on the facts of an opened entry.
    /// </summary>
    /// <remarks>
    ///     In order: the entry's kind must match the intent, and an entry reached through a file root must be a regular
    ///     file (<see cref="PathFault.NotRegularFile"/>: a folder that replaced the file after the scope was created is
    ///     never opened through it); in the contained modes, the entry must be on a known local
    ///     file system unless reduced guarantees were accepted (see <see cref="CheckLocality"/>); the name the handle was
    ///     opened by must still exist (not removed, at least one link) and the real path must be known, or the entry is
    ///     refused as changed, because containment can no longer be verified; the real path (when unambiguous) must be
    ///     under a root; a file with more than one hard link is refused for reading, for rewriting, for a query of its
    ///     facts (metadata and existence), and for a conditional deletion unless allowed; and in block mode the real path must spell the requested
    ///     segments (other than case), or the entry is refused. The refusal names the cause: a first differing
    ///     requested segment of the short (8.3) name shape, written by the caller, is an alias and is refused with
    ///     <see cref="PathFault.ShortName"/>; every other mismatch (a different name, or a different number of
    ///     segments) means the entry or a folder above it was renamed or exchanged after the walk opened it and is
    ///     refused with <see cref="PathFault.Changed"/>. A requested name that is literally short-name-shaped and was
    ///     renamed is still reported as <see cref="PathFault.ShortName"/> (both are refusals; no mismatch is
    ///     allowed). On macOS the real path of a hard-linked file may name any of its
    ///     links, so for such a file the containment check is walk-only: the handle walk is the guarantee. The
    ///     exception applies to hard-linked files only: folders are never hard-linked on the file systems accepted as
    ///     local (a folder's link count counts its entries or subfolders, never other names; HFS+, which supports folder
    ///     hard links, is not accepted as local), so the real path of a folder is always checked. Every fact
    ///     decided on must come from the open handle (see <see cref="CheckUnchanged"/>), never from a path.
    /// </remarks>
    /// <param name="facts">The facts of the open handle.</param>
    /// <param name="realPath">
    ///     The real path of the open handle, or <see langword="null"/> when unavailable (refused as changed in the
    ///     contained modes).
    /// </param>
    /// <param name="walkRoot">The root the walk started from, or <see langword="null"/> in the follow mode.</param>
    /// <param name="requested">The requested segments below <paramref name="walkRoot"/>, or <see langword="null"/>.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="requestedFromListing">
    ///     True when the requested segments are names read from a folder listing (a recursive walk), so none was written
    ///     by the caller and none can be an alias: a spelling mismatch is then always a rename. False (the default) when
    ///     the caller wrote them.
    /// </param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="facts"/> or <paramref name="input"/> is null.</exception>
    public PathDecision CheckOpened(
        EntryFacts facts,
        string? realPath,
        HeldRoot? walkRoot,
        IReadOnlyList<string>? requested,
        OpenIntent intent,
        string input,
        bool requestedFromListing = false)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(input);

        // The kind must match what the caller will do: reading a device or pipe can block a tool forever
        var kindFault = KindFault(facts.Kind, intent);
        if (kindFault != PathFault.None)
        {
            return PathDecision.Refuse(kindFault, input);
        }

        // A file root has one name that is looked at, and what the root yields is a regular file: a folder (or any other
        // entry) that now has the name would put its entries into the grant, which a folder root that contains only the
        // file never held
        if (walkRoot is { IsFile: true } && facts.Kind != EntryKind.File)
        {
            return PathDecision.Refuse(PathFault.NotRegularFile, input);
        }

        // A file root grants the file it was created with, which only its identity can say: the name selects the entry
        // that is looked at (and a name that differs from the file's is refused before any I/O, as a sibling is), but a
        // different file that has the name now (the file replaced, or another file whose name differs only by case on a
        // file system that tells them apart) is outside the roots, whatever the platform's rule for names says
        if (walkRoot is { IsFile: true } && facts.Identity != walkRoot.LeafIdentity)
        {
            return PathDecision.Refuse(PathFault.OutsideRoots, input, FileRootOtherFileHint);
        }

        if (!Roots.IsContained)
        {
            return PathDecision.Allow(input);
        }

        // The other checks rely on the local kernel's locking and reports: a file system not known to be local is
        // refused first, so it is never reported as changed or as a hard link instead
        var locality = CheckLocality(facts.Locality, input);
        if (!locality.IsAllowed)
        {
            return locality;
        }

        // A removed name cannot prove the entry was reached inside a root (a hard link to an outside file whose inside
        // name was removed after the open reports one link), and without a real path containment cannot be verified
        if (facts.NameRemoved || facts.LinkCount < 1 || realPath is null)
        {
            return PathDecision.Refuse(PathFault.Changed, input);
        }

        // The real path is checked only when it names this entry unambiguously. Folders cannot be hard-linked on the
        // file systems accepted as local (Linux refuses link(2) on folders on every file system; NTFS, ReFS, and APFS
        // do not support it; a folder's link count counts its subfolders or entries), and HFS+, which does support
        // folder hard links, is not local, so it was refused or reported as reduced by the locality check above. A
        // folder's real path is therefore always checked
        var hardLinked = facts.LinkCount > 1 && facts.Kind != EntryKind.Folder;
        var realKnown = !(hardLinked && Roots.Primitives.HardLinkPathsAmbiguous);
        var realRoot = realKnown ? Roots.RootForRealPath(realPath) : null;
        if (realKnown && realRoot is null)
        {
            return PathDecision.Refuse(PathFault.OutsideRoots, input);
        }

        // A hard link inside a root can name a file outside every root; only the link count reveals it. Its content
        // and its metadata (size, times, link count) are the outside file's, so both are refused
        if (hardLinked && facts.Kind == EntryKind.File && RefusesHardLinksFor(intent) && !AllowHardLinks)
        {
            return PathDecision.Refuse(PathFault.HardLinkRefused, input);
        }

        // In block mode the entry must be spelled as requested (other than case): an alias reached it otherwise
        // (a short-name-shaped segment that was written is an alias; any other mismatch is a rename or exchange)
        if (Roots.Mode == LinkMode.Block && realKnown && walkRoot is not null && requested is not null)
        {
            switch (CheckSpelling(realPath, walkRoot, requested, requestedFromListing))
            {
                case Spelling.Alias:
                    return PathDecision.Refuse(PathFault.ShortName, input);
                case Spelling.Renamed:
                    return PathDecision.Refuse(PathFault.Changed, input);
                default:
                    break;
            }
        }

        // An entry allowed only because reduced guarantees were accepted keeps the marker of its locality decision
        return PathDecision.Allow(input).WithReducedGuarantees(locality.ReducedGuarantees);
    }

    /// <summary>
    ///     Decides whether an intent discloses something of a regular file that a hard link to a file outside every root
    ///     would leak, so a file with more than one link is refused for it.
    /// </summary>
    /// <remarks>
    ///     Reading discloses the content, rewriting in place changes it, a query of the facts discloses the size,
    ///     times, and link count of the linked file, and a conditional deletion shows the content to the caller's
    ///     inspection before it decides. A file opened as a folder is refused for its kind before this applies.
    /// </remarks>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <returns>True for reading, rewriting, querying the facts, and inspecting a file to delete it.</returns>
    private static bool RefusesHardLinksFor(OpenIntent intent) =>
        intent is OpenIntent.ReadFile or OpenIntent.WriteFile or OpenIntent.Facts or OpenIntent.DeleteFile;

    /// <summary>
    ///     Decides whether the kind of an opened entry matches what the caller will do with it.
    /// </summary>
    /// <param name="kind">The kind of the opened entry.</param>
    /// <param name="intent">What the caller will do with the entry.</param>
    /// <returns>
    ///     <see cref="PathFault.NotRegularFile"/> for a non-file read, rewritten, or inspected for deletion as a file,
    ///     <see cref="PathFault.NotFound"/> for a non-folder opened as a folder, and <see cref="PathFault.None"/> otherwise.
    /// </returns>
    private static PathFault KindFault(EntryKind kind, OpenIntent intent) => intent switch
    {
        OpenIntent.ReadFile or OpenIntent.WriteFile or OpenIntent.DeleteFile when kind != EntryKind.File => PathFault.NotRegularFile,
        OpenIntent.ReadFolder when kind != EntryKind.Folder => PathFault.NotFound,
        _ => PathFault.None,
    };

    /// <summary>
    ///     How the real path of an opened entry spells the requested segments, in the block mode.
    /// </summary>
    private enum Spelling
    {
        /// <summary>The real path spells the requested segments (other than case), or cannot be compared.</summary>
        Spelled,

        /// <summary>The first differing requested segment has the short (8.3) name shape and was written by the caller.</summary>
        Alias,

        /// <summary>The real path differs from the requested segments in any other way: a rename or an exchange.</summary>
        Renamed,
    }

    /// <summary>
    ///     Decides how a real path below a root spells the requested segments, ignoring case.
    /// </summary>
    /// <remarks>
    ///     Every mismatch is refused by the caller; the verdict only picks the fault. The short-name shape test is
    ///     independent of the operating system, so a short-name file system mounted on another operating system keeps its
    ///     alias fault. A name that came from a folder listing is never an alias (the file system listed it as it is
    ///     spelled), so a mismatch there is a rename.
    /// </remarks>
    /// <param name="realPath">The real path.</param>
    /// <param name="root">The root that contains the real path.</param>
    /// <param name="requested">The requested segments below the root.</param>
    /// <param name="requestedFromListing">True when the requested segments were read from a folder listing.</param>
    /// <returns>
    ///     <see cref="Spelling.Spelled"/> when the segments match ignoring case (and Unicode normalization),
    ///     <see cref="Spelling.Alias"/> when the first differing requested segment is a written short name, and
    ///     <see cref="Spelling.Renamed"/> for any other mismatch, including a different number of segments.
    /// </returns>
    private Spelling CheckSpelling(
        string realPath,
        HeldRoot root,
        IReadOnlyList<string> requested,
        bool requestedFromListing)
    {
        // The real path must lie below the walk root's real path to be compared segment by segment
        var real = PathSyntax.Parse(realPath, Roots.Rules);
        var normalized = PathNormalizer.Normalize(real);
        if (!FsPath.IsUnderNormalized(root.RealPath, normalized, Roots.Rules, IdentityRules.Current))
        {
            return Spelling.Spelled;
        }

        // A different depth means a folder above the entry was renamed or exchanged
        var below = PathNormalizer.CollapseSegments(real.Segments, rooted: true).Skip(root.RealSegments.Count).ToList();
        if (below.Count != requested.Count)
        {
            return Spelling.Renamed;
        }

        // The first differing segment decides the cause
        for (var index = 0; index < below.Count; index++)
        {
            if (!string.Equals(
                    PathIdentity.Prepare(below[index], IdentityRule.IgnoreCaseNormalized),
                    PathIdentity.Prepare(requested[index], IdentityRule.IgnoreCaseNormalized),
                    StringComparison.OrdinalIgnoreCase))
            {
                return !requestedFromListing && PathSyntax.IsShortNameShape(requested[index])
                    ? Spelling.Alias
                    : Spelling.Renamed;
            }
        }

        return Spelling.Spelled;
    }
}
