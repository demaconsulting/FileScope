namespace DemaConsulting.FileScope;

/// <summary>
///     The deny patterns of a scope (<see cref="ScopeOptions.DenyPatterns"/>): the compiled patterns, the prefix rule that
///     decides whether a path below a root is denied, and the bounded scan of a folder's subtree for denied entries.
/// </summary>
/// <remarks>
///     <para>
///         A deny pattern is a narrowing rule and nothing else: it can only refuse, never allow (decision C17, threat model
///         R21). The patterns are FileScope globs (<see cref="GlobPattern"/>), compiled once when the scope is created with
///         case ignored on every platform (over-blocking is safe, under-blocking is not), brace alternatives expanded (a
///         literal brace would silently match nothing and fail open), and dot entries matched like any other. A key is
///         the path of an entry below the root that grants the access (the deepest root by real path), as segments in
///         Unicode normalization form C; an entry is denied when its key, or any prefix of it (a folder above it), matches a
///         pattern, so a pattern that matches a folder withholds everything inside it. The root itself has an empty key and
///         is never denied: only names below a root can be denied.
///     </para>
///     <para>
///         This unit decides on segments, never on text of a path: the caller (<see cref="AccessEvaluator"/>) supplies the
///         segments of a real path read from an open handle, or the exact name an operation will use. A key is matched
///         with the internal <see cref="GlobMatcher"/> on its segments and never with <see cref="GlobPattern.IsMatch(string)"/>,
///         which answers false for text that does not parse as a path and would fail open. Immutable and thread-safe.
///     </para>
/// </remarks>
internal sealed class DenyRules
{
    /// <summary>The deepest folder level a subtree scan enters, the bound of the tree deletion; deeper is unprovable.</summary>
    public const int MaxScanDepth = 2000;

    /// <summary>The most entries a subtree scan looks at; more is unprovable (fail closed).</summary>
    public const int MaxScanEntries = 1_000_000;

    /// <summary>The hint of a refusal of a path that a deny pattern matches.</summary>
    public const string DeniedHint = "a deny pattern of the scope matches this path, or a folder above it";

    /// <summary>The hint of a refusal when the scope cannot prove that a path or a subtree is free of denied names.</summary>
    public const string UnprovableHint = "the path cannot be proved free of denied names (a deny pattern is set)";

    /// <summary>
    ///     The hint of a refusal of a name that has no normalized form (an unpaired surrogate or U+FFFE, which on Linux
    ///     and macOS is also how bytes that are not valid UTF-8 are listed): it cannot be matched in normalization form
    ///     C, so no pattern can be proved not to match it.
    /// </summary>
    public const string UnnormalizableHint = "a name contains an unpaired surrogate, U+FFFE or, on Linux and macOS, bytes that are not valid UTF-8, so it cannot be matched against the deny patterns and is refused (a deny pattern is set)";

    /// <summary>The hint of a refusal of a name shaped like a short (8.3) alias where an alias could reach a denied name.</summary>
    public const string AliasHint = "a name shaped like a short (8.3) alias is refused while deny patterns are set, because it could name a denied entry";

    /// <summary>The compiled patterns, one matcher each.</summary>
    private readonly IReadOnlyList<GlobMatcher> _matchers;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DenyRules"/> class.
    /// </summary>
    /// <param name="matchers">The compiled patterns.</param>
    private DenyRules(IReadOnlyList<GlobMatcher> matchers) => _matchers = matchers;

    /// <summary>
    ///     Gets the rules of a scope without deny patterns, which deny nothing.
    /// </summary>
    public static DenyRules None { get; } = new([]);

    /// <summary>
    ///     Gets a value indicating whether there are no deny patterns, so nothing is ever denied.
    /// </summary>
    public bool IsEmpty => _matchers.Count == 0;

    /// <summary>
    ///     Validates and compiles deny patterns.
    /// </summary>
    /// <remarks>
    ///     Every pattern is refused before it could silently under-block: a pattern that cannot parse
    ///     (<see cref="PathFault.InvalidPattern"/>), a rooted or drive pattern, a pattern with a leading '..', a Windows
    ///     drive-relative, root-relative, or device-namespace form, and a pattern that names no entry at all (such as '.')
    ///     could never match a key below a root.
    /// </remarks>
    /// <param name="patterns">The patterns, written relative to the root with '/' as the separator.</param>
    /// <param name="rules">The lexical rules of the scope's primitives.</param>
    /// <returns>The compiled rules; <see cref="None"/> for no patterns.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument or a pattern is null.</exception>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.InvalidPattern"/> (or the splitter's own path fault) for a pattern that is refused.</exception>
    public static DenyRules Create(IReadOnlyList<string> patterns, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(rules);
        if (patterns.Count == 0)
        {
            return None;
        }

        var options = new GlobOptions { CaseSensitive = false, Braces = true };
        var matchers = new List<GlobMatcher>(patterns.Count);
        foreach (var pattern in patterns)
        {
            ArgumentNullException.ThrowIfNull(pattern);
            var split = PatternSplitter.Split(pattern, rules, options.Braces);

            // A pattern the root-relative key can never match would silently deny nothing
            var anchored = split.Root.Length > 0 || split.BaseSegments.Any(segment => segment == "..");
            var empty = split.BaseSegments.Count == 0 && split.Tails.All(tail => tail.Count == 0);
            if (anchored || empty)
            {
                throw new PathException(
                    PathFault.InvalidPattern,
                    pattern,
                    "write a deny pattern relative to the root, such as '**/.git' or 'docs/secrets/**'");
            }

            matchers.Add(GlobMatcher.Compile(split, options, rules));
        }

        return new DenyRules(matchers);
    }

    /// <summary>
    ///     Decides whether the entry at a key below a root is denied, by the prefix rule: the key or any folder above it
    ///     matches a pattern.
    /// </summary>
    /// <param name="key">The segments below the root, each in Unicode normalization form C.</param>
    /// <returns>True when the entry is denied; false for the root itself (an empty key).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="key"/> is null.</exception>
    public bool IsDenied(IReadOnlyList<string> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        for (var length = 1; length <= key.Count; length++)
        {
            if (Matches(key.Take(length).ToList()))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Decides whether the entry at a key matches a pattern itself, for a caller that has already decided every folder
    ///     above it (a subtree scan, which checks each level as it goes, and the per-entry check of a tree deletion).
    /// </summary>
    /// <param name="key">The segments below the root, each in Unicode normalization form C.</param>
    /// <returns>True when a pattern matches the whole key.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="key"/> is null.</exception>
    public bool IsEntryDenied(IReadOnlyList<string> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Matches(key);
    }

    /// <summary>
    ///     Decides whether some entry strictly below a folder could be denied, so a subtree that cannot hold one is never
    ///     listed.
    /// </summary>
    /// <param name="folder">The folder's key below the root, each segment in Unicode normalization form C.</param>
    /// <returns>True when some pattern could still match a path below the folder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folder"/> is null.</exception>
    public bool CouldDenyBelow(IReadOnlyList<string> folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var key = new PathKey(string.Empty, folder);
        return _matchers.Any(matcher => matcher.CouldMatchBelow(key));
    }

    /// <summary>
    ///     Decides whether any of the names could be a short (8.3) alias of another name.
    /// </summary>
    /// <remarks>
    ///     The shape test is independent of the operating system (<see cref="PathSyntax.IsShortNameShape"/>), so a
    ///     short-name file system mounted on another operating system keeps the rule.
    /// </remarks>
    /// <param name="names">The names.</param>
    /// <returns>True when a name has the short-name shape.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="names"/> is null.</exception>
    public static bool HasAliasShape(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Any(PathSyntax.IsShortNameShape);
    }

    /// <summary>
    ///     Returns the key of a real path: its segments below a root, in Unicode normalization form C.
    /// </summary>
    /// <param name="realPath">The real path of an opened entry, as the operating system reported it.</param>
    /// <param name="root">The root the real path lies under (the deepest by real path).</param>
    /// <param name="rules">The lexical rules of the scope's primitives.</param>
    /// <returns>
    ///     The segments below the root (empty for the root itself), or <see langword="null"/> when the path cannot be
    ///     read or a segment cannot be normalized (an unpaired surrogate or U+FFFE, which NTFS can store): nothing can be
    ///     proved, so the caller refuses (fail closed). A caller that reports why uses <see cref="TryGetSegmentsBelow"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static IReadOnlyList<string>? SegmentsBelow(string realPath, HeldRoot root, PathRules rules) =>
        TryGetSegmentsBelow(realPath, root, rules, out var below) == BelowStatus.Key ? below : null;

    /// <summary>
    ///     Returns the key of a real path as <see cref="SegmentsBelow"/> does, and says why there is none.
    /// </summary>
    /// <param name="realPath">The real path of an opened entry, as the operating system reported it.</param>
    /// <param name="root">The root the real path lies under (the deepest by real path).</param>
    /// <param name="rules">The lexical rules of the scope's primitives.</param>
    /// <param name="below">The segments below the root (empty for the root itself) when there is a key; otherwise empty.</param>
    /// <returns>
    ///     <see cref="BelowStatus.Key"/> with the key, <see cref="BelowStatus.Unnormalizable"/> when a segment has no
    ///     normalized form (the caller refuses with <see cref="UnnormalizableHint"/>), or <see cref="BelowStatus.Unreadable"/>
    ///     when the path cannot be read or is shorter than the root (the caller refuses with <see cref="UnprovableHint"/>).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static BelowStatus TryGetSegmentsBelow(string realPath, HeldRoot root, PathRules rules, out IReadOnlyList<string> below)
    {
        ArgumentNullException.ThrowIfNull(realPath);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(rules);
        below = [];
        ParsedPath real;
        try
        {
            real = PathSyntax.Parse(realPath, rules);
        }
        catch (PathException)
        {
            return BelowStatus.Unreadable;
        }

        var all = PathNormalizer.CollapseSegments(real.Segments, rooted: true);
        if (all.Count < root.RealSegments.Count)
        {
            return BelowStatus.Unreadable;
        }

        if (!PathKey.TryPrepareAll(all.Skip(root.RealSegments.Count), out var prepared))
        {
            return BelowStatus.Unnormalizable;
        }

        below = prepared;
        return BelowStatus.Key;
    }

    /// <summary>
    ///     Scans the subtree of a folder for entries that are denied, as they are now and, for a move, as they will be
    ///     after it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         For every entry found below the folder at relative path <c>r</c>, the entry is refused when a pattern matches
    ///         <c>source + r</c> (where it is now) or, when a destination key is given, <c>destination + r</c> (where it
    ///         will be: a root-anchored pattern stops matching when an ancestor moves and starts matching when something
    ///         moves under it). A folder is entered only when a pattern could still match below it at either place, so a
    ///         folder that provably holds nothing denied is never listed. The folder is entered by opening its name
    ///         without following a link, one folder per level, with an explicit stack; a link is checked by its own name and
    ///         never entered (it moves and is removed as a link).
    ///     </para>
    ///     <para>
    ///         The scan fails closed (<see cref="PathFault.Denied"/> with <see cref="UnprovableHint"/>) when it cannot
    ///         prove the subtree free of denied names: more than <see cref="MaxScanEntries"/> entries, deeper than
    ///         <see cref="MaxScanDepth"/> levels, a folder on another mount, a folder that cannot be read, or an entry whose
    ///         name has no normalized form (<see cref="UnnormalizableHint"/>, so a name that no pattern can be proved not to
    ///         match is never passed over). Operating-system
    ///         errors that are not decisions propagate. Every handle opened is closed before the call returns.
    ///     </para>
    /// </remarks>
    /// <param name="primitives">The primitives of the scope.</param>
    /// <param name="folder">The open folder that holds the subtree's top name.</param>
    /// <param name="name">The name of the folder to scan, in <paramref name="folder"/>.</param>
    /// <param name="source">The key of the folder to scan where it is now.</param>
    /// <param name="destination">The key of the folder where it will be after a move, or <see langword="null"/> when it does not move.</param>
    /// <param name="input">The path as the caller wrote it, for the refusal.</param>
    /// <returns>Allowed when the subtree holds nothing denied; otherwise the refusal.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument other than <paramref name="destination"/> is null.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    public PathDecision ScanSubtree(
        IFileSystemPrimitives primitives,
        FsHandle folder,
        string name,
        IReadOnlyList<string> source,
        IReadOnlyList<string>? destination,
        string input)
    {
        ArgumentNullException.ThrowIfNull(primitives);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input);

        // Open the top folder without following a link: a name that is no longer a real folder changed since it was read
        var top = primitives.OpenChild(folder, name, OpenIntent.ReadFolder);
        switch (top.Status)
        {
            case ChildStatus.Opened:
                break;
            case ChildStatus.AccessDenied:
                return Unprovable(input);
            default:
                return PathDecision.Refuse(PathFault.Changed, input);
        }

        var frames = new Stack<ScanFrame>();
        try
        {
            var first = Enter(primitives, folder, top.Handle!, source, destination);
            if (first is null)
            {
                return Unprovable(input);
            }

            frames.Push(first);
            long seen = 0;
            while (frames.Count > 0)
            {
                var frame = frames.Peek();
                if (frame.Next >= frame.Entries.Count)
                {
                    frames.Pop();
                    frame.Handle.Dispose();
                    continue;
                }

                // Look at the next entry of the folder at the top of the stack
                var entry = frame.Entries[frame.Next++];
                if (++seen > MaxScanEntries)
                {
                    return Unprovable(input);
                }

                if (!PathKey.TryPrepare(entry.Name, out var prepared))
                {
                    return PathDecision.Refuse(PathFault.Denied, input, UnnormalizableHint);
                }

                List<string> here = [.. frame.Source, prepared];
                List<string>? there = frame.Destination is null ? null : [.. frame.Destination, prepared];
                if (IsEntryDenied(here) || (there is not null && IsEntryDenied(there)))
                {
                    return PathDecision.Refuse(PathFault.Denied, input, DeniedHint);
                }

                // Only a folder is entered, and only when a pattern could still match below it at either place. An entry of
                // another kind is not skipped unproved: a folder whose metadata the file system denied is listed as another
                // kind, so it is probed below like a folder (a name that is not a folder is then proved by the open)
                if (entry.Kind is not (EntryKind.Folder or EntryKind.Other) ||
                    !(CouldDenyBelow(here) || (there is not null && CouldDenyBelow(there))))
                {
                    continue;
                }

                if (frames.Count >= MaxScanDepth)
                {
                    return Unprovable(input);
                }

                var child = primitives.OpenChild(frame.Handle, entry.Name, OpenIntent.ReadFolder);
                if (child.Status == ChildStatus.AccessDenied)
                {
                    return Unprovable(input);
                }

                // A name that vanished, or that is now a link or a file, is not a folder to enter (a link is checked by its name)
                if (child.Status != ChildStatus.Opened)
                {
                    continue;
                }

                var entered = Enter(primitives, frame.Handle, child.Handle!, here, there);
                if (entered is null)
                {
                    return Unprovable(input);
                }

                frames.Push(entered);
            }

            return PathDecision.Allow(input);
        }
        finally
        {
            while (frames.Count > 0)
            {
                frames.Pop().Handle.Dispose();
            }
        }
    }

    /// <summary>
    ///     Lists an opened folder for a scan, taking ownership of its handle.
    /// </summary>
    /// <param name="primitives">The primitives of the scope.</param>
    /// <param name="parent">The folder the handle was opened from.</param>
    /// <param name="handle">The opened folder, which is closed here when it cannot be scanned.</param>
    /// <param name="source">The folder's key where it is now.</param>
    /// <param name="destination">The folder's key after a move, or <see langword="null"/>.</param>
    /// <returns>The frame; <see langword="null"/> for a folder on another mount (or one whose mount cannot be told) or one that cannot be read.</returns>
    private static ScanFrame? Enter(
        IFileSystemPrimitives primitives,
        FsHandle parent,
        FsHandle handle,
        IReadOnlyList<string> source,
        IReadOnlyList<string>? destination)
    {
        try
        {
            // A folder on another mount is not the subtree the scope decides on, and a mount that cannot be told is not
            // proved to be the same one (fail closed)
            if ((primitives.Capabilities & PrimitiveCapabilities.HandleMount) != 0 &&
                (primitives.GetMountId(parent) is not { } parentMount ||
                 primitives.GetMountId(handle) is not { } folderMount ||
                 parentMount != folderMount))
            {
                handle.Dispose();
                return null;
            }

            return new ScanFrame(handle, source, destination, primitives.ListNames(handle));
        }
        catch (UnauthorizedAccessException)
        {
            handle.Dispose();
            return null;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Makes the refusal of a subtree that cannot be proved free of denied names.
    /// </summary>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The refusal.</returns>
    private static PathDecision Unprovable(string input) => PathDecision.Refuse(PathFault.Denied, input, UnprovableHint);

    /// <summary>
    ///     Decides whether a key matches any pattern as a whole.
    /// </summary>
    /// <param name="key">The segments, each in Unicode normalization form C.</param>
    /// <returns>True when a pattern matches.</returns>
    private bool Matches(IReadOnlyList<string> key)
    {
        var path = new PathKey(string.Empty, key);
        return _matchers.Any(matcher => matcher.IsMatch(path));
    }

    /// <summary>
    ///     One level of a scan: an open folder and the entries still to be looked at.
    /// </summary>
    /// <param name="Handle">The open folder, closed when the level is done.</param>
    /// <param name="Source">The folder's key where it is now.</param>
    /// <param name="Destination">The folder's key after a move, or <see langword="null"/>.</param>
    /// <param name="Entries">The folder's entries.</param>
    private sealed record ScanFrame(
        FsHandle Handle,
        IReadOnlyList<string> Source,
        IReadOnlyList<string>? Destination,
        IReadOnlyList<DirectoryEntry> Entries)
    {
        /// <summary>
        ///     Gets or sets the index of the next entry to look at.
        /// </summary>
        public int Next { get; set; }
    }
}

/// <summary>
///     Why a real path has, or has no, key below a root (<see cref="DenyRules.TryGetSegmentsBelow"/>).
/// </summary>
internal enum BelowStatus
{
    /// <summary>The path has a key.</summary>
    Key,

    /// <summary>The path cannot be read, or is shorter than the root: it cannot be proved free of denied names.</summary>
    Unreadable,

    /// <summary>A segment has no Unicode normalization form (an unpaired surrogate or U+FFFE): it cannot be matched.</summary>
    Unnormalizable,
}
