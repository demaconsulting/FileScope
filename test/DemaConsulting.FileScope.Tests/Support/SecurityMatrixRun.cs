using DemaConsulting.FileScope.SecurityMatrix;

namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     What happened to one cell of the security matrix in this run.
/// </summary>
internal enum CellStatus
{
    /// <summary>The library did what the cell says.</summary>
    Passed,

    /// <summary>The library did something else, or the cell could not run although it must.</summary>
    Failed,

    /// <summary>The machine cannot run the cell (a platform or a capability that a run need not require).</summary>
    Skipped,
}

/// <summary>
///     The result of one cell.
/// </summary>
/// <param name="Row">The row.</param>
/// <param name="LevelIndex">The index of the level (the column).</param>
/// <param name="Group">The fact that reports the cell.</param>
/// <param name="Status">The status.</param>
/// <param name="Detail">The disagreement, or the reason for a skip.</param>
/// <param name="Refused">
///     What the library did: true when it refused, false when it allowed, and null when the cell is no access decision
///     or did not run.
/// </param>
internal sealed record CellResult(MatrixRow Row, int LevelIndex, string Group, CellStatus Status, string Detail, bool? Refused);

/// <summary>
///     Runs every cell of the security matrix once against the real library and keeps the results, which the facts of
///     <c>FileScopeTests.SecurityMatrix</c> report by group.
/// </summary>
internal static class SecurityMatrixRun
{
    /// <summary>The group of cells that need nothing special (hard links at most).</summary>
    public const string Portable = "portable";

    /// <summary>The group of cells that need file symbolic links.</summary>
    public const string FileLinks = "file-links";

    /// <summary>The group of cells that need injected mounts and file systems (native primitives).</summary>
    public const string EnvironmentCells = "environment";

    /// <summary>The group of cells that are Windows name rules.</summary>
    public const string Windows = "windows";

    /// <summary>The group of cells that need a scratch volume that ignores case.</summary>
    public const string CaseInsensitive = "case-insensitive";

    /// <summary>The group of cells that need a real second volume.</summary>
    public const string SecondVolumeCells = "second-volume";

    /// <summary>The group of cells that need a volume which keeps a name with an unpaired surrogate (NTFS).</summary>
    public const string LoneSurrogateCells = "lone-surrogate";

    /// <summary>The group of cells that are not applicable at Follow.</summary>
    public const string NotApplicable = "not-applicable";

    /// <summary>The group of the reads that run with the base folder and the files on different volumes.</summary>
    public const string CrossVolumeCells = "cross-volume";

    /// <summary>The path of the matrix file next to the test assembly.</summary>
    private static readonly string MatrixPath = Path.Join(AppContext.BaseDirectory, "security-matrix.yaml");

    /// <summary>The loaded matrix.</summary>
    private static readonly Lazy<Matrix> LoadedMatrix = new(() => MatrixLoader.Load(MatrixPath));

    /// <summary>The results of every cell, in the order of the file; computed once.</summary>
    private static readonly Lazy<IReadOnlyList<CellResult>> AllResults = new(RunAll);

    /// <summary>The results of the reads across volumes, computed once for each placement.</summary>
    private static readonly Dictionary<Placement, Lazy<IReadOnlyList<CellResult>>> AcrossResults = new()
    {
        [Placement.BaseElsewhere] = new(() => RunAcross(Placement.BaseElsewhere)),
        [Placement.FileElsewhere] = new(() => RunAcross(Placement.FileElsewhere)),
    };

    /// <summary>The answers of the machine to the conditions of the matrix, by condition.</summary>
    private static readonly Dictionary<string, Lazy<string?>> Machine = new()
    {
        ["windows"] = new(() => OperatingSystem.IsWindows() ? null : "not Windows"),
        ["native-primitives"] = new(() => FileSystemPrimitives.ForCurrentPlatform() is ManagedPrimitives ? "only the managed fallback primitives exist" : null),
        ["symlink-file"] = new(() => Capability.CanCreateLink(LinkKind.SymbolicLinkFile) ? null : "this machine cannot create file symbolic links"),
        ["hard-link"] = new(() => Capability.CanCreateLink(LinkKind.HardLink) ? null : "this machine cannot create hard links"),
        ["case-insensitive-fs"] = new(() => ProbeTree(t => t.IgnoresCase()) ? null : "the scratch volume tells names apart by case"),
        ["short-names"] = new(() => ProbeTree(HasShortNames) ? null : "8.3 short names are not available on the scratch volume"),
        ["second-volume"] = new(() => SecondVolume.IsAvailable() ? null : "no writable folder on another mount"),
        ["lone-surrogate-names"] = new(() => ProbeTree(KeepsLoneSurrogateNames) ? null : "the scratch volume does not keep a name with an unpaired surrogate (only NTFS does)"),
    };

    /// <summary>
    ///     The answers of the platform to the conditions that a cell may state a different outcome for (on), by condition;
    ///     the matrix defines none at present.
    /// </summary>
    private static readonly Dictionary<string, Lazy<bool>> PlatformConditions = new();

    /// <summary>
    ///     Gets the loaded matrix.
    /// </summary>
    public static Matrix Matrix => LoadedMatrix.Value;

    /// <summary>
    ///     Gets the result of every cell.
    /// </summary>
    public static IReadOnlyList<CellResult> Results => AllResults.Value;

    /// <summary>
    ///     Gets the results of the reads of the matrix with the base folder and the files on different volumes: every cell
    ///     that has a read scenario, at every level, through every read entry point (<c>TryReadAllText</c>,
    ///     <c>TryOpenRead</c>, and the resolver <c>TryOpen</c>), against the decision that the cell records for one volume.
    /// </summary>
    /// <param name="placement">The placement: the base folder elsewhere, or the files elsewhere.</param>
    /// <returns>The results, in the order of the file.</returns>
    public static IReadOnlyList<CellResult> ResultsAcross(Placement placement) => AcrossResults[placement].Value;

    /// <summary>
    ///     Runs the reads of every cell with a placement across volumes.
    /// </summary>
    /// <param name="placement">The placement.</param>
    /// <returns>The results.</returns>
    private static List<CellResult> RunAcross(Placement placement)
    {
        var matrix = Matrix;
        var results = new List<CellResult>();
        foreach (var row in matrix.Rows)
        {
            for (var i = 0; i < matrix.Levels.Count; i++)
            {
                if (RunCell(matrix, row, i, placement) is { } result)
                {
                    results.Add(result);
                }
            }
        }

        return results;
    }

    /// <summary>
    ///     Runs every cell in the order of the file.
    /// </summary>
    /// <returns>The results.</returns>
    private static List<CellResult> RunAll()
    {
        var matrix = Matrix;
        var results = new List<CellResult>();
        foreach (var row in matrix.Rows)
        {
            for (var i = 0; i < matrix.Levels.Count; i++)
            {
                results.Add(RunCell(matrix, row, i)!);
            }
        }

        return results;
    }

    /// <summary>
    ///     Runs one cell: its scenario and every variant, through every form of the operation.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="row">The row.</param>
    /// <param name="index">The index of the level.</param>
    /// <param name="placement">Where the base folder and the files lie, in volumes; the reads only run across volumes.</param>
    /// <returns>The result, or <see langword="null"/> for a cell that has nothing to run across volumes.</returns>
    private static CellResult? RunCell(Matrix matrix, MatrixRow row, int index, Placement placement = Placement.SameVolume)
    {
        var cell = Effective(row.Cells[index]);
        var words = row.Requires.Concat(cell.Requires).Distinct().ToList();
        var across = placement != Placement.SameVolume;
        var group = across ? CrossVolumeCells : GroupOf(cell, words);
        if (cell.Kind == CellKind.NotApplicable)
        {
            return across ? null : RunNotApplicable(row, index, group, cell);
        }

        // Across volumes only the reads run: the other operations have no reference form, and a scenario whose path is an
        // extended-length prefix is a device path that the resolver refuses by design (see the NeverLocal requirement)
        var level = Enum.Parse<LinkMode>(matrix.Levels[index], ignoreCase: true);
        var scenario = row.Scenario.With(cell.As);
        var scenarios = new[] { scenario }.Concat(row.Variants.Select(scenario.With)).ToList();
        if (across)
        {
            scenarios = [.. scenarios.Where(s => s.Op == "read" && s.Path?.StartsWith(@"\\?\", StringComparison.Ordinal) != true)];
            if (scenarios.Count == 0)
            {
                return null;
            }
        }

        foreach (var word in words)
        {
            var unmet = Machine[word].Value;
            if (unmet is null)
            {
                continue;
            }

            var linkWord = word is "symlink-file" or "hard-link";
            var required = linkWord && System.Environment.GetEnvironmentVariable("FILESCOPE_REQUIRE_LINKS") == "1";
            return required
                ? new CellResult(row, index, group, CellStatus.Failed, $"{word} is required by this run (FILESCOPE_REQUIRE_LINKS=1) and unavailable: {unmet}", null)
                : new CellResult(row, index, group, CellStatus.Skipped, $"{word}: {unmet}", null);
        }

        var mismatches = new List<string>();
        bool? refused = null;
        try
        {
            for (var v = 0; v < scenarios.Count; v++)
            {
                for (var form = 0; form < SecurityMatrixExecutor.Forms(scenarios[v].Op); form++)
                {
                    // The resolver takes the text of a reference, which is never an extended-length path (a device path,
                    // refused by design with DeviceNamespace; see FileScope-Resources-ScopeResolution-NeverLocal): the
                    // other read entry points take such a host path, and the matrix cell is theirs
                    if (form == SecurityMatrixExecutor.ResolverForm && scenarios[v].Path?.StartsWith(@"\\?\", StringComparison.Ordinal) == true)
                    {
                        continue;
                    }

                    var observation = SecurityMatrixExecutor.Run(scenarios[v].With(null), level, row.Options, form, placement);
                    if (v == 0 && form == 0)
                    {
                        refused = observation.Config ? null : !observation.Allowed;
                    }

                    var mismatch = Compare(cell, observation);
                    if (mismatch is not null)
                    {
                        mismatches.Add($"{(v == 0 ? "scenario" : "variant " + v)}, form {form}{(across ? ", " + placement : string.Empty)}: {mismatch}");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // What a cell can throw instead of deciding: the file system (IOException, UnauthorizedAccessException,
            // PathException is an ArgumentException, PathAccessException an UnauthorizedAccessException), a scope or
            // fixture the library or the executor rejects (ArgumentException, InvalidOperationException), or an entry
            // the platform cannot hold (NotSupportedException). The cell fails with the detail; any other exception is a
            // defect of the tests or of the library and is allowed to surface.
            mismatches.Add($"the executor failed: {ex.GetType().Name}: {ex.Message}");
        }

        var expected = Describe(cell);
        return mismatches.Count == 0
            ? new CellResult(row, index, group, CellStatus.Passed, expected, refused)
            : new CellResult(row, index, group, CellStatus.Failed, $"{row.Id}/{matrix.Levels[index]}: expected {expected}; {string.Join("; ", mismatches)}", refused);
    }

    /// <summary>
    ///     Gives the cell as it reads on this platform: its own outcome, or the outcome it states for the platform
    ///     condition that holds here.
    /// </summary>
    /// <param name="cell">The cell as written.</param>
    /// <returns>The cell to compare the library with.</returns>
    /// <exception cref="InvalidOperationException">A condition has no answer in the tests, or two conditions hold.</exception>
    private static Cell Effective(Cell cell)
    {
        var holding = (cell.OnPlatform?.Keys ?? Enumerable.Empty<string>())
            .Where(key => PlatformConditions.TryGetValue(key, out var answer)
                ? answer.Value
                : throw new InvalidOperationException($"the tests have no answer for the platform condition '{key}'"))
            .ToList();
        return holding.Count <= 1
            ? cell.On(holding.SingleOrDefault())
            : throw new InvalidOperationException($"the platform conditions {string.Join(", ", holding)} hold together and the cell states an outcome for each");
    }

    /// <summary>
    ///     Runs a cell that is not applicable and checks its reason once: Follow has no roots, so a scope that is given a
    ///     root at Follow is refused as a configuration error.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="index">The index of the level.</param>
    /// <param name="group">The group.</param>
    /// <param name="cell">The cell.</param>
    /// <returns>The result.</returns>
    private static CellResult RunNotApplicable(MatrixRow row, int index, string group, Cell cell)
    {
        if (cell.Value != "no-roots")
        {
            return new CellResult(row, index, group, CellStatus.Failed, $"{row.Id}: the reason '{cell.Value}' is not one the tests can verify", null);
        }

        try
        {
            using var tree = new TestTree();
            using var scope = tree.OpenScopeRoots(LinkMode.Follow, [tree.Root]);
            return new CellResult(row, index, group, CellStatus.Failed, $"{row.Id}: a scope with a root was created at Follow", null);
        }
        catch (PathException ex) when (ex.Fault == PathFault.InvalidOption)
        {
            return new CellResult(row, index, group, CellStatus.Passed, "n/a: no roots", null);
        }
    }

    /// <summary>
    ///     Compares what a cell says with what the library did.
    /// </summary>
    /// <param name="cell">The cell.</param>
    /// <param name="o">The observation.</param>
    /// <returns>The disagreement, or null when they agree.</returns>
    private static string? Compare(Cell cell, Observation o)
    {
        var agree = cell.Kind switch
        {
            CellKind.Allow => o.Allowed && o.Effect == cell.Value,
            CellKind.Refuse => !o.Allowed && !o.Config && o.Fault == cell.Value,
            CellKind.Config => o.Config && o.Fault == cell.Value,
            _ => false,
        };
        return agree && o.Problem is null ? null : "got " + o;
    }

    /// <summary>
    ///     Describes what a cell says.
    /// </summary>
    /// <param name="cell">The cell.</param>
    /// <returns>The text.</returns>
    private static string Describe(Cell cell) => cell.Kind switch
    {
        CellKind.Allow => "allow " + cell.Value,
        CellKind.Refuse => "refuse " + cell.Value,
        CellKind.Config => "config " + cell.Value,
        _ => "n/a " + cell.Value,
    };

    /// <summary>
    ///     Chooses the fact that reports a cell, from the conditions it needs.
    /// </summary>
    /// <param name="cell">The cell.</param>
    /// <param name="words">The conditions the cell needs.</param>
    /// <returns>The group.</returns>
    private static string GroupOf(Cell cell, IReadOnlyList<string> words)
    {
        if (cell.Kind == CellKind.NotApplicable)
        {
            return NotApplicable;
        }

        var order = new (string Word, string Group)[]
        {
            ("windows", Windows),
            ("case-insensitive-fs", CaseInsensitive),
            ("second-volume", SecondVolumeCells),
            ("lone-surrogate-names", LoneSurrogateCells),
            ("native-primitives", EnvironmentCells),
            ("symlink-file", FileLinks),
        };
        return order.FirstOrDefault(p => words.Contains(p.Word)).Group ?? Portable;
    }

    /// <summary>
    ///     Asks a question of a fresh tree.
    /// </summary>
    /// <param name="question">The question.</param>
    /// <returns>The answer.</returns>
    private static bool ProbeTree(Func<TestTree, bool> question)
    {
        using var tree = new TestTree();
        return question(tree);
    }

    /// <summary>
    ///     Tells whether the scratch volume keeps a name with an unpaired surrogate as it is (NTFS does; the file systems
    ///     of Linux and macOS store names as UTF-8, which cannot spell one).
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <returns>True when a file created with such a name is listed under that name.</returns>
    private static bool KeepsLoneSurrogateNames(TestTree tree)
    {
        const string name = "probe\uD800.txt";
        try
        {
            tree.Write(name, "X");
            return Directory.GetFileSystemEntries(tree.Root).Any(path => Path.GetFileName(path) == name);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Tells whether a long folder name can be reached through its 8.3 alias on the scratch volume.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <returns>True when the alias resolves.</returns>
    private static bool HasShortNames(TestTree tree)
    {
        tree.Folder("long folder name");
        return OperatingSystem.IsWindows() && Directory.Exists(tree.R("LONGFO~1"));
    }
}
