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
///     every change of a read-only scope. The deny patterns of a scope (decision C17, issue #58) narrow every operation
///     alike and are decided on the real path of the opened entry (<see cref="CheckOpened"/>), on the exact name an
///     operation will use (<see cref="CheckDeniedName"/>), on both ends of a move (<see cref="CheckMoveEnds"/>), and on
///     what a listing reports (<see cref="DeniedListedNames"/>), never on a spelling the caller wrote. Immutable and
///     thread-safe.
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
    /// <param name="deny">The scope's compiled deny patterns, or <see langword="null"/> for none.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="roots"/> is null.</exception>
    public AccessEvaluator(RootSet roots, bool allowHardLinks = false, bool readOnly = false, DenyRules? deny = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        Roots = roots;
        AllowHardLinks = allowHardLinks;
        ReadOnly = readOnly;
        Deny = deny ?? DenyRules.None;
    }

    /// <summary>
    ///     Gets the scope's compiled deny patterns (empty when the scope has none).
    /// </summary>
    public DenyRules Deny { get; }

    /// <summary>
    ///     Gets a value indicating whether the scope has deny patterns, so every decision below the roots also asks them.
    /// </summary>
    public bool HasDenyRules => !Deny.IsEmpty;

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
    ///     a tree that holds nothing denied, never a link's target); <see cref="PathDecision.LinkPath"/> stays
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
    ///     Decides whether a folder may be created at a name that is missing, from the scope's rules, before it is
    ///     created.
    /// </summary>
    /// <remarks>
    ///     The single place where a creation of a folder is decided once its name is known to be free. The deny patterns
    ///     of a scope (decision C17) check the folder to be created here, immediately before it is created: the real path
    ///     of the held folder is read again, so a folder above it that was renamed since the reach was decided is caught,
    ///     and a denied name is refused before anything is created. A scope without deny patterns decides nothing here.
    /// </remarks>
    /// <param name="folder">The held, verified folder the new folder is created in.</param>
    /// <param name="name">The name of the folder to create.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.Denied"/> for a denied name or a folder that cannot be proved free of denied
    ///     names, with <see cref="PathFault.ShortName"/> for an alias-shaped name where an alias could reach a denied
    ///     name, and with <see cref="PathFault.Changed"/> when the folder is no longer under a root; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public PathDecision CheckFolderCreation(FsHandle folder, string name, string input)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(input);
        return CheckDeniedName(folder, [name], input);
    }

    /// <summary>
    ///     Decides whether the names below a held folder, exactly as an operation will use them, are denied by the scope's
    ///     deny patterns.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A final name is the one component of a change that the walk does not open, so it has no real path of its
    ///         own: it is matched as the real path of the held folder (read from the handle, never from the caller's text)
    ///         plus the names, below the deepest root that contains the folder. The decision does not depend on the name
    ///         existing, so a denied name is refused whether or not anything is there (no existence oracle at the final
    ///         name). Several names are the folders still to be created and the final name of a write, a creation, or a
    ///         move, decided together once before the first folder is created.
    ///     </para>
    ///     <para>
    ///         A name shaped like a short (8.3) alias is refused with <see cref="PathFault.ShortName"/> where an alias
    ///         could reach a denied name and the walk never resolves the name to a real path: under Windows rules (a name
    ///         from a link's target is text), and on a file system that is not local. The FAT family (vfat or msdos on
    ///         Linux, msdos on macOS) finds an entry by its alias, reports the alias as the caller looked it up, and is
    ///         never classified local, so it is decided by the type the primitives detect and never by the path text
    ///         (issue 38). A name with no normalized form (an unpaired surrogate or U+FFFE) is refused with
    ///         <see cref="PathFault.Denied"/> and <see cref="DenyRules.UnnormalizableHint"/>, because no pattern can be
    ///         proved not to match it. Nothing is decided when the scope has no deny patterns.
    ///     </para>
    /// </remarks>
    /// <param name="folder">The held, verified folder that holds the first name.</param>
    /// <param name="names">The names below the folder, in order; at least one.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.Denied"/> for a denied path or one that cannot be proved free of denied
    ///     names, with <see cref="PathFault.ShortName"/> for an alias-shaped name as above, and with
    ///     <see cref="PathFault.Changed"/> when the folder is no longer under a root; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public PathDecision CheckDeniedName(FsHandle folder, IReadOnlyList<string> names, string input)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(input);
        return HasDenyRules && Roots.IsContained ? KeyOfNames(folder, names, input).Decision : PathDecision.Allow(input);
    }

    /// <summary>
    ///     Decides which of the names listed in a folder are denied, so a listing can report them instead of listing them.
    /// </summary>
    /// <remarks>
    ///     The folder was decided on its open handle; each listed name is matched as the folder's real path plus the name.
    ///     A listed name is the name the file system stores, so it is not tested for an alias shape; a listed name with no
    ///     normalized form (an unpaired surrogate or U+FFFE) cannot be matched and is denied (fail closed). When the real
    ///     path is unknown or lies under no root, nothing can be proved free, so every name is denied (fail closed).
    /// </remarks>
    /// <param name="realPath">The real path of the listed folder, as reported from its handle, or <see langword="null"/>.</param>
    /// <param name="entries">The entries the folder holds.</param>
    /// <returns>
    ///     The denied names, each with the hint of its refusal (<see cref="DenyRules.DeniedHint"/> for a pattern,
    ///     <see cref="DenyRules.UnnormalizableHint"/> for a name or a real path with no normalized form,
    ///     <see cref="DenyRules.UnprovableHint"/> for an unknown real path); empty when the scope has no deny patterns.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entries"/> is null.</exception>
    public IReadOnlyList<DeniedName> DeniedListedNames(string? realPath, IReadOnlyList<DirectoryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (!HasDenyRules || !Roots.IsContained)
        {
            return [];
        }

        var root = realPath is null ? null : Roots.RootForRealPath(realPath);
        IReadOnlyList<string> below = [];
        var status = root is null ? BelowStatus.Unreadable : DenyRules.TryGetSegmentsBelow(realPath!, root, Roots.Rules, out below);
        if (status != BelowStatus.Key)
        {
            var hint = HintOf(status);
            return entries.Select(entry => new DeniedName(entry.Name, hint)).ToList();
        }

        // A name with no normalized form (an unpaired surrogate or U+FFFE) cannot be matched, so it is denied (fail closed)
        var parent = below;
        return entries
            .Select(entry => (entry.Name, Hint: DeniedHintOf(parent, entry.Name)))
            .Where(item => item.Hint is not null)
            .Select(item => new DeniedName(item.Name, item.Hint!))
            .ToList();
    }

    /// <summary>
    ///     Decides whether a listed name is denied below a folder, and why.
    /// </summary>
    /// <param name="folder">The folder's key below its root.</param>
    /// <param name="name">The listed name.</param>
    /// <returns>The hint of the refusal, or <see langword="null"/> when the name is not denied.</returns>
    private string? DeniedHintOf(IReadOnlyList<string> folder, string name)
    {
        if (!PathKey.TryPrepare(name, out var prepared))
        {
            return DenyRules.UnnormalizableHint;
        }

        return Deny.IsDenied([.. folder, prepared]) ? DenyRules.DeniedHint : null;
    }

    /// <summary>
    ///     Returns the hint of the refusal of a real path that has no key.
    /// </summary>
    /// <param name="status">Why there is no key (not <see cref="BelowStatus.Key"/>).</param>
    /// <returns><see cref="DenyRules.UnnormalizableHint"/> or <see cref="DenyRules.UnprovableHint"/>.</returns>
    private static string HintOf(BelowStatus status) =>
        status == BelowStatus.Unnormalizable ? DenyRules.UnnormalizableHint : DenyRules.UnprovableHint;

    /// <summary>
    ///     Decides whether a folder may be deleted as a tree, or moved, from what its subtree holds, before anything is
    ///     removed.
    /// </summary>
    /// <remarks>
    ///     Used by the tree deletion: the folder is scanned (see <see cref="DenyRules.ScanSubtree"/>) and refused with
    ///     <see cref="PathFault.Denied"/> when it holds a denied entry or cannot be proved free of them, so a deletion
    ///     that would remove a denied entry deletes nothing. A scope without deny patterns decides nothing here.
    /// </remarks>
    /// <param name="folder">The held folder that holds <paramref name="name"/>.</param>
    /// <param name="name">The name of the folder whose subtree is scanned.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The decision and the key of the folder below its root (empty without deny patterns).</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public (PathDecision Decision, IReadOnlyList<string> Key) CheckSubtree(FsHandle folder, string name, string input)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(input);
        if (!HasDenyRules || !Roots.IsContained)
        {
            return (PathDecision.Allow(input), []);
        }

        // The folder's own place below its root, then what is below it
        var (decision, key) = KeyOfNames(folder, [name], input);
        if (!decision.IsAllowed)
        {
            return (decision, key);
        }

        var scan = Deny.CouldDenyBelow(key)
            ? Deny.ScanSubtree(Roots.Primitives, folder, name, key, destination: null, input)
            : PathDecision.Allow(input);
        return (scan, key);
    }

    /// <summary>
    ///     Reads the real path of a held folder again and builds the key of names below it for the deny rules, deciding
    ///     whether that key is denied.
    /// </summary>
    /// <param name="folder">The held folder.</param>
    /// <param name="names">The names below the folder as an operation will use them.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The decision and, when allowed, the key: the folder's segments below its deepest root plus the names.</returns>
    private (PathDecision Decision, IReadOnlyList<string> Key) KeyOfNames(FsHandle folder, IReadOnlyList<string> names, string input)
    {
        // The folder's real path from its handle, never a path of the caller's: the deepest root that contains it anchors the key
        var real = Roots.Primitives.GetRealPath(folder);
        var root = real is null ? null : Roots.RootForRealPath(real);
        if (real is null || root is null)
        {
            return (PathDecision.Refuse(PathFault.Changed, input), []);
        }

        var status = DenyRules.TryGetSegmentsBelow(real, root, Roots.Rules, out var below);
        if (status != BelowStatus.Key)
        {
            return (PathDecision.Refuse(PathFault.Denied, input, HintOf(status)), []);
        }

        // A name with no normalized form (an unpaired surrogate or U+FFFE, which NTFS can store) cannot be matched in
        // normalization form C, so no pattern can be proved not to match it: refuse it (fail closed), never throw
        if (!PathKey.TryPrepareAll(names, out var preparedNames))
        {
            return (PathDecision.Refuse(PathFault.Denied, input, DenyRules.UnnormalizableHint), []);
        }

        List<string> key = [.. below, .. preparedNames];
        if (Deny.IsDenied(key))
        {
            return (PathDecision.Refuse(PathFault.Denied, input, DenyRules.DeniedHint), key);
        }

        // A name that is text (not a name the file system listed) could be an alias of a denied name: on Windows, and on
        // a file system not known to be local. A FAT volume (vfat or msdos on Linux, msdos on macOS), which finds an entry
        // by its short alias as well as by its long name, is never classified local (R16), so it is decided here by the
        // type the primitives detect, never by the text of the path (issue 38)
        if (DenyRules.HasAliasShape(names) && (Roots.Rules.IsWindows || Roots.Primitives.GetLocality(folder) != FileSystemLocality.Local))
        {
            return (PathDecision.Refuse(PathFault.ShortName, input, DenyRules.AliasHint), key);
        }

        return (PathDecision.Allow(input), key);
    }

    /// <summary>
    ///     Decides whether a move may be made, from both of its ends, once the move is otherwise decided and before
    ///     anything is created or renamed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The single place where the scope's own rules for a move are applied to the source and the destination
    ///         together. The deny patterns of a scope (decision C17) are re-checked at both ends, the real path of each
    ///         held folder read again: the source (a denied entry is never moved out, because moving is how a denied entry
    ///         would be un-denied) and the destination as it will be after the move, including the folders still to be
    ///         created (moving into a denied area is refused whether or not the area exists yet). For a folder the
    ///         anchor shift is decided too: a root-anchored pattern such as <c>docs/secrets/**</c> stops matching when
    ///         <c>docs</c> moves to <c>pub</c> and starts matching when <c>tmp/docs</c> moves to <c>docs</c>, so the
    ///         subtree is scanned (<see cref="DenyRules.ScanSubtree"/>, bounded, failing closed) and the move is refused
    ///         when an entry in it is denied where it is now or where it will be. A subtree that no pattern could match
    ///         below, at either place, is not listed. The name rules of a move (a link at a name in the block mode, a
    ///         hard-linked name) are not here: they come first, per name, from <see cref="CheckNameEntry"/>, the rule the
    ///         other name operations share (decision C14, G7). A scope without deny patterns decides nothing here.
    ///     </para>
    /// </remarks>
    /// <param name="ends">Both ends of the move, with what is known of them.</param>
    /// <returns>
    ///     Refused with <see cref="PathFault.Denied"/> for a denied end, a denied entry inside a folder, or a subtree that
    ///     cannot be proved free of denied names; with <see cref="PathFault.ShortName"/> for an alias-shaped name as
    ///     <see cref="CheckDeniedName"/> decides it; with <see cref="PathFault.Changed"/> when a folder is no longer
    ///     where it was; allowed otherwise.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="ends"/> is null.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public PathDecision CheckMoveEnds(MoveEnds ends)
    {
        ArgumentNullException.ThrowIfNull(ends);
        if (!HasDenyRules || !Roots.IsContained)
        {
            return PathDecision.Allow(ends.Source);
        }

        // Both ends, each from the real path of its held folder read now
        var (sourceDecision, source) = KeyOfNames(ends.SourceFolder, [ends.SourceName], ends.Source);
        if (!sourceDecision.IsAllowed)
        {
            return sourceDecision;
        }

        var (destinationDecision, destination) = KeyOfNames(ends.DestinationFolder, ends.DestinationNames, ends.Destination);
        if (!destinationDecision.IsAllowed)
        {
            return destinationDecision;
        }

        // Only a folder has a subtree whose entries change their place; one that no pattern could match below, before or
        // after the move, is provably free
        if (ends.SourceEntry.Kind != EntryKind.Folder || !(Deny.CouldDenyBelow(source) || Deny.CouldDenyBelow(destination)))
        {
            return PathDecision.Allow(ends.Source);
        }

        var scan = Deny.ScanSubtree(Roots.Primitives, ends.SourceFolder, ends.SourceName, source, destination, ends.Source);
        return scan.IsAllowed ? PathDecision.Allow(ends.Source) : scan;
    }

    /// <summary>
    ///     Checks one name component against the native name contract, as the policy decides on it.
    /// </summary>
    /// <remarks>
    ///     The refusal is the contract's fault (<see cref="PathFault.InvalidName"/>, or <see cref="PathFault.TooLong"/>
    ///     for the length rule), with one exception that keeps a documented decision unchanged: in a scope with deny
    ///     patterns, a name that the contract refuses because it has no normalized form (on Linux and macOS an unpaired
    ///     surrogate, which is also how bytes that are not valid UTF-8 are listed) is refused with
    ///     <see cref="PathFault.Denied"/> and <see cref="DenyRules.UnnormalizableHint"/>, the decision every deny
    ///     decision already reaches for such a name (issue 44), so no cell of the security matrix changes. Either way
    ///     the name is refused before it is matched against a pattern or sent to the operating system.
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
        if (fault == PathFault.None)
        {
            return PathDecision.Allow(input);
        }

        return fault == PathFault.InvalidName && HasDenyRules && Roots.IsContained && !PathKey.TryPrepare(name, out _)
            ? PathDecision.Refuse(PathFault.Denied, input, DenyRules.UnnormalizableHint)
            : PathDecision.Refuse(fault, input);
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
        // the name acted on) is refused here, never matched against a deny pattern as written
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
    ///     under a root; the real path must not be denied by the scope's deny patterns (<see cref="PathFault.Denied"/>,
    ///     or <see cref="PathFault.ShortName"/> for an alias-shaped segment on a file system that is not local), decided
    ///     before the hard-link refusal and the spelling check, and a real path that cannot name the entry unambiguously
    ///     is denied when deny patterns are set; a file with more than one hard link is refused for reading, for rewriting, for a query of its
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

        // The deny patterns decide on the real path just verified, before the hard-link rule and the spelling check (deny
        // discloses less), never on the spelling the caller wrote
        if (HasDenyRules)
        {
            var denied = CheckDeniedOpened(facts, realPath, realRoot, input);
            if (!denied.IsAllowed)
            {
                return denied;
            }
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
    ///     Decides whether the real path of an opened entry is denied by the scope's deny patterns.
    /// </summary>
    /// <remarks>
    ///     The key is the real path below the deepest root that contains it (the anchor); the root itself is never denied.
    ///     Windows reports the long name in its on-disk case for whatever spelling opened the entry. On Linux and macOS a
    ///     file system that finds entries by alias (the FAT family: vfat or msdos on Linux, msdos on macOS) is never
    ///     classified local, so it is a file system that is not local, which a scope accepts only with reduced guarantees:
    ///     there the path is echoed as it was looked up, so a segment shaped
    ///     like a short (8.3) alias is refused with <see cref="PathFault.ShortName"/> instead of being trusted (decided by
    ///     the file-system type the primitives detect, never by the path text). Case is
    ///     ignored by the match, so a spelling that differs only by case is denied wherever the file system reports it.
    ///     When the real path cannot name the entry unambiguously (macOS, a hard-linked file) nothing can be proved, so the
    ///     entry is denied (fail closed); so is a real path with a segment that has no normalized form (an unpaired
    ///     surrogate or U+FFFE).
    /// </remarks>
    /// <param name="facts">The facts of the open handle.</param>
    /// <param name="realPath">The real path of the open handle.</param>
    /// <param name="realRoot">The deepest root that contains the real path, or <see langword="null"/> when the real path is ambiguous.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>Refused with <see cref="PathFault.Denied"/> or <see cref="PathFault.ShortName"/> as above; allowed otherwise.</returns>
    private PathDecision CheckDeniedOpened(EntryFacts facts, string realPath, HeldRoot? realRoot, string input)
    {
        // An ambiguous real path cannot be matched
        if (realRoot is null)
        {
            return PathDecision.Refuse(PathFault.Denied, input, DenyRules.UnprovableHint);
        }

        var status = DenyRules.TryGetSegmentsBelow(realPath, realRoot, Roots.Rules, out var below);
        if (status != BelowStatus.Key)
        {
            return PathDecision.Refuse(PathFault.Denied, input, HintOf(status));
        }

        // The root itself has no name below it
        if (below.Count == 0)
        {
            return PathDecision.Allow(input);
        }

        if (Deny.IsDenied(below))
        {
            return PathDecision.Refuse(PathFault.Denied, input, DenyRules.DeniedHint);
        }

        return !Roots.Rules.IsWindows && facts.Locality != FileSystemLocality.Local && DenyRules.HasAliasShape(below)
            ? PathDecision.Refuse(PathFault.ShortName, input, DenyRules.AliasHint)
            : PathDecision.Allow(input);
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

/// <summary>
///     A name of a listing that the deny patterns of the scope refuse, with the reason.
/// </summary>
/// <param name="Name">The listed name.</param>
/// <param name="Hint">
///     The hint of the refusal: <see cref="DenyRules.DeniedHint"/>, <see cref="DenyRules.UnnormalizableHint"/>, or
///     <see cref="DenyRules.UnprovableHint"/>.
/// </param>
internal readonly record struct DeniedName(string Name, string Hint);

/// <summary>
///     Both ends of a move as the scope has them when it takes its last decision, before anything is created or renamed
///     (see <see cref="AccessEvaluator.CheckMoveEnds"/>).
/// </summary>
/// <param name="Source">The source as the caller wrote it.</param>
/// <param name="Destination">The destination as the caller wrote it.</param>
/// <param name="SourceRoot">The held root the source's folder was reached under, or <see langword="null"/> in the follow mode.</param>
/// <param name="SourceSegments">The source's segments below <paramref name="SourceRoot"/> (below the volume root in the follow mode).</param>
/// <param name="SourceEntry">What the source name holds.</param>
/// <param name="DestinationRoot">The held root the destination's folder was reached under, or <see langword="null"/> in the follow mode.</param>
/// <param name="DestinationSegments">The destination's segments below <paramref name="DestinationRoot"/> (below the volume root in the follow mode).</param>
/// <param name="DestinationEntry">What the destination name holds, or <see langword="null"/> when it is free.</param>
/// <param name="Overwrite">True when the caller allowed an existing destination to be replaced.</param>
/// <param name="SourceFolder">The held, verified folder that holds the source name.</param>
/// <param name="SourceName">The source's final name in <paramref name="SourceFolder"/>.</param>
/// <param name="DestinationFolder">The held folder that holds the destination, or the deepest existing folder on its way.</param>
/// <param name="DestinationNames">
///     The names below <paramref name="DestinationFolder"/> that lead to the destination: the final name, or the folders
///     still to be created and then the final name.
/// </param>
internal sealed record MoveEnds(
    string Source,
    string Destination,
    HeldRoot? SourceRoot,
    IReadOnlyList<string> SourceSegments,
    ChildMetadata SourceEntry,
    HeldRoot? DestinationRoot,
    IReadOnlyList<string> DestinationSegments,
    ChildMetadata? DestinationEntry,
    bool Overwrite,
    FsHandle SourceFolder,
    string SourceName,
    FsHandle DestinationFolder,
    IReadOnlyList<string> DestinationNames);
