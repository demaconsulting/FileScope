using System.Text;
using DemaConsulting.FileScope.SecurityMatrix;

namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     What one scenario did at one level: the decision of the library and the observable effect read back from the
///     tree, so the hue of a cell of the security matrix is a tested claim.
/// </summary>
/// <param name="Allowed">True when the operation was allowed.</param>
/// <param name="Config">True when the scope could not be created because the level takes no roots.</param>
/// <param name="Fault">The fault name of a refusal or a configuration error; empty when allowed.</param>
/// <param name="Effect">The effect of an allowed operation, read from the tree; empty for a refusal.</param>
/// <param name="Problem">What broke an invariant of the scenario (a refusal that changed something), or null.</param>
internal sealed record Observation(bool Allowed, bool Config, string Fault, string Effect, string? Problem)
{
    /// <summary>
    ///     Describes the observation the way a cell of the matrix does.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString()
    {
        string what;
        if (Config)
        {
            what = "config " + Fault;
        }
        else if (Allowed)
        {
            what = "allow " + Effect;
        }
        else
        {
            what = "refuse " + Fault;
        }

        return Problem is null ? what : what + " [" + Problem + "]";
    }
}

/// <summary>
///     Where the base folder of a scope and the files of a scenario lie, in volumes.
/// </summary>
internal enum Placement
{
    /// <summary>Everything is on one volume: the base folder is the root of the tree, as the matrix says.</summary>
    SameVolume,

    /// <summary>The base folder is on another volume than the files, which are named by their real paths.</summary>
    BaseElsewhere,

    /// <summary>The base folder is on the first volume and the files and the roots are named on the other one.</summary>
    FileElsewhere,
}

/// <summary>
///     Builds the fixture of a scenario of the security matrix, runs its operation through the public API of a real
///     scope, and reads the effect back from the tree.
/// </summary>
internal static class SecurityMatrixExecutor
{
    /// <summary>The form of a read that goes through the resolver entry point, <c>Scope.TryOpen</c>.</summary>
    public const int ResolverForm = 2;

    /// <summary>The contents the fixtures use.</summary>
    private const string Original = "ORIG";

    /// <summary>The content every write puts.</summary>
    private const string Replacement = "NEW";

    /// <summary>
    ///     Tells how many forms of the same operation a scenario runs: every write form of the public API must agree.
    /// </summary>
    /// <param name="op">The operation.</param>
    /// <returns>The number of forms.</returns>
    public static int Forms(string? op) => op switch
    {
        "write" => 5,

        // TryReadAllText, TryOpenRead, and the resolver entry point (TryOpen): every way to read must agree
        "read" => 3,
        _ => 1,
    };

    /// <summary>
    ///     Runs a scenario at a level in a fresh tree.
    /// </summary>
    /// <param name="scenario">The scenario, complete.</param>
    /// <param name="level">The level.</param>
    /// <param name="options">The options of the scope.</param>
    /// <param name="form">The form of the operation, from 0 to <see cref="Forms"/> minus one.</param>
    /// <param name="placement">Where the base folder of the scope and the files of the scenario lie, in volumes.</param>
    /// <returns>The observation.</returns>
    public static Observation Run(ScenarioSpec scenario, LinkMode level, IReadOnlyList<string> options, int form, Placement placement = Placement.SameVolume)
    {
        using var fixture = Fixture.Build(scenario);
        fixture.Placement = placement;
        scenario.Path = fixture.Rewrite(scenario.Path);
        var before = Snapshot.Take(fixture);

        Scope scope;
        try
        {
            scope = fixture.Open(level, options, scenario.Op == "create-scope");
        }
        catch (PathException ex)
        {
            return Failed(ex.Fault, before, fixture);
        }
        catch (PathAccessException ex)
        {
            return Failed(ex.Fault, before, fixture);
        }

        using (scope)
        {
            var outcome = Operate(scope, scenario, form);
            var after = Snapshot.Take(fixture);
            if (!outcome.Decision.IsAllowed)
            {
                var problem = Snapshot.Difference(before, after) ?? (outcome.PredicateRan ? "the predicate ran" : null);
                return new Observation(false, false, outcome.Decision.Fault.ToString(), string.Empty, problem);
            }

            var effect = Classify(fixture, scenario, outcome, before, after);
            return new Observation(true, false, string.Empty, effect, null);
        }
    }

    /// <summary>
    ///     Reports the refusal of the scope itself: a configuration error at a level that takes no roots, any other
    ///     fault as a decision.
    /// </summary>
    /// <param name="fault">The fault.</param>
    /// <param name="before">The tree before the attempt.</param>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The observation.</returns>
    private static Observation Failed(PathFault fault, SortedDictionary<string, string> before, Fixture fixture) =>
        new(false, fault == PathFault.InvalidOption, fault.ToString(), string.Empty, Snapshot.Difference(before, Snapshot.Take(fixture)));

    /// <summary>
    ///     What one call did, as far as the classification needs it.
    /// </summary>
    /// <param name="Decision">The decision.</param>
    /// <param name="Text">The text read, or null.</param>
    /// <param name="Created">The created flag of a folder creation.</param>
    /// <param name="Deleted">The deleted flag of a conditional deletion.</param>
    /// <param name="PredicateRan">True when the predicate of a conditional deletion ran.</param>
    /// <param name="Listed">The names and kinds a listing returned, or null.</param>
    private sealed record Outcome(
        PathDecision Decision,
        string? Text,
        bool Created,
        bool Deleted,
        bool PredicateRan,
        IReadOnlyList<(string Name, EntryKind Kind)>? Listed = null);

    /// <summary>
    ///     Runs the operation of a scenario once.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="s">The scenario.</param>
    /// <param name="form">The form of the operation.</param>
    /// <returns>What happened.</returns>
    private static Outcome Operate(Scope scope, ScenarioSpec s, int form)
    {
        var path = s.Path!;
        var bytes = Encoding.UTF8.GetBytes(Replacement);
        PathDecision decision;
        string? text = null;
        var created = false;
        var deleted = false;
        var ran = false;
        IReadOnlyList<(string Name, EntryKind Kind)>? names = null;
        switch (s.Op)
        {
            case "read" when form == 0:
                scope.TryReadAllText(path, out text, out decision);
                break;
            case "read" when form == ResolverForm:
                // The resolver entry point: a reference from the root, which must decide as the path does
                if (scope.TryOpen(path, ContentLocation.Root, out var resource, out decision))
                {
                    using (resource)
                    {
                        using var reader = new StreamReader(resource.Stream);
                        text = reader.ReadToEnd();
                    }
                }

                break;
            case "read":
                if (scope.TryOpenRead(path, out var file, out decision))
                {
                    using (file)
                    {
                        using var reader = new StreamReader(file.Stream);
                        text = reader.ReadToEnd();
                    }
                }

                break;
            case "write":
                decision = Write(scope, path, bytes, form);
                break;
            case "create-new":
                if (scope.TryCreateNew(path, out var stream, out decision))
                {
                    using (stream)
                    {
                        stream.Write(bytes);
                    }
                }

                break;
            case "create-folder":
                scope.TryCreateFolder(path, out created, out decision);
                break;
            case "delete":
                scope.TryDelete(path, out decision);
                break;
            case "delete-tree":
                scope.TryDeleteTree(path, out decision);
                break;
            case "delete-if":
                scope.TryDeleteIf(path, _ => ran = true, out deleted, out decision);
                break;
            case "delete-empty":
                scope.TryDeleteEmptyFolder(path, out decision);
                break;
            case "move":
                scope.TryMove(path, s.To!, s.Overwrite ?? false, out decision);
                break;
            case "list":
                if (scope.TryList(path, out var listing, out decision))
                {
                    names = [.. listing.Select(entry => (entry.Name, entry.Kind))];
                }

                break;
            case "info":
                scope.TryGetInfo(path, out _, out decision);
                break;
            case "real-path":
                scope.TryGetRealPath(path, out _, out decision);
                break;
            case "create-scope":
                decision = new PathDecision(true, PathFault.None, path, string.Empty, null);
                break;
            default:
                throw new InvalidOperationException($"the executor has no operation '{s.Op}'");
        }

        return new Outcome(decision, text, created, deleted, ran, names);
    }

    /// <summary>
    ///     Writes through one of the five forms of the public API.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path as written.</param>
    /// <param name="bytes">The content.</param>
    /// <param name="form">The form, from 0 to 4.</param>
    /// <returns>The decision.</returns>
    private static PathDecision Write(Scope scope, string path, byte[] bytes, int form)
    {
        PathDecision decision;
        switch (form)
        {
            case 0:
                scope.TryWriteAllText(path, Replacement, out decision);
                break;
            case 1:
                scope.TryWriteFile(path, bytes, out decision);
                break;
            case 2:
                scope.TryWrite(path, s => s.Write(bytes), out decision);
                break;
            case 3:
                if (scope.TryOpenWriteAtomic(path, out var atomic, out decision))
                {
                    using (atomic)
                    {
                        atomic.Write(bytes);
                        atomic.Commit();
                    }
                }

                break;
            default:
                if (scope.TryCreateOrReplace(path, out var stream, out decision))
                {
                    using (stream)
                    {
                        stream.Write(bytes);
                    }
                }

                break;
        }

        return decision;
    }

    /// <summary>
    ///     Reads the effect of an allowed operation back from the tree.
    /// </summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The scenario.</param>
    /// <param name="o">What the call did.</param>
    /// <param name="before">The tree before.</param>
    /// <param name="after">The tree after.</param>
    /// <returns>The effect identifier of the matrix.</returns>
    private static string Classify(Fixture f, ScenarioSpec s, Outcome o, SortedDictionary<string, string> before, SortedDictionary<string, string> after)
    {
        if (o.Decision.ReducedGuarantees)
        {
            return "reduced";
        }

        var added = after.Keys.Except(before.Keys).ToList();
        var removed = before.Keys.Except(after.Keys).ToList();
        var modified = after.Where(p => before.TryGetValue(p.Key, out var old) && old != p.Value).Select(p => p.Key).ToList();
        var outside = added.Concat(removed).Concat(modified).Any(k => k.StartsWith("outside/", StringComparison.Ordinal) || k.StartsWith("other/", StringComparison.Ordinal));
        var final = s.Final;
        switch (s.Op)
        {
            case "read":
                return ClassifyRead(f, final, o);
            case "info" or "real-path":
                return "allowed";
            case "list":
                return ClassifyListing(f, s, o, before);
            case "create-scope":
                return "scope-created";
            case "create-folder":
                return ClassifyFolder(o, added, modified);
        }

        if (outside && s.Op is not ("write" or "move"))
        {
            return "landed-outside";
        }

        // The effect of a write or a move is read from the tree itself: the source, the destination, the target of a link
        switch (s.Op)
        {
            case "write":
                return MatrixEffects.ClassifyWrite(before, after, f.FinalKey ?? f.KeyOf(s.Path!), f.Tree.Base, f.PlantedHardLinks, Replacement);
            case "create-new":
                return added.Count > 0 ? "created" : "unchanged";
            case "delete" or "delete-tree" or "delete-empty" or "delete-if":
                return ClassifyDelete(f, s, o, before, after);
            case "move":
                return MatrixEffects.ClassifyMove(before, after, f.FinalKey ?? f.KeyOf(s.Path!), f.KeyOf(s.To!), f.PlantedHardLinks);
            default:
                return "unclassified";
        }
    }

    /// <summary>
    ///     Reads the effect of an allowed listing: the names and kinds listed are the entries of the real folder.
    /// </summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The scenario.</param>
    /// <param name="o">What the call did.</param>
    /// <param name="before">The tree before.</param>
    /// <returns>The effect identifier, or the disagreement.</returns>
    private static string ClassifyListing(Fixture f, ScenarioSpec s, Outcome o, SortedDictionary<string, string> before) =>
        o.Listed is null
            ? MatrixEffects.WrongListingPrefix + "an allowed listing returned no entries"
            : MatrixEffects.ClassifyList(o.Listed, before, f.FinalKey ?? f.KeyOf(s.Path!), f.Tree.Base);

    /// <summary>
    ///     Reads the effect of an allowed read: the text must be the content of the entry the path leads to.
    /// </summary>
    /// <param name="f">The fixture.</param>
    /// <param name="final">The entry at the final name.</param>
    /// <param name="o">What the call did.</param>
    /// <returns>The effect identifier.</returns>
    private static string ClassifyRead(Fixture f, string? final, Outcome o)
    {
        if (o.Text is null || (f.ExpectedText is not null && o.Text != f.ExpectedText))
        {
            return "wrong-content";
        }

        return Fixture.IsLink(final) ? "followed" : "allowed";
    }

    /// <summary>
    ///     Reads the effect of an allowed folder creation.
    /// </summary>
    /// <param name="o">What the call did.</param>
    /// <param name="added">The entries that appeared.</param>
    /// <param name="modified">The entries that changed.</param>
    /// <returns>The effect identifier.</returns>
    private static string ClassifyFolder(Outcome o, List<string> added, List<string> modified)
    {
        if (o.Created)
        {
            return added.Count > 0 ? "created" : "created-nothing";
        }

        return added.Count == 0 && modified.Count == 0 ? "exists-nothing-done" : "changed";
    }

    /// <summary>
    ///     Reads the effect of an allowed deletion.
    /// </summary>
    /// <param name="f">The fixture.</param>
    /// <param name="s">The scenario.</param>
    /// <param name="o">What the call did.</param>
    /// <param name="before">The tree before.</param>
    /// <param name="after">The tree after.</param>
    /// <returns>The effect identifier of the matrix, or the disagreement.</returns>
    private static string ClassifyDelete(Fixture f, ScenarioSpec s, Outcome o, SortedDictionary<string, string> before, SortedDictionary<string, string> after)
    {
        // Read from the tree itself: what the entry was (a link or not) comes from the tree before, never from the fixture
        var effect = MatrixEffects.ClassifyDelete(before, after, f.FinalKey ?? f.KeyOf(s.Path!));
        return s.Op == "delete-if" && !o.Deleted && effect != MatrixEffects.Unchanged
            ? MatrixEffects.WrongEffectPrefix + "the call reported nothing deleted but the tree changed"
            : effect;
    }

    /// <summary>
    ///     The fixture of one scenario: a tree, the scope's roots and primitives, and the paths to use.
    /// </summary>
    internal sealed class Fixture : IDisposable
    {
        /// <summary>Gets the tree.</summary>
        public TestTree Tree { get; } = new();

        /// <summary>Gets or sets the roots of a scope opened over several roots, or null for the single root.</summary>
        public List<string>? Roots { get; set; }

        /// <summary>Gets or sets the primitives, or null for the platform primitives.</summary>
        public IFileSystemPrimitives? Primitives { get; set; }

        /// <summary>Gets or sets the folder on another volume, or null.</summary>
        public string? OtherFolder { get; set; }

        /// <summary>Gets or sets where the base folder of the scope and the files of the scenario lie, in volumes.</summary>
        public Placement Placement { get; set; }

        /// <summary>The folder on the other volume that is the base of the scope, created once, or null.</summary>
        private string? _otherBase;

        /// <summary>Gets or sets the key of the final name in a snapshot, or null.</summary>
        public string? FinalKey { get; set; }

        /// <summary>Gets the keys of the entries the fixture made hard links, a fact of the tree before the call.</summary>
        public HashSet<string> PlantedHardLinks { get; } = new(StringComparer.Ordinal);

        /// <summary>
        ///     Gives the key in a snapshot of a path of the scenario, as written (a root-relative or an absolute path).
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>The key.</returns>
        public string KeyOf(string path) =>
            MatrixEffects.KeyOf(Tree.Base, Path.IsPathRooted(path) ? path : Path.Join(Tree.Root, path));

        /// <summary>Gets or sets the text a read of the final name returns, or null when it is not known.</summary>
        public string? ExpectedText { get; set; }

        /// <summary>
        ///     Tells whether an entry kind is a link of any kind.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <returns>True for a file link, a folder link, or a dangling link.</returns>
        public static bool IsLink(string? kind) =>
            kind is "link-in" or "link-out" or "link-ro" or "link-hard" or "dangling-parent" or "dangling-no-parent" or "folder-link-in" or "folder-link-out";

        /// <summary>
        ///     Builds the fixture of a scenario.
        /// </summary>
        /// <param name="s">The scenario.</param>
        /// <returns>The fixture, with the paths of the scenario set.</returns>
        public static Fixture Build(ScenarioSpec s)
        {
            var f = new Fixture();
            try
            {
                f.BuildCore(s);
                return f;
            }
            catch
            {
                f.Dispose();
                throw;
            }
        }

        /// <summary>
        ///     Opens the scope of the scenario at a level.
        /// </summary>
        /// <param name="level">The level.</param>
        /// <param name="options">The options of the scope.</param>
        /// <param name="withRoots">True when the roots are given at every level (the scenario creates the scope).</param>
        /// <returns>The scope; dispose it before the fixture.</returns>
        public Scope Open(LinkMode level, IReadOnlyList<string> options, bool withRoots)
        {
            var readOnly = options.Contains("read-only");
            var hard = options.Contains("allow-hard-links");
            var accept = options.Contains("accept-reduced");
            var baseFolder = BaseFolder();
            var contained = level != LinkMode.Follow || withRoots;
            if (Roots is not null && contained)
            {
                return Tree.OpenScopeRoots(level, [.. Roots.Select(Named)], Primitives, allowHardLinks: hard, readOnly: readOnly, baseDirectory: baseFolder, acceptReducedGuarantees: accept);
            }

            if (Placement == Placement.FileElsewhere && contained)
            {
                // The root is named on the volume where the files are named
                return Tree.OpenScopeRoots(level, [Named(Tree.Root)], Primitives, allowHardLinks: hard, readOnly: readOnly, baseDirectory: baseFolder, acceptReducedGuarantees: accept);
            }

            return Tree.OpenScope(
                level,
                Primitives,
                allowHardLinks: hard,
                acceptReducedGuarantees: accept,
                readOnly: readOnly,
                baseDirectory: baseFolder);
        }

        /// <summary>
        ///     Gives the base folder of the scope: the root of the tree, or a folder on the other volume.
        /// </summary>
        /// <returns>The folder.</returns>
        private string BaseFolder() =>
            Placement == Placement.BaseElsewhere ? _otherBase ??= CrossVolume.CreateBaseFolder() : Tree.Root;

        /// <summary>
        ///     Names a real path of the tree on the volume where the files of the scenario are named.
        /// </summary>
        /// <param name="realPath">The real path.</param>
        /// <returns>The path on the other drive for the file-elsewhere placement; otherwise the path as it is.</returns>
        private string Named(string realPath) =>
            Placement == Placement.FileElsewhere && CrossVolume.TrySpell(realPath, out var spelled) ? spelled : realPath;

        /// <summary>
        ///     Rewrites the path of a scenario for a placement across volumes: a path relative to the base folder becomes the
        ///     path of the same file in the tree, so the scope reaches it as a rooted path on another volume than its base
        ///     folder, and a file-elsewhere placement names it on the other drive. A path of the same volume is unchanged.
        /// </summary>
        /// <param name="path">The path as the scenario gives it, with its tokens expanded.</param>
        /// <returns>The path to pass to the scope.</returns>
        public string? Rewrite(string? path)
        {
            if (path is null || Placement == Placement.SameVolume)
            {
                return path;
            }

            return Named(Path.IsPathRooted(path) ? path : Path.Join(Tree.Root, path));
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Tree.Dispose();
            foreach (var folder in new[] { OtherFolder, _otherBase })
            {
                if (folder is not null && Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
        }

        /// <summary>
        ///     Builds the tree, the entries, and the paths.
        /// </summary>
        /// <param name="s">The scenario.</param>
        private void BuildCore(ScenarioSpec s)
        {
            File.WriteAllText(Tree.O("h.txt"), "HARD");
            Tree.Write("real.txt", "REAL");
            Tree.Write("real/keep.txt", "KEEP");
            BuildTree(s.Tree ?? "plain");

            var path = s.Path;
            var to = s.To;
            if (s.Final is not null || (s.Op == "move" && path is null))
            {
                (path, to) = Place(s, path, to);
            }

            s.Path = Expand(path ?? string.Empty);
            s.To = to is null ? null : Expand(to);
        }

        /// <summary>
        ///     Builds the entries of a named fixture.
        /// </summary>
        /// <param name="name">The name of the fixture.</param>
        private void BuildTree(string name)
        {
            var t = Tree;
            switch (name)
            {
                case "plain":
                    break;
                case "names":
                    t.Write("a.txt", "A");
                    t.Write("src.txt", "SRC");
                    t.Write("dst.txt", "DST");
                    t.Write("dir/inner.txt", "I");
                    t.Write("dir/sub/deep.txt", "D");
                    t.Folder("folder");
                    t.FolderLink("lnk-in", t.R("real"));
                    t.FolderLink("lnk-out", t.Outside);
                    break;
                case "mounts":
                    t.Write("one/f.txt", "F");
                    t.Folder("two");
                    t.FolderLink("one/lnk", t.R("one"));
                    Roots = [t.R("one"), t.R("two")];
                    Primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform()) { MapMountId = FaultInjectingPrimitives.OtherMountAt(t.R("two")) };
                    break;
                case "other-volume":
                    t.Write("one/f.txt", "F");
                    t.FolderLink("one/lnk", t.R("one"));
                    OtherFolder = SecondVolume.CreateFolder();
                    break;
                case "roots" or "roots-hard" or "roots-file-links":
                    t.Write("a.txt", "A");
                    t.Write("holder/inner/x.txt", "X");
                    t.Write("holder/other.txt", "H");
                    t.Write("sub/shared.txt", "SHARED");
                    t.Write("sub/other.txt", "OTHER");
                    t.Write("plain/f.txt", "PLAIN");
                    t.Write("plain/sub/deep/g.txt", "G");
                    t.Write("free/f.txt", "FREE");
                    t.FolderLink("free/lnk", t.Outside);
                    t.Write("deep/a/b/x.txt", "X");
                    t.FolderLink("deep/a/b/lnk", t.Outside);
                    t.Write("target-in/keep.txt", "KEEP");
                    t.Write("deep-in/y.txt", "Y");
                    t.FolderLink("deep-in/lnk", t.R("target-in"));
                    t.Folder("empty-root");
                    if (name == "roots-hard")
                    {
                        t.HardLink("hl-shared.txt", t.R("sub/shared.txt"));

                        // A tree that holds a hard-linked file: DeleteTree removes it as a name, whatever its link count
                        t.Write("hl-tree/a.txt", "A");
                        t.HardLink("hl-tree/b.txt", t.R("hl-tree/a.txt"));
                    }

                    if (name == "roots-file-links")
                    {
                        t.Write("free-file/f.txt", "FREE");
                        t.SymbolicLink("free-file/file-link", t.O("f.txt"));
                        t.Write("deep-file/a/b/x.txt", "X");
                        t.SymbolicLink("deep-file/a/b/file-link", t.O("secret.txt"));
                    }

                    Roots = [t.Root, t.R("holder/inner"), t.R("empty-root"), t.R("sub/shared.txt"), t.O("secret.txt")];
                    break;
                case "invalid-disk":
                    // Real entries that only a file system which keeps a lone surrogate in a name can hold (NTFS)
                    t.Write("docs/lone\uD800.txt", "LONE");
                    t.Write("docs/dir\uDC00/inner.txt", "INNER");
                    break;
                case "scope-nested-link-in":
                    t.FolderLink("shared", t.R("real"));
                    Roots = [t.Root, t.R("shared")];
                    break;
                case "scope-nested-link-out":
                    t.FolderLink("shared", t.Outside);
                    Roots = [t.Root, t.R("shared")];
                    break;
                case "file-root-only":
                    Roots = [t.O("secret.txt")];
                    break;
                case "root-on-network":
                    Primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform()) { MapLocality = (_, _) => FileSystemLocality.Unknown };
                    break;
                default:
                    throw new InvalidOperationException($"the executor has no fixture '{name}'");
            }
        }

        /// <summary>
        ///     Places the entries of the computed layout: the way to the final name, the final entry, and the destination
        ///     of a move.
        /// </summary>
        /// <param name="s">The scenario.</param>
        /// <param name="explicitPath">The path the scenario gives, or null.</param>
        /// <param name="explicitTo">The destination the scenario gives, or null.</param>
        /// <returns>The path and the destination to use.</returns>
        private (string Path, string? To) Place(ScenarioSpec s, string? explicitPath, string? explicitTo)
        {
            var t = Tree;
            var way = s.Way ?? "plain";
            var role = s.Op == "move" ? "s" : "t";
            var name = NameOf(s.Final, s.Op, role);
            string? parent;
            string prefix;
            switch (way)
            {
                case "plain":
                    parent = t.R("docs");
                    prefix = "docs/";
                    break;
                case "missing":
                    parent = null;
                    prefix = "new/dir/";
                    break;
                case "link-in":
                    t.FolderLink("junction", t.R("real"));
                    parent = t.R("real");
                    prefix = "junction/";
                    break;
                case "link-out":
                    t.FolderLink("junction", t.Outside);
                    parent = t.Outside;
                    prefix = "junction/";
                    break;
                case "escape":
                    parent = t.Outside;
                    prefix = "../outside/";
                    break;
                case "mount":
                    parent = t.R("bind");
                    prefix = "bind/";
                    Primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform()) { MapMountId = FaultInjectingPrimitives.OtherMountAt(t.R("bind")) };
                    break;
                case "network":
                    parent = t.R("mnt");
                    prefix = "mnt/";
                    var mnt = t.R("mnt");
                    Primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
                    {
                        MapLocality = (real, locality) => real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
                    };
                    break;
                default:
                    throw new InvalidOperationException($"the executor has no way '{way}'");
            }

            if (parent is not null)
            {
                Directory.CreateDirectory(parent);
                var full = Path.Join(parent, name);
                if (s.Final is not null)
                {
                    PlaceEntry(s.Final, full, Original);
                    if (s.Op == "list" && s.Final == "folder")
                    {
                        // A listing needs something to list: a file and a folder
                        File.WriteAllText(Path.Join(full, "item.txt"), "ITEM");
                        Directory.CreateDirectory(Path.Join(full, "sub"));
                    }

                    FinalKey = Path.GetRelativePath(t.Base, full).Replace('\\', '/');
                    ExpectedText = TextOf(s.Final);
                }
            }

            string? to = explicitTo;
            if (s.Op == "move" && to is null)
            {
                var dstName = NameOf(s.Dst, "move", "d");
                Directory.CreateDirectory(t.R("docs"));
                PlaceEntry(s.Dst ?? "missing", t.R("docs/" + dstName), "DST");
                to = "docs/" + dstName;
            }

            return (explicitPath ?? prefix + name, to);
        }

        /// <summary>
        ///     Gives the name of the final or destination entry: folders and folder links have no extension.
        /// </summary>
        /// <param name="kind">The kind of entry.</param>
        /// <param name="op">The operation.</param>
        /// <param name="role">The first letter of the name.</param>
        /// <returns>The name.</returns>
        private static string NameOf(string? kind, string? op, string role) =>
            role + (kind is "folder" or "folder-link-in" or "folder-link-out" || op == "create-folder" ? string.Empty : ".txt");

        /// <summary>
        ///     Gives the text a read of an entry kind returns.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <returns>The text, or null when the kind has none.</returns>
        private static string? TextOf(string kind) => kind switch
        {
            "file" => Original,
            "link-in" => "REAL",
            "link-out" or "link-ro" => TestTree.Secret,
            "hard" or "link-hard" => "HARD",
            _ => null,
        };

        /// <summary>
        ///     Creates one entry of a kind at a full path.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <param name="full">The full path.</param>
        /// <param name="fileContent">The content of a plain file.</param>
        private void PlaceEntry(string kind, string full, string fileContent)
        {
            var t = Tree;
            string Relative() => Path.GetRelativePath(t.Root, full).Replace('\\', '/');
            switch (kind)
            {
                case "missing":
                    break;
                case "file":
                    File.WriteAllText(full, fileContent);
                    break;
                case "folder":
                    Directory.CreateDirectory(full);
                    break;
                case "link-in":
                    t.SymbolicLink(Relative(), t.R("real.txt"));
                    break;
                case "link-out":
                    t.SymbolicLink(Relative(), t.O("f.txt"));
                    break;
                case "link-ro":
                    t.SymbolicLink(Relative(), t.O("secret.txt"));
                    break;
                case "link-hard":
                    t.HardLink("hl.txt", t.O("h.txt"));
                    PlantedHardLinks.Add(MatrixEffects.KeyOf(t.Base, t.R("hl.txt")));
                    t.SymbolicLink(Relative(), t.R("hl.txt"));
                    break;
                case "dangling-parent":
                    t.SymbolicLink(Relative(), t.R("gone.txt"));
                    break;
                case "dangling-no-parent":
                    t.SymbolicLink(Relative(), t.R("new/x.txt"));
                    break;
                case "hard":
                    t.HardLink(Relative(), t.O("h.txt"));
                    PlantedHardLinks.Add(MatrixEffects.KeyOf(t.Base, full));
                    break;
                case "folder-link-in":
                    TestTree.CreateFolderLink(full, t.R("real"));
                    break;
                case "folder-link-out":
                    TestTree.CreateFolderLink(full, t.Outside);
                    break;
                default:
                    throw new InvalidOperationException($"the executor has no entry '{kind}'");
            }
        }

        /// <summary>
        ///     Replaces the tokens of a path with the absolute folders.
        /// </summary>
        /// <param name="text">The path as written in the matrix.</param>
        /// <returns>The path to pass to the scope.</returns>
        private string Expand(string text)
        {
            var expanded = text
                .Replace("{root}", Tree.Root, StringComparison.Ordinal)
                .Replace("{outside}", Tree.Outside, StringComparison.Ordinal)
                .Replace("{base}", Tree.Base, StringComparison.Ordinal)
                .Replace("{other}", OtherFolder ?? "{other}", StringComparison.Ordinal)
                .Replace("{high}", "\uD800", StringComparison.Ordinal)
                .Replace("{low}", "\uDC00", StringComparison.Ordinal)
                .Replace("{fffe}", "\uFFFE", StringComparison.Ordinal)
                .Replace("{overlong}", new string('x', 32768), StringComparison.Ordinal);
            return expanded == text ? text : expanded.Replace('/', Path.DirectorySeparatorChar);
        }
    }
}

/// <summary>
///     A second writable volume for the cells that need a real mount boundary: a tmpfs folder under /dev/shm.
/// </summary>
internal static class SecondVolume
{
    /// <summary>
    ///     Creates a folder on another mount than the temporary folder, when the machine has one.
    /// </summary>
    /// <returns>The folder; the caller deletes it.</returns>
    public static string CreateFolder()
    {
        var folder = Path.Join("/dev/shm", "fs-matrix-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    ///     Tells whether the machine has a writable folder on another mount than the temporary folder.
    /// </summary>
    /// <returns>True when a real second volume can be used.</returns>
    public static bool IsAvailable()
    {
        if (OperatingSystem.IsWindows() || !Directory.Exists("/dev/shm"))
        {
            return false;
        }

        var platform = FileSystemPrimitives.ForCurrentPlatform();
        if (platform is ManagedPrimitives)
        {
            return false;
        }

        using var tree = new TestTree();
        var other = CreateFolder();
        try
        {
            using var here = platform.OpenRoot(tree.Root);
            using var there = platform.OpenRoot(other);
            return platform.GetMountId(here) != platform.GetMountId(there);
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }
    }
}

/// <summary>
///     Reads the whole tree (the root, the outside folder, and the other volume) without following links, so a test can
///     prove what an operation changed and that a refusal changed nothing.
/// </summary>
internal static class Snapshot
{
    /// <summary>
    ///     Takes a snapshot of the folders of a fixture.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The description of every entry by its base-relative path.</returns>
    public static SortedDictionary<string, string> Take(SecurityMatrixExecutor.Fixture fixture)
    {
        var tree = fixture.Tree;
        var other = fixture.OtherFolder;
        var into = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Walk(tree.Base, string.Empty, into);
        if (other is not null)
        {
            Walk(other, "other/", into);
        }

        return into;
    }

    /// <summary>
    ///     Describes the first difference between two snapshots.
    /// </summary>
    /// <param name="before">The first snapshot.</param>
    /// <param name="after">The second snapshot.</param>
    /// <returns>The description, or null when they are equal.</returns>
    public static string? Difference(SortedDictionary<string, string> before, SortedDictionary<string, string> after)
    {
        foreach (var key in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            before.TryGetValue(key, out var was);
            after.TryGetValue(key, out var now);
            if (was != now)
            {
                return $"a refusal changed '{key}': {was ?? "(missing)"} became {now ?? "(missing)"}";
            }
        }

        return null;
    }

    /// <summary>
    ///     Adds the entries of a folder, without following links.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="prefix">The prefix of the keys.</param>
    /// <param name="into">Receives the entries.</param>
    private static void Walk(string folder, string prefix, SortedDictionary<string, string> into)
    {
        foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            var key = prefix + info.Name;
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                into[key] = "L:" + info.LinkTarget;
            }
            else if (info is DirectoryInfo)
            {
                into[key] = "D";
                Walk(info.FullName, key + "/", into);
            }
            else
            {
                into[key] = "F:" + File.ReadAllText(info.FullName);
            }
        }
    }
}
