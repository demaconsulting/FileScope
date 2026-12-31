namespace DemaConsulting.FileScope.SecurityMatrix;

/// <summary>
///     The checks over the matrix data: the shape of the file (C0), the monotone rule of every row (C1), the tier
///     staircase (C2), the explicit exceptions (C3), the claim of the Follow level (C4), and the spelling rows (C5). Where
///     a cell states an outcome that differs on a platform, C1, C2, C4, and C5 hold for the matrix as it reads on that
///     platform too.
/// </summary>
internal static class MatrixCheck
{
    /// <summary>The kinds an effect can have.</summary>
    private static readonly string[] EffectKinds = ["plain", "target", "name"];

    /// <summary>
    ///     Runs every check and returns every violation.
    /// </summary>
    /// <param name="matrix">The loaded matrix.</param>
    /// <returns>One message per violation; empty when the matrix is sound.</returns>
    public static IReadOnlyList<string> Run(Matrix matrix)
    {
        var problems = new List<string>();
        CheckShape(matrix, problems);
        if (problems.Count > 0)
        {
            // The later checks assume a sound shape
            return problems;
        }

        CheckStaircase(matrix, problems);
        CheckExceptions(matrix, problems);

        // The staircase holds on every platform that a cell says differs: the same rules over the matrix as it reads there
        foreach (var platform in UsedPlatforms(matrix))
        {
            var view = new List<string>();
            CheckStaircase(matrix.For(platform), view);
            problems.AddRange(view.Except(problems).Select(p => $"[where {platform}] {p}"));
        }

        return problems;
    }

    /// <summary>
    ///     Runs the rules of the staircase: C1, C2, C4, and C5.
    /// </summary>
    /// <param name="matrix">The matrix, or the matrix as it reads on a platform.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckStaircase(Matrix matrix, List<string> problems)
    {
        CheckRows(matrix, problems);
        CheckTiers(matrix, problems);
        CheckFollow(matrix, problems);
        CheckSpellings(matrix, problems);
    }

    /// <summary>
    ///     Lists the platform conditions that at least one cell states an outcome for.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <returns>The conditions, in order.</returns>
    private static IEnumerable<string> UsedPlatforms(Matrix matrix) =>
        matrix.Rows.SelectMany(r => r.Cells).SelectMany(c => c.OnPlatform?.Keys ?? Enumerable.Empty<string>()).Distinct().Order();

    /// <summary>
    ///     Describes the matrix for the log of the check: sizes and the boundary of every tier.
    /// </summary>
    /// <param name="matrix">The loaded matrix.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Summarize(Matrix matrix)
    {
        var lines = new List<string>
        {
            $"{matrix.Rows.Count} rows ({matrix.Rows.Count(r => r.IsSpelling)} spellings), {matrix.Rows.Count * matrix.Levels.Count} cells",
        };
        var differing = matrix.Rows.SelectMany(r => r.Cells).Count(c => c.HasPlatformDifference);
        if (differing > 0)
        {
            lines.Add($"{differing} cell(s) differ on a platform ({string.Join(", ", UsedPlatforms(matrix))}); the staircase is checked for each");
        }

        foreach (var tier in matrix.Tiers.OrderBy(t => t.Key))
        {
            var rows = matrix.Rows.Where(r => r.Tier == tier.Key).ToList();
            var decided = rows.Where(r => !r.RefusedAtEveryLevel && !r.Markers.Contains(Vocabulary.OptionRow)).ToList();
            var boundaries = decided.Select(r => r.Boundary).Distinct().OrderBy(b => b).ToList();
            var text = boundaries.Count == 0
                ? "no row decided by the level"
                : "first refused at " + string.Join("/", boundaries.Select(b => b < matrix.Levels.Count ? matrix.Levels[b] : "none"));
            lines.Add($"tier {tier.Key} {tier.Value}: {rows.Count} rows, {text}");
        }

        return lines;
    }

    /// <summary>
    ///     C0: the shape of the file.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckShape(Matrix matrix, List<string> problems)
    {
        if (matrix.File.Schema != 1)
        {
            problems.Add($"schema: {matrix.File.Schema} is not supported (1)");
        }

        if (!matrix.Levels.SequenceEqual(["follow", "within", "block"]))
        {
            problems.Add("levels: must be follow, within, block (the columns, in increasing strictness)");
        }

        foreach (var duplicate in matrix.Rows.GroupBy(r => r.Id).Where(g => g.Count() > 1))
        {
            problems.Add($"row '{duplicate.Key}': the identifier is used more than once");
        }

        foreach (var (id, effect) in matrix.Effects)
        {
            if (!EffectKinds.Contains(effect.Kind) || string.IsNullOrWhiteSpace(effect.Label))
            {
                problems.Add($"effect '{id}': needs a kind ({string.Join(", ", EffectKinds)}) and a label");
            }
        }

        foreach (var kind in Vocabulary.ExceptionKinds.Where(k => !matrix.Exceptions.ContainsKey(k)))
        {
            problems.Add($"exceptions: '{kind}' is not described");
        }

        foreach (var key in matrix.Exceptions.Keys.Where(k => !Vocabulary.ExceptionKinds.Contains(k)))
        {
            problems.Add($"exceptions: '{key}' is not a kind of exception the checks know");
        }

        foreach (var platform in matrix.Platforms.Keys.Except(UsedPlatforms(matrix)).Order())
        {
            problems.Add($"platforms: '{platform}' is defined and no cell states an outcome for it");
        }

        var faults = Enum.GetNames<PathFault>().Where(n => n != nameof(PathFault.None)).ToHashSet();
        foreach (var row in matrix.Rows)
        {
            CheckRowShape(matrix, row, faults, problems);
        }
    }

    /// <summary>
    ///     C0 for one row: every word is registered and every cell is well formed.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="row">The row.</param>
    /// <param name="faults">The fault names a cell may use.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckRowShape(Matrix matrix, MatrixRow row, HashSet<string> faults, List<string> problems)
    {
        if (!matrix.Tiers.ContainsKey(row.Tier))
        {
            problems.Add($"row '{row.Id}': tier {row.Tier} is not defined");
        }

        if (!matrix.Groups.Any(g => g.Id == row.Group))
        {
            problems.Add($"row '{row.Id}': group '{row.Group}' is not defined");
        }

        if (string.IsNullOrWhiteSpace(row.Title))
        {
            problems.Add($"row '{row.Id}': the title is empty");
        }

        CheckScenario(row.Id, row.Scenario, true, problems);
        foreach (var variant in row.Variants)
        {
            CheckScenario(row.Id + " (variant)", variant, false, problems);
        }

        foreach (var option in row.Options.Where(o => !Vocabulary.Options.Contains(o)))
        {
            problems.Add($"row '{row.Id}': '{option}' is not an option");
        }

        foreach (var word in row.Requires.Where(w => !matrix.Requires.ContainsKey(w)))
        {
            problems.Add($"row '{row.Id}': requires '{word}', which is not defined");
        }

        foreach (var marker in row.Markers.Where(m => !Vocabulary.ExceptionKinds.Contains(m)))
        {
            problems.Add($"row '{row.Id}': '{marker}' is not a kind of exception");
        }

        for (var i = 0; i < row.Cells.Count; i++)
        {
            CheckCellShape(matrix, row, matrix.Levels[i], row.Cells[i], faults, problems);
        }
    }

    /// <summary>
    ///     C0 for one cell.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="row">The row.</param>
    /// <param name="level">The level of the cell.</param>
    /// <param name="cell">The cell.</param>
    /// <param name="faults">The fault names a cell may use.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckCellShape(Matrix matrix, MatrixRow row, string level, Cell cell, HashSet<string> faults, List<string> problems)
    {
        var where = $"row '{row.Id}', {level}";
        switch (cell.Kind)
        {
            case CellKind.Allow when !matrix.Effects.ContainsKey(cell.Value):
                problems.Add($"{where}: the effect '{cell.Value}' is not defined");
                break;
            case CellKind.Refuse or CellKind.Config when !faults.Contains(cell.Value):
                problems.Add($"{where}: '{cell.Value}' is not a PathFault");
                break;
            case CellKind.NotApplicable when string.IsNullOrWhiteSpace(cell.Value):
                problems.Add($"{where}: a cell that is not applicable names its reason");
                break;
        }

        foreach (var word in cell.Requires.Where(w => !matrix.Requires.ContainsKey(w)))
        {
            problems.Add($"{where}: requires '{word}', which is not defined");
        }

        if (cell.As is not null)
        {
            CheckScenario(where + " (as)", cell.As, false, problems);
        }

        foreach (var (platform, other) in cell.OnPlatform ?? new Dictionary<string, Cell>())
        {
            CheckPlatformCell(matrix, where, cell, platform, other, faults, problems);
        }
    }

    /// <summary>
    ///     C0 for an outcome that differs on a platform: the condition is defined, both outcomes are access decisions, and
    ///     the outcome really differs and needs nothing else.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="where">What is checked, for messages.</param>
    /// <param name="cell">The cell.</param>
    /// <param name="platform">The platform condition.</param>
    /// <param name="other">The outcome where the condition holds.</param>
    /// <param name="faults">The fault names a cell may use.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckPlatformCell(Matrix matrix, string where, Cell cell, string platform, Cell other, HashSet<string> faults, List<string> problems)
    {
        where += $" on '{platform}'";
        if (!matrix.Platforms.ContainsKey(platform))
        {
            problems.Add($"{where}: the platform condition is not defined");
        }

        if (!cell.IsDecision || !other.IsDecision)
        {
            problems.Add($"{where}: only an allowance or a refusal can differ on a platform");
        }
        else if (other.Kind == cell.Kind && other.Value == cell.Value)
        {
            problems.Add($"{where}: states the outcome the cell has everywhere");
        }
        else if (other.Kind == CellKind.Allow ? !matrix.Effects.ContainsKey(other.Value) : !faults.Contains(other.Value))
        {
            problems.Add($"{where}: '{other.Value}' is not defined");
        }

        if (other.As is not null || other.Requires.Count > 0 || other.HasPlatformDifference)
        {
            problems.Add($"{where}: states an outcome only (allow or refuse, and a note)");
        }
    }

    /// <summary>
    ///     C0 for the words of one scenario.
    /// </summary>
    /// <param name="where">What is checked, for messages.</param>
    /// <param name="scenario">The scenario.</param>
    /// <param name="complete">True when the scenario must name an operation.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckScenario(string where, ScenarioSpec scenario, bool complete, List<string> problems)
    {
        void Word(string member, string? value, IReadOnlySet<string> allowed)
        {
            if (value is not null && !allowed.Contains(value))
            {
                problems.Add($"row '{where}': {member} '{value}' is not in the vocabulary ({string.Join(", ", allowed.Order())})");
            }
        }

        if (complete && scenario.Op is null)
        {
            problems.Add($"row '{where}': the scenario names no operation");
        }

        Word("op", scenario.Op, Vocabulary.Ops);
        Word("way", scenario.Way, Vocabulary.Ways);
        Word("final", scenario.Final, Vocabulary.Entries);
        Word("dst", scenario.Dst, Vocabulary.Entries);
        Word("tree", scenario.Tree, Vocabulary.Trees);
    }

    /// <summary>
    ///     C1: in every row, once a level refuses every stricter level refuses.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckRows(Matrix matrix, List<string> problems)
    {
        foreach (var row in matrix.Rows)
        {
            var index = Staircase.FirstViolation(row.Cells.Select(c => c.IsDecision ? (bool?)c.IsRefusal : null).ToList());
            if (index >= 0)
            {
                problems.Add($"row '{row.Id}': {matrix.Levels[index]} allows what a looser level refuses");
            }
        }
    }

    /// <summary>
    ///     C2: every row of a tier has the boundary of the tier, and the boundary never moves to a stricter level as the
    ///     tier number grows. Rows refused at every level and rows with options are not decisions of the level.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckTiers(Matrix matrix, List<string> problems)
    {
        var decided = matrix.Rows
            .Where(r => !r.RefusedAtEveryLevel && !r.Markers.Contains(Vocabulary.OptionRow))
            .Select(r => (r.Tier, r.Id, r.Boundary));
        problems.AddRange(Staircase.CheckTiers(decided, matrix.Levels));
    }

    /// <summary>
    ///     C3: every exception is declared by the row, and a declared exception occurs.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckExceptions(Matrix matrix, List<string> problems)
    {
        foreach (var row in matrix.Rows)
        {
            var baseRow = row.BaseId is null ? null : matrix.Rows.First(r => r.Id == row.BaseId);
            var implied = ImpliedExceptions(matrix, row, baseRow);
            foreach (var missing in implied.Except(row.Markers).Order())
            {
                problems.Add($"row '{row.Id}': an exception of kind '{missing}' occurs and is not declared in 'markers'");
            }

            foreach (var stale in row.Markers.Except(implied).Order())
            {
                problems.Add($"row '{row.Id}': 'markers' declares '{stale}', which does not occur in the row");
            }
        }
    }

    /// <summary>
    ///     Finds the exceptions a row contains, from its cells and options.
    /// </summary>
    /// <param name="matrix">The matrix, for the kinds of its effects.</param>
    /// <param name="row">The row.</param>
    /// <param name="baseRow">The row it spells differently, or <see langword="null"/>.</param>
    /// <returns>The kinds of exception that occur.</returns>
    private static HashSet<string> ImpliedExceptions(Matrix matrix, MatrixRow row, MatrixRow? baseRow)
    {
        var kinds = new HashSet<string>();
        if (row.Cells.Any(c => c.Kind == CellKind.Config))
        {
            kinds.Add(Vocabulary.ConfigError);
        }

        if (row.Cells.Any(c => c.Kind == CellKind.NotApplicable))
        {
            kinds.Add(Vocabulary.NotApplicable);
        }

        if (row.Cells.Any(c => c.As is not null))
        {
            kinds.Add(Vocabulary.FixtureSubstitute);
        }

        if (row.Cells.Any(c => c.HasPlatformDifference))
        {
            kinds.Add(Vocabulary.PlatformDifference);
        }

        if (row.Cells.Where(c => c.Kind == CellKind.Allow).Select(c => matrix.Effects[c.Value].Kind).Distinct().Count() > 1)
        {
            kinds.Add(Vocabulary.KindDifference);
        }

        if (row.Options.Contains("allow-hard-links") || row.Options.Contains("accept-reduced"))
        {
            kinds.Add(Vocabulary.OptionRow);
        }

        if (baseRow is not null)
        {
            for (var i = 0; i < row.Cells.Count; i++)
            {
                var cell = row.Cells[i];
                if (cell.IsRefusal && Vocabulary.NameRuleFaults.Contains(cell.Value) && baseRow.Cells[i].Value != cell.Value)
                {
                    kinds.Add(Vocabulary.NameRule);
                }
            }
        }

        return kinds;
    }

    /// <summary>
    ///     C4: a level that refuses is refused at every level, so Follow never has a refusal of its own.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckFollow(Matrix matrix, List<string> problems)
    {
        foreach (var row in matrix.Rows.Where(r => r.Cells[0].IsRefusal && !r.RefusedAtEveryLevel))
        {
            problems.Add($"row '{row.Id}': Follow refuses and a stricter level does not (Follow has no level decision of its own)");
        }
    }

    /// <summary>
    ///     C5: a spelling is never looser than its base at any level, and a cell that is no decision stays so.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="problems">Receives the violations.</param>
    private static void CheckSpellings(Matrix matrix, List<string> problems)
    {
        foreach (var row in matrix.Rows.Where(r => r.IsSpelling))
        {
            var baseRow = matrix.Rows.First(r => r.Id == row.BaseId);
            for (var i = 0; i < row.Cells.Count; i++)
            {
                var spelled = row.Cells[i];
                var plain = baseRow.Cells[i];
                if (plain.IsRefusal && spelled.Kind == CellKind.Allow)
                {
                    problems.Add($"row '{row.Id}': at {matrix.Levels[i]} the spelling is allowed and the plain spelling is refused");
                }

                if (plain.Kind is CellKind.Config or CellKind.NotApplicable && spelled.Kind != plain.Kind)
                {
                    problems.Add($"row '{row.Id}': at {matrix.Levels[i]} the plain spelling is not an access decision and the spelling is");
                }
            }
        }
    }
}
