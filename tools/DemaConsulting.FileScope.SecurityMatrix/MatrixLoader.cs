using YamlDotNet.Core;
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
        MatrixFile file;
        try
        {
            file = deserializer.Deserialize<MatrixFile>(text);
        }
        catch (YamlException ex)
        {
            throw new MatrixException($"the matrix is not valid at line {ex.Start.Line}: {ex.InnerException?.Message ?? ex.Message}", ex);
        }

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
                baseRow.Title + " (" + spelling.Spelling + ")",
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
