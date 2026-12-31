using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace DemaConsulting.FileScope.SecurityMatrix;

/// <summary>
///     Reads the security matrix file and resolves its rows: one loader for the tool and for the tests.
/// </summary>
internal static class MatrixLoader
{
    /// <summary>The identifier of the operation band that holds the spelling rows.</summary>
    public const string SpellingGroup = "spelling";

    /// <summary>
    ///     Reads and resolves a matrix file.
    /// </summary>
    /// <param name="path">The path of the YAML file.</param>
    /// <returns>The matrix.</returns>
    /// <exception cref="MatrixException">The file cannot be read or does not follow the schema.</exception>
    public static Matrix Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MatrixException($"cannot read '{path}': {ex.Message}", ex);
        }

        return Parse(text);
    }

    /// <summary>
    ///     Parses and resolves matrix text.
    /// </summary>
    /// <param name="text">The YAML text.</param>
    /// <returns>The matrix.</returns>
    /// <exception cref="MatrixException">The text does not follow the schema.</exception>
    public static Matrix Parse(string text)
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(HyphenatedNamingConvention.Instance)
            .Build();
        MatrixFile? parsed;
        try
        {
            // The deserializer keeps the last of two equal keys of a mapping silently, so they are looked for first
            var duplicateKeys = DuplicateKeys(text);
            if (duplicateKeys.Count > 0)
            {
                throw new MatrixException("the matrix does not follow the schema: " + string.Join("; ", duplicateKeys));
            }

            parsed = deserializer.Deserialize<MatrixFile?>(text);
        }
        catch (YamlException ex)
        {
            throw new MatrixException($"the matrix is not valid at line {ex.Start.Line}: {ex.InnerException?.Message ?? ex.Message}", ex);
        }

        // An empty file, or one that is only a YAML null, deserializes to null
        var file = parsed ?? throw new MatrixException("the matrix is empty: it holds no document");
        ValidateShape(file);

        var levels = file.Levels;
        var rows = new List<MatrixRow>();
        foreach (var spec in file.Rows)
        {
            rows.Add(new MatrixRow(
                spec.Id,
                spec.Tier,
                spec.Group,
                spec.Title,
                spec.Oracle,
                spec.Scenario,
                spec.Variants,
                spec.Options,
                spec.Requires,
                spec.Markers,
                ResolveCells(spec.Id, spec.Cells, levels, null),
                null,
                null));
        }

        foreach (var spelling in file.Spellings)
        {
            var baseRow = rows.FirstOrDefault(r => r.Id == spelling.Base && !r.IsSpelling)
                ?? throw new MatrixException($"spelling '{spelling.Id}': the base row '{spelling.Base}' does not exist");
            var scenario = baseRow.Scenario.With(new ScenarioSpec { Path = spelling.Path, To = spelling.To });
            rows.Add(new MatrixRow(
                spelling.Id,
                baseRow.Tier,
                SpellingGroup,
                spelling.Spelling + ": " + baseRow.Title,
                baseRow.Oracle,
                scenario,
                [],
                baseRow.Options,
                baseRow.Requires.Union(spelling.Requires).ToList(),
                baseRow.Markers.Union(spelling.Markers).ToList(),
                ResolveCells(spelling.Id, spelling.Cells, levels, baseRow.Cells),
                baseRow.Id,
                spelling.Spelling));
        }

        return new Matrix(
            levels,
            file.Tiers.ToDictionary(t => t.Id, t => t.Name),
            file.Groups,
            file.Effects,
            file.Requires,
            file.Platforms,
            file.Exceptions,
            rows,
            file);
    }

    /// <summary>
    ///     Finds every key that a mapping of the text writes more than once, in any section, row, or cell.
    /// </summary>
    /// <param name="text">The YAML text.</param>
    /// <returns>One message for each repeated key.</returns>
    /// <exception cref="YamlException">The text is not YAML.</exception>
    private static List<string> DuplicateKeys(string text)
    {
        var problems = new List<string>();

        // One entry for each open collection: the keys seen so far of a mapping, or null for a sequence
        var open = new Stack<HashSet<string>?>();
        var expectKey = new Stack<bool>();
        using var reader = new StringReader(text);
        var parser = new Parser(reader);
        while (parser.MoveNext())
        {
            if (parser.Current is MappingEnd or SequenceEnd)
            {
                _ = open.Pop();
                _ = expectKey.Pop();
                continue;
            }

            if (parser.Current is not (Scalar or MappingStart or SequenceStart or AnchorAlias))
            {
                continue;
            }

            // A node is the key or the value of the mapping that holds it, and the next node of that mapping is the other
            if (open.Count > 0 && open.Peek() is { } keys)
            {
                var isKey = expectKey.Pop();
                expectKey.Push(!isKey);
                if (isKey && parser.Current is Scalar key && !keys.Add(key.Value))
                {
                    problems.Add($"line {key.Start.Line}: the key '{key.Value}' is written more than once");
                }
            }

            if (parser.Current is MappingStart)
            {
                open.Push([]);
                expectKey.Push(true);
            }
            else if (parser.Current is SequenceStart)
            {
                open.Push(null);
                expectKey.Push(false);
            }
        }

        return problems;
    }

    /// <summary>
    ///     Checks the shape of a deserialized file before anything is resolved: no section, entry, or cell is null (a
    ///     YAML null, or a key written without a value), and no identifier is defined twice. Every problem is collected
    ///     so that one run lists them all.
    /// </summary>
    /// <param name="file">The file as written.</param>
    /// <exception cref="MatrixException">The file has a null part or a duplicate identifier.</exception>
    private static void ValidateShape(MatrixFile file)
    {
        var problems = new List<string>();

        var levels = Present(file.Levels, "levels", problems);
        ValidateNames(levels, "levels", "a level name", problems);
        Unique(levels.Where(l => !string.IsNullOrWhiteSpace(l)), "levels", problems);

        var tiers = Present(file.Tiers, "tiers", problems);
        Unique(tiers.Select(t => t.Id), "tiers", problems);
        foreach (var tier in tiers.Where(t => t.Name is null))
        {
            problems.Add($"tiers: tier {tier.Id} has no name");
        }

        var groups = Present(file.Groups, "groups", problems);
        ValidateNames(groups.Select(g => g.Id), "groups", "a group id", problems);
        Unique(groups.Select(g => g.Id).Where(id => !string.IsNullOrWhiteSpace(id)), "groups", problems);
        foreach (var group in groups.Where(g => g.Title is null))
        {
            problems.Add($"groups: group '{group.Id}' has no title");
        }

        foreach (var (id, effect) in PresentEntries(file.Effects, "effects", problems))
        {
            if (effect.Kind is null || effect.Label is null)
            {
                problems.Add($"effects: '{id}' needs a kind and a label");
            }
        }

        _ = PresentEntries(file.Requires, "requires", problems);
        _ = PresentEntries(file.Platforms, "platforms", problems);
        _ = PresentEntries(file.Exceptions, "exceptions", problems);

        var rows = Present(file.Rows, "rows", problems);
        foreach (var row in rows)
        {
            var owner = $"row '{row.Id}'";
            _ = Present(row.Oracle, $"{owner}: 'oracle'", problems);
            _ = Present(row.Options, $"{owner}: 'options'", problems);
            _ = Present(row.Requires, $"{owner}: 'requires'", problems);
            _ = Present(row.Markers, $"{owner}: 'markers'", problems);
            ValidateScenario(row.Scenario, $"{owner}: 'scenario'", problems);
            foreach (var variant in Present(row.Variants, $"{owner}: 'variants'", problems))
            {
                ValidateScenario(variant, $"{owner}: a variant", problems);
            }

            ValidateCells(owner, row.Cells, problems);
        }

        var spellings = Present(file.Spellings, "spellings", problems);
        foreach (var spelling in spellings)
        {
            var owner = $"spelling '{spelling.Id}'";
            _ = Present(spelling.Requires, $"{owner}: 'requires'", problems);
            _ = Present(spelling.Markers, $"{owner}: 'markers'", problems);
            ValidateCells(owner, spelling.Cells, problems);
        }

        // Rows and spellings share one namespace: a spelling is a row of the heatmaps
        var rowIds = rows.Select(r => r.Id).Concat(spellings.Select(s => s.Id)).ToList();
        ValidateNames(rowIds, "rows", "a row or spelling id", problems);
        Unique(rowIds.Where(id => !string.IsNullOrWhiteSpace(id)), "rows", problems);

        if (problems.Count > 0)
        {
            throw new MatrixException("the matrix does not follow the schema: " + string.Join("; ", problems));
        }
    }

    /// <summary>
    ///     Checks one scenario: it must exist, and its deny patterns, when written, must all hold a value.
    /// </summary>
    /// <param name="scenario">The scenario as written, or <see langword="null"/>.</param>
    /// <param name="owner">The scenario's owner, for messages.</param>
    /// <param name="problems">Receives the problems.</param>
    private static void ValidateScenario(ScenarioSpec? scenario, string owner, List<string> problems)
    {
        if (scenario is null)
        {
            problems.Add($"{owner} has no value");
            return;
        }

        if (scenario.Deny is not null)
        {
            _ = Present(scenario.Deny, $"{owner}: 'deny'", problems);
        }
    }

    /// <summary>
    ///     Checks the cells of a row, and the cells of the platform outcomes of each, recursively.
    /// </summary>
    /// <param name="owner">The owner of the cells, for messages.</param>
    /// <param name="cells">The cells as written, by level, or <see langword="null"/>.</param>
    /// <param name="problems">Receives the problems.</param>
    private static void ValidateCells(string owner, Dictionary<string, CellSpec>? cells, List<string> problems)
    {
        foreach (var (level, cell) in PresentEntries(cells, $"{owner}: 'cells'", problems))
        {
            var where = $"{owner}, level '{level}'";
            if (cell.Requires is not null)
            {
                _ = Present(cell.Requires, $"{where}: 'requires'", problems);
            }

            if (cell.As is not null)
            {
                ValidateScenario(cell.As, $"{where}: 'as'", problems);
            }

            if (cell.On is not null)
            {
                ValidateCells(where + " on", cell.On, problems);
            }
        }
    }

    /// <summary>
    ///     Gives the entries of a list section, reporting a section that has no value and every entry that has none.
    /// </summary>
    /// <typeparam name="T">The type of an entry.</typeparam>
    /// <param name="items">The list as written, or <see langword="null"/>.</param>
    /// <param name="section">The section, for messages.</param>
    /// <param name="problems">Receives the problems.</param>
    /// <returns>The entries that hold a value.</returns>
    private static List<T> Present<T>(List<T>? items, string section, List<string> problems)
        where T : class
    {
        if (items is null)
        {
            problems.Add($"{section} has no value (write [] for none)");
            return [];
        }

        var present = items.Where(item => item is not null).ToList();
        if (present.Count != items.Count)
        {
            problems.Add($"{section} holds an entry without a value");
        }

        return present;
    }

    /// <summary>
    ///     Gives the entries of a mapping section, reporting a section that has no value and every key that has none.
    /// </summary>
    /// <typeparam name="T">The type of a value.</typeparam>
    /// <param name="entries">The mapping as written, or <see langword="null"/>.</param>
    /// <param name="section">The section, for messages.</param>
    /// <param name="problems">Receives the problems.</param>
    /// <returns>The entries that hold a value.</returns>
    private static List<(string Key, T Value)> PresentEntries<T>(Dictionary<string, T>? entries, string section, List<string> problems)
        where T : class
    {
        if (entries is null)
        {
            problems.Add($"{section} has no value (write {{}} for none)");
            return [];
        }

        var present = new List<(string Key, T Value)>();
        foreach (var (key, value) in entries)
        {
            if (value is null)
            {
                problems.Add($"{section}: '{key}' has no value");
            }
            else
            {
                present.Add((key, value));
            }
        }

        return present;
    }

    /// <summary>
    ///     Reports every identifier that is blank.
    /// </summary>
    /// <param name="names">The identifiers.</param>
    /// <param name="section">The section, for messages.</param>
    /// <param name="what">What an identifier names, for messages.</param>
    /// <param name="problems">Receives the problems.</param>
    private static void ValidateNames(IEnumerable<string?> names, string section, string what, List<string> problems)
    {
        if (names.Any(string.IsNullOrWhiteSpace))
        {
            problems.Add($"{section}: {what} is missing or blank");
        }
    }

    /// <summary>
    ///     Reports every identifier that is defined more than once.
    /// </summary>
    /// <typeparam name="T">The type of an identifier.</typeparam>
    /// <param name="ids">The identifiers.</param>
    /// <param name="section">The section, for messages.</param>
    /// <param name="problems">Receives the problems.</param>
    private static void Unique<T>(IEnumerable<T> ids, string section, List<string> problems)
        where T : notnull
    {
        foreach (var duplicate in ids.GroupBy(id => id).Where(g => g.Count() > 1))
        {
            problems.Add($"{section}: the id '{duplicate.Key}' is defined more than once");
        }
    }

    /// <summary>
    ///     Resolves the cells of a row in the order of the levels; a level that is not written is the base row's cell.
    /// </summary>
    /// <param name="id">The row identifier, for messages.</param>
    /// <param name="cells">The cells as written, by level.</param>
    /// <param name="levels">The levels.</param>
    /// <param name="baseCells">The cells of the base row for a spelling row, otherwise <see langword="null"/>.</param>
    /// <returns>One cell per level.</returns>
    private static List<Cell> ResolveCells(string id, Dictionary<string, CellSpec> cells, IReadOnlyList<string> levels, IReadOnlyList<Cell>? baseCells)
    {
        var unknown = cells.Keys.FirstOrDefault(k => !levels.Contains(k));
        if (unknown is not null)
        {
            throw new MatrixException($"row '{id}': '{unknown}' is not a level ({string.Join(", ", levels)})");
        }

        var resolved = new List<Cell>();
        for (var i = 0; i < levels.Count; i++)
        {
            if (!cells.TryGetValue(levels[i], out var cell))
            {
                resolved.Add(baseCells?[i] ?? throw new MatrixException($"row '{id}': the cell of level '{levels[i]}' is missing"));
                continue;
            }

            resolved.Add(ResolveCell(id, levels[i], cell));
        }

        return resolved;
    }

    /// <summary>
    ///     Resolves one cell, which must hold exactly one of allow, refuse, config, or na.
    /// </summary>
    /// <param name="id">The row identifier, for messages.</param>
    /// <param name="level">The level, for messages.</param>
    /// <param name="cell">The cell as written.</param>
    /// <returns>The resolved cell.</returns>
    private static Cell ResolveCell(string id, string level, CellSpec cell)
    {
        var given = new[]
        {
            (CellKind.Allow, cell.Allow), (CellKind.Refuse, cell.Refuse), (CellKind.Config, cell.Config), (CellKind.NotApplicable, cell.Na),
        }.Where(p => p.Item2 is not null).ToList();
        if (given.Count != 1)
        {
            throw new MatrixException($"row '{id}', level '{level}': a cell holds exactly one of allow, refuse, config, na");
        }

        var onPlatform = cell.On?.ToDictionary(p => p.Key, p => ResolveCell(id, level + " on " + p.Key, p.Value));
        return new Cell(given[0].Item1, given[0].Item2!, cell.Requires ?? [], cell.As, cell.Note, onPlatform);
    }
}
