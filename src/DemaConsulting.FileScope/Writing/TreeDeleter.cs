namespace DemaConsulting.FileScope;

/// <summary>
///     Deletes a folder tree depth-first, relative to open folder handles, removing links as links and never entering
///     one.
/// </summary>
/// <remarks>
///     Every entry is removed by name relative to the folder handle that holds it, and a folder is entered by opening its
///     name without following links, so a link or a junction inside the tree is removed as the link and its target is
///     never listed or touched (a Windows junction inside a tree makes <see cref="Directory.Delete(string, bool)"/>
///     fail). A folder on another mounted file system than its parent is never entered. A missing entry is not an error
///     inside the tree, so two concurrent deletions do not fail each other. A sharing violation on Windows is retried a
///     small, fixed number of times before it is reported. Decisions are returned, not thrown; operating-system errors
///     that are not decisions propagate, and the tree is then partly deleted. Thread-safe while the scope's root set is
///     open.
/// </remarks>
internal sealed class TreeDeleter
{
    /// <summary>How many times a removal that fails with a sharing violation is retried.</summary>
    private const int SharingRetries = 5;

    /// <summary>How many times a folder is listed again while entries keep appearing in it.</summary>
    private const int EmptyRounds = 8;

    /// <summary>The deepest folder level entered, so a pathological tree cannot exhaust the stack.</summary>
    private const int MaxDepth = 2000;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TreeDeleter"/> class.
    /// </summary>
    /// <param name="parents">The unit that reaches the verified folder of a target.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="parents"/> is null.</exception>
    public TreeDeleter(ParentWalker parents)
    {
        ArgumentNullException.ThrowIfNull(parents);
        Parents = parents;
    }

    /// <summary>
    ///     Gets the unit that reaches the verified folder of a target.
    /// </summary>
    public ParentWalker Parents { get; }

    /// <summary>
    ///     Gets the primitives of the scope.
    /// </summary>
    private IFileSystemPrimitives Primitives => Parents.Walker.Roots.Primitives;

    /// <summary>
    ///     Deletes a file, a link, or a folder with everything below it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The final name is removed without following it: a link is removed as the link and its target is kept, a file
    ///         is removed, and a folder is emptied depth-first and then removed. A read-only file inside the tree is removed
    ///         too on Windows.
    ///     </para>
    ///     <para>
    ///         No operation of a scope destroys a root (decision C16). Before anything is removed the top name is read
    ///         without following it and decided by identity (<see cref="AccessEvaluator.CheckRootEntry"/>): a folder that
    ///         is a root, or that holds a root anywhere below it (a nested folder root, or the folder that holds the file of
    ///         a file root), is refused with <see cref="PathFault.NotRegularFile"/>, and the file of a file root with
    ///         <see cref="PathFault.Denied"/>; nothing is deleted first. The one call covers every nested root, because a
    ///         folder holds a root whenever a root's held handle stands in it. A place that cannot be traced is treated as
    ///         holding a root (fail closed). A root moved into the tree after that decision is the window of threat model
    ///         R33 (Windows pins every root); no folder inside the walk is decided again.
    ///     </para>
    ///     <para>
    ///         The scope's deny patterns (decision C17) are decided before anything is removed: the reach decides the top
    ///         name and every folder above it, and a folder is then scanned (<see cref="AccessEvaluator.CheckSubtree"/>,
    ///         bounded, failing closed) after the root rule and before the first removal. A subtree that holds a denied
    ///         entry, or that cannot be proved free of one, is refused with <see cref="PathFault.Denied"/> and nothing is
    ///         deleted. While removing, each entry is matched against the deny patterns again before it is removed, so a
    ///         denied entry that appeared after the scan is never deleted and the deletion stops with
    ///         <see cref="PathFault.Denied"/> (only that race can leave a partial deletion). A top name that is a file or
    ///         a link is decided by the reach alone.
    ///     </para>
    /// </remarks>
    /// <param name="path">The entry as the caller wrote it. Must not be null.</param>
    /// <param name="refuseReduced">True to refuse a deletion whose folder was reached with reduced guarantees.</param>
    /// <returns>
    ///     The allowed decision (marked <see cref="PathDecision.ReducedGuarantees"/> when reaching the folder ran with
    ///     reduced guarantees); or the refusal: <see cref="PathFault.NotFound"/> for a missing entry or folder,
    ///     <see cref="PathFault.NotRegularFile"/> for a root or a folder that holds one,
    ///     <see cref="PathFault.Denied"/> for the file of a file root, for a path the deny patterns refuse, and for a subtree
    ///     that holds a denied entry or cannot be proved free of one (nothing is deleted),
    ///     <see cref="PathFault.MountCrossing"/> for a folder on another mounted file system (entries before it may
    ///     already be deleted), <see cref="PathFault.Changed"/> when another writer keeps adding entries or the tree is
    ///     deeper than the limit, and <see cref="PathFault.NetworkRefused"/> when <paramref name="refuseReduced"/> is set
    ///     and reaching the folder ran with reduced guarantees, in which case nothing is removed.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions, such as a sharing violation.</exception>
    public PathDecision DeleteTree(string path, bool refuseReduced)
    {
        using var parent = Parents.Reach(path, createMissing: false, refuseReduced);
        if (!parent.Decision.IsAllowed)
        {
            return parent.Decision;
        }

        var folder = parent.Folder!;

        // A root, a folder that holds one (a nested folder root anywhere below it), and the file of a file root are never
        // deleted, decided by identity before anything is removed, so no content is deleted first (decision C16)
        var top = StatTopEntry(folder, parent.Name, path);
        IReadOnlyList<string>? key = null;
        if (top is not null)
        {
            var rooted = Parents.Walker.Evaluator.CheckRootEntry(top, path, holdsRoot: true);
            if (!rooted.IsAllowed)
            {
                return rooted;
            }

            // A folder whose subtree holds a denied entry is refused up front and nothing is deleted: the scan comes after
            // the root rule and before the first removal (decision C17)
            if (top.Kind == EntryKind.Folder && Parents.Walker.Evaluator.HasDenyRules)
            {
                var (subtree, topKey) = Parents.Walker.Evaluator.CheckSubtree(folder, parent.Name, path);
                if (!subtree.IsAllowed)
                {
                    return subtree;
                }

                key = topKey;
            }
        }

        var decision = DeleteName(folder, parent.Name, path, depth: 0, key);
        return decision.IsAllowed ? PathDecision.Allow(path).WithReducedGuarantees(parent.Decision.ReducedGuarantees) : decision;
    }

    /// <summary>
    ///     Reads the metadata of the top name of a tree deletion without following it, reporting a denial for the path as
    ///     the caller wrote it.
    /// </summary>
    /// <param name="folder">The open folder that holds the name.</param>
    /// <param name="name">The name.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The metadata, or <see langword="null"/> when the name does not exist.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown, naming the path as written, when reading the metadata is denied.</exception>
    private ChildMetadata? StatTopEntry(FsHandle folder, string name, string input)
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
    ///     Deletes one name of an open folder with everything below it.
    /// </summary>
    /// <param name="folder">The open folder that holds the name.</param>
    /// <param name="name">The name.</param>
    /// <param name="input">The path as the caller wrote it, for decisions.</param>
    /// <param name="depth">The number of folders entered to reach <paramref name="folder"/>.</param>
    /// <param name="key">
    ///     The key of the name below its root for the scope's deny patterns, or <see langword="null"/> when the scope has
    ///     none or the name is not a folder the scan covered.
    /// </param>
    /// <returns>Allowed when the name is gone; otherwise the refusal.</returns>
    private PathDecision DeleteName(FsHandle folder, string name, string input, int depth, IReadOnlyList<string>? key)
    {
        // Enter a real folder (never a link) and empty it, then remove the name itself
        var child = Primitives.OpenChild(folder, name, OpenIntent.ReadFolder);
        switch (child.Status)
        {
            case ChildStatus.NotFound:
                return PathDecision.Refuse(PathFault.NotFound, input);
            case ChildStatus.AccessDenied:
                throw Denied(input);
            case ChildStatus.Opened:
                using (var handle = child.Handle!)
                {
                    var emptied = Empty(folder, handle, input, depth, key);
                    if (!emptied.IsAllowed)
                    {
                        return emptied;
                    }
                }

                break;
        }

        // A file, a link (removed as the link), or the now empty folder; the handle above is closed first because
        // Windows cannot remove a folder that is still held
        return Remove(folder, name, input);
    }

    /// <summary>
    ///     Removes every entry of an open folder.
    /// </summary>
    /// <param name="parent">The folder that holds <paramref name="folder"/>.</param>
    /// <param name="folder">The open folder to empty.</param>
    /// <param name="input">The path as the caller wrote it, for decisions.</param>
    /// <param name="depth">The number of folders entered to reach <paramref name="parent"/>.</param>
    /// <param name="key">
    ///     The key of <paramref name="folder"/> below its root for the scope's deny patterns, or <see langword="null"/>
    ///     when the scope has none. Each entry is matched against it before it is removed, so a denied entry that appeared
    ///     after the scan is never deleted (only a race can leave a partial deletion).
    /// </param>
    /// <returns>Allowed when the folder is empty; otherwise the refusal.</returns>
    private PathDecision Empty(FsHandle parent, FsHandle folder, string input, int depth, IReadOnlyList<string>? key)
    {
        if (depth >= MaxDepth || CrossesMount(parent, folder))
        {
            return PathDecision.Refuse(depth >= MaxDepth ? PathFault.Changed : PathFault.MountCrossing, input);
        }

        for (var round = 0; round < EmptyRounds; round++)
        {
            var entries = Primitives.ListNames(folder);
            if (entries.Count == 0)
            {
                return PathDecision.Allow(input);
            }

            foreach (var entry in entries)
            {
                // A denied entry is never removed, whenever it appeared: the match needs no system call
                IReadOnlyList<string>? entryKey = null;
                if (key is not null)
                {
                    if (!PathKey.TryPrepare(entry.Name, out var preparedName))
                    {
                        return PathDecision.Refuse(PathFault.Denied, input, DenyRules.UnnormalizableHint);
                    }

                    entryKey = [.. key, preparedName];
                    if (Parents.Walker.Evaluator.Deny.IsEntryDenied(entryKey))
                    {
                        return PathDecision.Refuse(PathFault.Denied, input, DenyRules.DeniedHint);
                    }
                }

                var removed = entry.Kind == EntryKind.Folder
                    ? DeleteName(folder, entry.Name, input, depth + 1, entryKey)
                    : Remove(folder, entry.Name, input);

                // A missing entry was removed by someone else; anything else stops the deletion
                if (!removed.IsAllowed && removed.Fault != PathFault.NotFound)
                {
                    return removed;
                }
            }
        }

        return PathDecision.Refuse(PathFault.Changed, input);
    }

    /// <summary>
    ///     Removes one name that is a file, a link, or an empty folder, entering it first when it turns out to be a
    ///     folder that has entries.
    /// </summary>
    /// <param name="folder">The open folder that holds the name.</param>
    /// <param name="name">The name.</param>
    /// <param name="input">The path as the caller wrote it, for decisions.</param>
    /// <returns>Allowed when the name is gone or was already gone; otherwise the refusal.</returns>
    private PathDecision Remove(FsHandle folder, string name, string input)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                return Primitives.DeleteTreeEntry(folder, name) switch
                {
                    ChangeStatus.Done or ChangeStatus.NotFound => PathDecision.Allow(input),
                    ChangeStatus.AccessDenied => throw Denied(input),

                    // A folder that still has entries: the caller lists it again
                    _ => PathDecision.Refuse(PathFault.Changed, input),
                };
            }
            catch (IOException) when (attempt < SharingRetries && OperatingSystem.IsWindows())
            {
                // A sharing violation on Windows is usually a scanner or indexer holding the name for a moment
                attempt++;
                Thread.Sleep(20 * attempt);
            }
        }
    }

    /// <summary>
    ///     Decides whether a folder is on another mounted file system than the folder that holds it.
    /// </summary>
    /// <param name="parent">The folder that holds <paramref name="folder"/>.</param>
    /// <param name="folder">The folder.</param>
    /// <returns>True when the mounts differ, or when either cannot be told (fail closed).</returns>
    private bool CrossesMount(FsHandle parent, FsHandle folder)
    {
        if ((Primitives.Capabilities & PrimitiveCapabilities.HandleMount) == 0)
        {
            return false;
        }

        // A mount that cannot be told is not proved to be the same one (fail closed)
        var parentMount = Primitives.GetMountId(parent);
        var folderMount = Primitives.GetMountId(folder);
        return parentMount is null || folderMount is null || parentMount != folderMount;
    }

    /// <summary>
    ///     Builds the exception for an operating-system denial of a change.
    /// </summary>
    /// <param name="path">The path as the caller wrote it.</param>
    /// <returns>The exception, as the walker reports a denied open.</returns>
    private static UnauthorizedAccessException Denied(string path) =>
        new($"Access to '{path}' is denied by the operating system.");
}
