namespace DemaConsulting.FileScope;

/// <summary>
///     The handle-based, loop-safe walk of one folder tree for a pattern list, deciding every folder it enters and every
///     file it selects through the scope's policy walker.
/// </summary>
/// <remarks>
///     <para>
///         The walk holds an open handle for each folder on its way and never expands a path as text to open anything:
///         a folder is listed through its held handle, and each listed name is opened relative to that handle without
///         following a link (<see cref="PathWalker.OpenChild"/>), then decided on the opened handle as a path walk decides
///         on its end. A name swapped for a link after the listing is therefore met as a link, and a folder swapped
///         elsewhere cannot redirect the walk. Links found while walking are entered only with
///         <see cref="GlobOptions.FollowLinks"/> or when a pattern spells their name literally (decision C2), and only
///         through the scope's link mode: followed by the operating system in the follow mode, walked from a held root in
///         the within mode, refused in the block mode. Every folder entered is recorded in a <see cref="VisitedSet"/>, so
///         cycles and aliases are entered once. In the contained modes a folder or file on another mount than the
///         folder it was listed in (a bind mount or another volume mounted inside a root) is refused by the policy walker
///         with <see cref="PathFault.MountCrossing"/> and reported as a <see cref="PathDiagnosticKind.Refused"/>
///         diagnostic; a refused folder is never listed, so nothing below it is reported or matched.
///     </para>
///     <para>
///         The walk is depth-first with an explicit stack, so deep trees cannot overflow the call stack and only one open
///         handle per level is held. Errors are reported per entry in the <see cref="WalkReport"/> and the walk goes on:
///         a result is never silently short. One instance serves one call; it is not thread-safe.
///     </para>
/// </remarks>
internal sealed class TreeWalker
{
    /// <summary>The scope's policy walker.</summary>
    private readonly PathWalker _walker;

    /// <summary>The anchored pattern list.</summary>
    private readonly ListMatcher _matcher;

    /// <summary>The options of the call.</summary>
    private readonly GlobOptions _options;

    /// <summary>The folders entered during the call.</summary>
    private readonly VisitedSet _visited;

    /// <summary>Where matches and diagnostics are recorded.</summary>
    private readonly WalkReport _report;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TreeWalker"/> class.
    /// </summary>
    /// <param name="walker">The scope's policy walker.</param>
    /// <param name="matcher">The pattern list anchored at the scope's base folder.</param>
    /// <param name="options">The options of the call.</param>
    /// <param name="visited">The folders entered during the call, shared by every walk of the call.</param>
    /// <param name="report">Where matches and diagnostics are recorded.</param>
    public TreeWalker(PathWalker walker, ListMatcher matcher, GlobOptions options, VisitedSet visited, WalkReport report)
    {
        _walker = walker;
        _matcher = matcher;
        _options = options;
        _visited = visited;
        _report = report;
    }

    /// <summary>
    ///     Gets a value indicating whether the scope is contained (within or block mode).
    /// </summary>
    private bool Contained => _walker.Roots.IsContained;

    /// <summary>
    ///     Walks the tree below a literal base.
    /// </summary>
    /// <remarks>
    ///     The base is opened as a path through the scope (<see cref="PathWalker.TryOpen"/>), so it is entered even when it
    ///     is a link, subject to the link mode (FileScope-Traversal-ExplicitRoots). A missing base selects nothing and is
    ///     not reported here (the pattern reports <see cref="PathDiagnosticKind.NoMatch"/>); any other refusal is reported.
    /// </remarks>
    /// <param name="start">The fully qualified literal base.</param>
    /// <returns>
    ///     False when the base was refused or could not be opened (already reported); true when it was walked or does not
    ///     exist.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="start"/> is null.</exception>
    public bool Walk(ResolvedPath start)
    {
        ArgumentNullException.ThrowIfNull(start);
        var display = _report.Display(start);
        WalkResult opened;
        try
        {
            opened = _walker.TryOpen(display, OpenIntent.ReadFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _report.Unreadable(display, ex);
            return false;
        }

        if (!opened.Decision.IsAllowed)
        {
            ReportRefusal(display, opened.Decision);
            return opened.Decision.Fault == PathFault.NotFound;
        }

        // The root a contained walk is decided under; requested segments continue it name by name
        var mapped = Contained ? _walker.Roots.RootFor(start) : null;
        var origin = new Folder(start, PathKey.FromResolved(start), mapped?.Root, mapped?.Relative);
        var stack = new Stack<Frame>();
        try
        {
            Push(stack, opened, origin);
            while (stack.Count > 0)
            {
                Step(stack);
            }
        }
        finally
        {
            foreach (var frame in stack)
            {
                frame.Handle.Dispose();
            }
        }

        return true;
    }

    /// <summary>
    ///     Advances the walk by one entry of the folder on top of the stack, listing it first when needed.
    /// </summary>
    /// <param name="stack">The open folders, innermost on top.</param>
    private void Step(Stack<Frame> stack)
    {
        var frame = stack.Peek();
        if ((frame.Entries is null && !List(frame)) || frame.Index >= frame.Entries!.Count)
        {
            stack.Pop().Handle.Dispose();
            return;
        }

        var entry = frame.Entries[frame.Index++];
        if (!PathKey.TryPrepare(entry.Name, out _))
        {
            SkipUnnormalizable(frame.Folder, entry.Name);
            return;
        }

        var child = frame.Folder.Child(entry.Name, _walker.Roots.Rules);
        var display = _report.Display(child.Path);
        try
        {
            var entered = entry.Kind switch
            {
                EntryKind.Folder => VisitFolder(frame, entry.Name, child, display),
                EntryKind.File => VisitFile(frame, entry.Name, child, display),
                EntryKind.Link => VisitLink(frame, entry.Name, child, display),
                _ => null,
            };
            if (entered is not null)
            {
                stack.Push(entered);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _report.Unreadable(display, ex);
        }
    }

    /// <summary>
    ///     Passes over a listed entry whose name has no normalized form (an unpaired surrogate or U+FFFE, which NTFS can
    ///     store).
    /// </summary>
    /// <remarks>
    ///     Such a name cannot be matched in normalization form C, so no pattern selects it and it is neither selected nor
    ///     entered. When the scope has deny patterns, no pattern can be proved not to match it, so it is reported as refused
    ///     with <see cref="PathFault.Denied"/> (fail closed) and is never opened.
    /// </remarks>
    /// <param name="folder">The folder that holds the entry.</param>
    /// <param name="name">The entry's name.</param>
    private void SkipUnnormalizable(Folder folder, string name)
    {
        if (!_walker.Evaluator.HasDenyRules)
        {
            return;
        }

        var display = _report.Display(new ResolvedPath(folder.Path.Root, [.. folder.Path.Segments, name], _walker.Roots.Rules));
        _report.Refused(display, PathDecision.Refuse(PathFault.Denied, display, DenyRules.UnnormalizableHint));
    }

    /// <summary>
    ///     Lists a held folder and decides on the listing.
    /// </summary>
    /// <param name="frame">The folder.</param>
    /// <returns>True when the folder was listed and its entries are ready in ordinal order.</returns>
    private bool List(Frame frame)
    {
        var display = _report.Display(frame.Folder.Path);
        IReadOnlyList<DirectoryEntry> names;
        try
        {
            names = _walker.Roots.Primitives.ListNames(frame.Handle);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _report.Unreadable(display, ex);
            return false;
        }

        // An entry classified on another file system reached a mount without a locality decision
        var listed = _walker.Evaluator.CheckListing(names.Any(entry => entry.OtherFileSystem), display);
        if (!listed.IsAllowed)
        {
            _report.Refused(display, listed);
            return false;
        }

        _report.MarkReduced(listed.ReducedGuarantees);
        frame.Entries = [.. names.OrderBy(entry => entry.Name, StringComparer.Ordinal)];
        return true;
    }

    /// <summary>
    ///     Enters a listed folder when something below it could be selected.
    /// </summary>
    /// <param name="frame">The held parent folder.</param>
    /// <param name="name">The folder's name.</param>
    /// <param name="child">The folder's path.</param>
    /// <param name="display">The folder's path as reported.</param>
    /// <returns>The frame to push, or <see langword="null"/>.</returns>
    private Frame? VisitFolder(Frame frame, string name, Folder child, string display)
    {
        // Prune before opening anything: an excluded or unreachable folder is never listed
        var descent = _matcher.Below(child.Key, _options.MaxDepth);
        if (descent != Descent.Enter)
        {
            if (descent == Descent.DepthLimited)
            {
                _report.DepthLimited(display, _options.MaxDepth!.Value);
            }

            return null;
        }

        var (status, result) = _walker.OpenChild(frame.Handle, child.Root, child.Requested ?? [], name, OpenIntent.ReadFolder, display);
        if (status == ChildStatus.Link)
        {
            // Swapped for a link after the listing: a link is entered only as a link
            return VisitLink(frame, name, child, display);
        }

        if (!result.Decision.IsAllowed)
        {
            ReportRefusal(display, result.Decision);
            return null;
        }

        return Enter(result, child, display);
    }

    /// <summary>
    ///     Selects a listed file when the list selects its path, deciding on the opened file in the contained modes.
    /// </summary>
    /// <param name="frame">The held parent folder.</param>
    /// <param name="name">The file's name.</param>
    /// <param name="child">The file's path.</param>
    /// <param name="display">The file's path as reported.</param>
    /// <returns>Always <see langword="null"/>: a file is not entered.</returns>
    private Frame? VisitFile(Frame frame, string name, Folder child, string display)
    {
        var decision = _matcher.Decide(child.Key);
        if (!decision.Selected)
        {
            RecordExclusion(child.Path, decision);
            return null;
        }

        // The follow mode has no boundary: the listing's kind suffices and nothing is opened
        if (!Contained)
        {
            _report.Match(child.Path, decision.Entry, reduced: false);
            return null;
        }

        // The contained modes decide on the opened file: hard links, removed names, locality, and containment
        var (status, result) = _walker.OpenChild(frame.Handle, child.Root, child.Requested!, name, OpenIntent.Facts, display);
        if (status == ChildStatus.Link)
        {
            return VisitLink(frame, name, child, display);
        }

        if (!result.Decision.IsAllowed)
        {
            ReportRefusal(display, result.Decision);
            return null;
        }

        var kind = result.Facts!.Kind;
        result.Handle!.Dispose();
        if (kind == EntryKind.File)
        {
            _report.Match(child.Path, decision.Entry, result.Decision.ReducedGuarantees);
        }

        return null;
    }

    /// <summary>
    ///     Handles a link found while walking: selected as a file when its target is a file it may reach, entered as a
    ///     folder only when links are followed or a pattern names it, and otherwise reported.
    /// </summary>
    /// <param name="frame">The held parent folder.</param>
    /// <param name="name">The link's name.</param>
    /// <param name="child">The link's path.</param>
    /// <param name="display">The link's path as reported.</param>
    /// <returns>The frame of the entered target folder, or <see langword="null"/>.</returns>
    private Frame? VisitLink(Frame frame, string name, Folder child, string display)
    {
        // A link matters only when its path is selected or something below it could be
        var decision = _matcher.Decide(child.Key);
        var descent = _matcher.Below(child.Key, _options.MaxDepth);
        var wanted = _options.FollowLinks || _matcher.NamesLiteralSegment(frame.Folder.Key, name);
        var enter = descent == Descent.Enter && wanted;
        if (!decision.Selected)
        {
            RecordExclusion(child.Path, decision);
            if (!enter)
            {
                ReportNotEntered(display, descent, wanted);
                return null;
            }
        }

        // The block mode refuses every link it meets; the link is the entry the walk reports
        var link = _walker.Evaluator.CheckLink(display, display);
        if (!link.IsAllowed)
        {
            _report.Refused(display, link);
            return null;
        }

        // Resolve the target through the link mode, deciding on it as a path walk does
        var target = Resolve(child, OpenIntent.Facts, display);
        if (!target.Decision.IsAllowed)
        {
            _report.Refused(display, target.Decision);
            return null;
        }

        var kind = target.Facts!.Kind;
        target.Handle!.Dispose();
        _report.MarkReduced(target.Decision.ReducedGuarantees);
        if (kind == EntryKind.File && decision.Selected)
        {
            _report.Match(child.Path, decision.Entry, target.Decision.ReducedGuarantees);
            return null;
        }

        if (kind != EntryKind.Folder || !enter)
        {
            if (kind == EntryKind.Folder)
            {
                ReportNotEntered(display, descent, wanted);
            }

            return null;
        }

        var folder = Resolve(child, OpenIntent.ReadFolder, display);
        if (!folder.Decision.IsAllowed)
        {
            _report.Refused(display, folder.Decision);
            return null;
        }

        return Enter(folder, child, display);
    }

    /// <summary>
    ///     Resolves a link's target through the scope's link mode.
    /// </summary>
    /// <param name="child">The link's path.</param>
    /// <param name="intent">What will be done with the target.</param>
    /// <param name="display">The link's path as reported.</param>
    /// <returns>The decided target.</returns>
    private WalkResult Resolve(Folder child, OpenIntent intent, string display) =>
        Contained
            ? _walker.Resolve(child.Root!, child.Requested!, intent, display)
            : _walker.OpenFollowing(child.Path, intent, display);

    /// <summary>
    ///     Enters an opened folder unless it was entered before, recording any reduced guarantee of its decision.
    /// </summary>
    /// <param name="opened">The allowed, opened folder.</param>
    /// <param name="folder">The folder's path.</param>
    /// <param name="display">The folder's path as reported.</param>
    /// <returns>The frame to push, or <see langword="null"/> for a folder already visited (its handle is closed).</returns>
    private Frame? Enter(WalkResult opened, Folder folder, string display)
    {
        _report.MarkReduced(opened.Decision.ReducedGuarantees);
        if (!_visited.TryEnter(opened.Facts!.Identity))
        {
            opened.Handle!.Dispose();
            _report.CycleSkipped(display);
            return null;
        }

        return new Frame(opened.Handle!, folder);
    }

    /// <summary>
    ///     Pushes the base folder.
    /// </summary>
    /// <param name="stack">The stack.</param>
    /// <param name="opened">The opened base.</param>
    /// <param name="folder">The base's path.</param>
    private void Push(Stack<Frame> stack, WalkResult opened, Folder folder)
    {
        var frame = Enter(opened, folder, _report.Display(folder.Path));
        if (frame is not null)
        {
            stack.Push(frame);
        }
    }

    /// <summary>
    ///     Reports a refusal, except a missing entry, which simply no longer exists.
    /// </summary>
    /// <param name="display">The path as reported.</param>
    /// <param name="decision">The refusal.</param>
    private void ReportRefusal(string display, PathDecision decision)
    {
        if (decision.Fault != PathFault.NotFound)
        {
            _report.Refused(display, decision);
        }
    }

    /// <summary>
    ///     Reports a link that was not entered: beyond the depth limit when it would have been followed, otherwise as not
    ///     entered when anything below it could have been selected.
    /// </summary>
    /// <param name="display">The link's path as reported.</param>
    /// <param name="descent">Whether something below the link could be selected.</param>
    /// <param name="wanted">True when links are followed or a pattern names the link.</param>
    private void ReportNotEntered(string display, Descent descent, bool wanted)
    {
        if (descent == Descent.DepthLimited && wanted)
        {
            _report.DepthLimited(display, _options.MaxDepth!.Value);
        }
        else if (descent != Descent.None)
        {
            _report.LinkNotEntered(display);
        }
    }

    /// <summary>
    ///     Counts a file an exclusion removed.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="decision">The list's decision on it.</param>
    private void RecordExclusion(ResolvedPath path, ListDecision decision)
    {
        if (decision.Entry >= 0 && _matcher.Entries[decision.Entry].Exclude)
        {
            _report.Excluded(path, decision.Entry);
        }
    }

    /// <summary>
    ///     A folder's lexical path, its matching key, and, in the contained modes, the root it is decided under with its
    ///     requested segments below that root.
    /// </summary>
    /// <param name="Path">The fully qualified path, spelled as listed.</param>
    /// <param name="Key">The matching key of the path.</param>
    /// <param name="Root">The root a contained decision is made under, or <see langword="null"/> in the follow mode.</param>
    /// <param name="Requested">The segments below <paramref name="Root"/>, or <see langword="null"/> in the follow mode.</param>
    private sealed record Folder(ResolvedPath Path, PathKey Key, HeldRoot? Root, IReadOnlyList<string>? Requested)
    {
        /// <summary>
        ///     Returns the path of a child of this folder.
        /// </summary>
        /// <param name="name">The child's name.</param>
        /// <param name="rules">The lexical rules.</param>
        /// <returns>The child's path.</returns>
        public Folder Child(string name, PathRules rules) => new(
            new ResolvedPath(Path.Root, [.. Path.Segments, name], rules),
            Key.Child(name),
            Root,
            Requested is null ? null : [.. Requested, name]);
    }

    /// <summary>
    ///     One open folder of the walk and the position in its listing.
    /// </summary>
    /// <param name="Handle">The held folder handle, owned by the frame.</param>
    /// <param name="Folder">The folder's path.</param>
    private sealed record Frame(FsHandle Handle, Folder Folder)
    {
        /// <summary>
        ///     Gets or sets the folder's entries in ordinal order, once listed.
        /// </summary>
        public IReadOnlyList<DirectoryEntry>? Entries { get; set; }

        /// <summary>
        ///     Gets or sets the index of the next entry to visit.
        /// </summary>
        public int Index { get; set; }
    }
}

/// <summary>
///     What the walks of one glob found: matches, exclusions, missing literals, diagnostics, and whether any decision ran
///     with reduced guarantees.
/// </summary>
/// <remarks>
///     Matches are kept once per full path with <see cref="PathIdentity.Comparer"/>, so a file reached by two patterns
///     or two bases is reported once. Diagnostic paths are forward-slash paths relative to the scope's base folder, or
///     full paths when outside it, so messages read the same on every operating system. One instance serves one call; it
///     is not thread-safe.
/// </remarks>
internal sealed class WalkReport
{
    /// <summary>The scope's base folder, resolved.</summary>
    private readonly ResolvedPath _base;

    /// <summary>The identity comparison of path segments.</summary>
    private readonly StringComparer _identity = PathIdentity.Comparer;

    /// <summary>
    ///     Initializes a new instance of the <see cref="WalkReport"/> class.
    /// </summary>
    /// <param name="baseDirectory">The scope's fully qualified base folder.</param>
    /// <param name="rules">The lexical rules.</param>
    public WalkReport(string baseDirectory, PathRules rules) => _base = FsPath.Resolve(baseDirectory, ".", rules);

    /// <summary>
    ///     Gets the matches by full path, with the index of the deciding entry.
    /// </summary>
    public Dictionary<string, (ResolvedPath Path, int Entry)> Matches { get; } = new(PathIdentity.Comparer);

    /// <summary>
    ///     Gets the files removed by an exclusion, by full path, with the index of the exclusion.
    /// </summary>
    public Dictionary<string, int> Exclusions { get; } = new(PathIdentity.Comparer);

    /// <summary>
    ///     Gets the wildcard-free patterns whose path does not exist, as written.
    /// </summary>
    public List<string> MissingLiterals { get; } = [];

    /// <summary>
    ///     Gets the diagnostics in the order found.
    /// </summary>
    public List<PathDiagnostic> Diagnostics { get; } = [];

    /// <summary>
    ///     Gets a value indicating whether any decision ran with reduced guarantees.
    /// </summary>
    public bool Reduced { get; private set; }

    /// <summary>
    ///     Returns the reported form of a path: relative to the base folder with forward slashes ('.' for the base folder
    ///     itself), or the full path with forward slashes when outside it.
    /// </summary>
    /// <param name="path">The fully qualified path.</param>
    /// <returns>The reported path.</returns>
    public string Display(ResolvedPath path)
    {
        var under = string.Equals(path.Root, _base.Root, StringComparison.OrdinalIgnoreCase) &&
                    path.Segments.Count >= _base.Segments.Count &&
                    _base.Segments.Select((segment, index) => _identity.Equals(segment, path.Segments[index])).All(equal => equal);
        if (!under)
        {
            return FsPath.ToForwardSlashes(path.Text, path.Rules);
        }

        var relative = string.Join('/', path.Segments.Skip(_base.Segments.Count));
        return relative.Length == 0 ? "." : relative;
    }

    /// <summary>
    ///     Records a selected file; a file already selected is kept once.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="entry">The index of the deciding include.</param>
    /// <param name="reduced">True when the decision on the file ran with reduced guarantees.</param>
    public void Match(ResolvedPath path, int entry, bool reduced)
    {
        MarkReduced(reduced);
        Matches.TryAdd(path.Text, (path, entry));
    }

    /// <summary>
    ///     Records a file an exclusion removed.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="entry">The index of the exclusion.</param>
    public void Excluded(ResolvedPath path, int entry) => Exclusions.TryAdd(path.Text, entry);

    /// <summary>
    ///     Records that a decision ran with reduced guarantees.
    /// </summary>
    /// <param name="reduced">True when it did.</param>
    public void MarkReduced(bool reduced) => Reduced |= reduced;

    /// <summary>
    ///     Records a wildcard-free pattern whose path does not exist.
    /// </summary>
    /// <param name="pattern">The pattern as written.</param>
    public void MissingLiteral(string pattern)
    {
        MissingLiterals.Add(pattern);
        Add(PathDiagnosticKind.MissingLiteral, pattern, PathMessages.Format(PathFault.NotFound, pattern, null), PathFault.NotFound);
    }

    /// <summary>
    ///     Records a pattern that selected nothing.
    /// </summary>
    /// <param name="pattern">The pattern as written.</param>
    public void NoMatch(string pattern) =>
        Add(PathDiagnosticKind.NoMatch, pattern, PathMessages.Format(PathFault.NoMatch, pattern, null), PathFault.None);

    /// <summary>
    ///     Records a refusal by the scope.
    /// </summary>
    /// <param name="display">The path as reported.</param>
    /// <param name="decision">The refusal; its message names the path.</param>
    public void Refused(string display, PathDecision decision) =>
        Add(PathDiagnosticKind.Refused, display, decision.Message, decision.Fault);

    /// <summary>
    ///     Records an entry that could not be opened or listed.
    /// </summary>
    /// <param name="display">The path as reported.</param>
    /// <param name="error">The operating-system error.</param>
    public void Unreadable(string display, Exception error) => Add(
        PathDiagnosticKind.Unreadable,
        display,
        $"Path {PathMessages.Quote(display)} could not be read: {PathMessages.OneLine(error.Message).TrimEnd('.', ' ')}.",
        PathFault.None);

    /// <summary>
    ///     Records a link that was not entered.
    /// </summary>
    /// <param name="display">The link's path as reported.</param>
    public void LinkNotEntered(string display) => Add(
        PathDiagnosticKind.LinkNotEntered,
        display,
        $"The link {PathMessages.Quote(display)} was not entered; links found during a walk are followed only with FollowLinks.",
        PathFault.None);

    /// <summary>
    ///     Records a folder that was not entered because it was already visited.
    /// </summary>
    /// <param name="display">The folder's path as reported.</param>
    public void CycleSkipped(string display) => Add(
        PathDiagnosticKind.CycleSkipped,
        display,
        $"The folder {PathMessages.Quote(display)} was not entered again; it was already visited.",
        PathFault.None);

    /// <summary>
    ///     Records a folder that was not entered because of the depth limit.
    /// </summary>
    /// <param name="display">The folder's path as reported.</param>
    /// <param name="limit">The depth limit.</param>
    public void DepthLimited(string display, int limit) => Add(
        PathDiagnosticKind.DepthLimited,
        display,
        $"The folder {PathMessages.Quote(display)} was not entered; it is deeper than the depth limit of {limit}.",
        PathFault.None);

    /// <summary>
    ///     Adds a diagnostic.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="path">The path or pattern.</param>
    /// <param name="message">The message.</param>
    /// <param name="fault">The fault.</param>
    private void Add(PathDiagnosticKind kind, string path, string message, PathFault fault) =>
        Diagnostics.Add(new PathDiagnostic(kind, path, message) { Fault = fault });
}
