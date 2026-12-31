using System.Text.Json;
using System.Text.Json.Nodes;

namespace DemaConsulting.FileScope.SecurityMatrix;

/// <summary>
///     Draws the matrix as Vega-Lite sources: the global staircase proof (ordering 1: tiers from ordinary to opted in,
///     the operation band within a tier, the spellings last) and the operation-band lookup (ordering 2). Both are drawn
///     from the same rows, so they cannot disagree; the output is byte-stable (no timestamps, fixed order).
/// </summary>
internal static class HeatmapGenerator
{
    /// <summary>The category of an allowed cell by the kind of its effect, and of the other cells, with its color.</summary>
    private static readonly (string Category, string Color)[] Palette =
    [
        ("allowed", "#d6f0df"),
        ("acts on target", "#d3e6fb"),
        ("acts on the name", "#fdeec6"),
        ("refused", "#ee8f85"),
        ("refused at every level", "#e6c9c6"),
        ("n/a or config error", "#e3d9f2"),
    ];

    /// <summary>The options of the serializer: indented, no escaping of text that needs none.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    ///     Builds the figures of both orderings, after the staircase check: a picture of an unsound model is never drawn.
    /// </summary>
    /// <param name="matrix">The loaded matrix.</param>
    /// <param name="splitRows">The most rows of one figure, or 0 for one figure per ordering.</param>
    /// <returns>The file name and the text of every figure, in a fixed order.</returns>
    /// <exception cref="MatrixException">The matrix does not pass the checks; the message lists every violation.</exception>
    public static IReadOnlyList<(string FileName, string Text)> Generate(Matrix matrix, int splitRows)
    {
        var problems = MatrixCheck.Run(matrix);
        if (problems.Count > 0)
        {
            throw new MatrixException(
                string.Join('\n', problems.Select(p => "security-matrix: " + p)) + "\nthe matrix is not sound; nothing was generated");
        }

        var groupIndex = matrix.Groups.Select((g, i) => (g.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var indexed = matrix.Rows.Select((r, i) => (Row: r, Index: i)).ToList();

        var global = indexed
            .OrderBy(p => p.Row.IsSpelling ? int.MaxValue : p.Row.Tier)
            .ThenBy(p => groupIndex[p.Row.Group])
            .ThenBy(p => p.Index)
            .Select(p => p.Row)
            .ToList();
        var bands = indexed
            .OrderBy(p => groupIndex[p.Row.Group])
            .ThenBy(p => p.Row.Tier)
            .ThenBy(p => p.Index)
            .Select(p => p.Row)
            .ToList();

        var outputs = new List<(string, string)>();
        outputs.AddRange(Figures(
            "heatmap-global",
            "The staircase: tiers from ordinary to unusual, operation group within a tier",
            global,
            r => r.IsSpelling ? "spelling" : "tier " + r.Tier,
            r => r.IsSpelling ? "Spellings: the same entry named differently" : $"{r.Tier} {matrix.Tiers[r.Tier]}",
            r => r.IsSpelling ? r.Title : $"{Capitalize(r.Group)}: {r.Title}",
            matrix,
            splitRows));
        outputs.AddRange(Figures(
            "heatmap-bands",
            "Lookup by operation: operation groups, tier T0 to T6 within a group",
            bands,
            r => r.Group,
            r => matrix.Groups.First(g => g.Id == r.Group).Title,
            r => $"T{r.Tier} {r.Title}",
            matrix,
            splitRows));
        return outputs;
    }

    /// <summary>
    ///     Builds the figure or figures of one ordering.
    /// </summary>
    /// <param name="name">The base of the file name.</param>
    /// <param name="title">The title of the figure.</param>
    /// <param name="rows">The rows in the order of the ordering.</param>
    /// <param name="sectionKey">Tells the section a row belongs to (rows of one section are consecutive).</param>
    /// <param name="sectionTitle">Gives the title of the section of a row.</param>
    /// <param name="label">Gives the row label.</param>
    /// <param name="matrix">The matrix.</param>
    /// <param name="splitRows">The most rows of one figure, or 0 for one figure.</param>
    /// <returns>The file name and the text of each figure.</returns>
    private static IEnumerable<(string, string)> Figures(
        string name,
        string title,
        List<MatrixRow> rows,
        Func<MatrixRow, string> sectionKey,
        Func<MatrixRow, string> sectionTitle,
        Func<MatrixRow, string> label,
        Matrix matrix,
        int splitRows)
    {
        var sections = rows.GroupBy(sectionKey, (key, group) => group.ToList()).ToList();
        var parts = new List<List<List<MatrixRow>>>();
        foreach (var section in sections)
        {
            if (parts.Count == 0 || (splitRows > 0 && parts[^1].Sum(s => s.Count) + section.Count > splitRows))
            {
                parts.Add([]);
            }

            parts[^1].Add(section);
        }

        for (var p = 0; p < parts.Count; p++)
        {
            var fileName = parts.Count == 1 ? name : $"{name}-{p + 1}";
            var figureTitle = parts.Count == 1 ? title : $"{title} (part {p + 1} of {parts.Count})";
            var spec = Spec(figureTitle, parts[p], sectionTitle, label, matrix);
            var text = JsonSerializer.Serialize(spec, JsonOptions).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
            yield return (fileName + ".vl.json", text);
        }
    }

    /// <summary>
    ///     Builds the Vega-Lite specification of one figure.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="sections">The sections of the figure, each a list of consecutive rows.</param>
    /// <param name="sectionTitle">Gives the title of the section of a row.</param>
    /// <param name="label">Gives the row label.</param>
    /// <param name="matrix">The matrix.</param>
    /// <returns>The specification.</returns>
    private static JsonObject Spec(
        string title,
        List<List<MatrixRow>> sections,
        Func<MatrixRow, string> sectionTitle,
        Func<MatrixRow, string> label,
        Matrix matrix)
    {
        var data = new JsonArray();
        var order = 0;
        for (var s = 0; s < sections.Count; s++)
        {
            foreach (var row in sections[s])
            {
                for (var i = 0; i < matrix.Levels.Count; i++)
                {
                    var (text, category) = Describe(row, row.Cells[i], matrix);
                    if (row.Cells[i].HasPlatformDifference)
                    {
                        // The outcome shown is the one of the platforms without the difference; the dagger says there is another
                        text += " †";
                    }

                    data.Add(new JsonObject
                    {
                        ["section"] = sectionTitle(sections[s][0]),
                        ["sectionOrder"] = s,
                        ["row"] = label(row),
                        ["order"] = order,
                        ["level"] = Capitalize(matrix.Levels[i]),
                        ["text"] = text,
                        ["category"] = category,
                    });
                }

                order++;
            }
        }

        var domain = new JsonArray();
        var range = new JsonArray();
        foreach (var (category, color) in Palette)
        {
            domain.Add(category);
            range.Add(color);
        }

        return new JsonObject
        {
            ["$schema"] = "https://vega.github.io/schema/vega-lite/v5.json",
            ["title"] = new JsonObject { ["text"] = title, ["fontSize"] = 15 },
            ["data"] = new JsonObject { ["values"] = data },
            ["facet"] = new JsonObject
            {
                ["row"] = new JsonObject
                {
                    ["field"] = "section",
                    ["type"] = "ordinal",
                    ["sort"] = new JsonObject { ["field"] = "sectionOrder" },
                    ["header"] = new JsonObject
                    {
                        ["title"] = null,
                        ["labelAngle"] = 270,
                        ["labelOrient"] = "left",
                        ["labelAlign"] = "center",
                        ["labelFontSize"] = 12,
                        ["labelFontWeight"] = "bold",
                        ["labelLimit"] = 330,
                    },
                },
            },
            ["spec"] = new JsonObject
            {
                ["width"] = 450,
                ["height"] = new JsonObject { ["step"] = 22 },
                ["encoding"] = new JsonObject
                {
                    ["y"] = new JsonObject
                    {
                        ["field"] = "row",
                        ["type"] = "ordinal",
                        ["sort"] = new JsonObject { ["field"] = "order" },
                        ["axis"] = new JsonObject { ["title"] = null, ["labelLimit"] = 380, ["labelFontSize"] = 11 },
                    },
                    ["x"] = new JsonObject
                    {
                        ["field"] = "level",
                        ["type"] = "nominal",
                        ["sort"] = new JsonArray(matrix.Levels.Select(l => (JsonNode)Capitalize(l)).ToArray()),
                        ["axis"] = new JsonObject { ["title"] = null, ["orient"] = "top", ["labelAngle"] = 0, ["labelFontSize"] = 13 },
                    },
                },
                ["layer"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["mark"] = new JsonObject { ["type"] = "rect", ["stroke"] = "white", ["strokeWidth"] = 2 },
                        ["encoding"] = new JsonObject
                        {
                            ["color"] = new JsonObject
                            {
                                ["field"] = "category",
                                ["type"] = "nominal",
                                ["scale"] = new JsonObject { ["domain"] = domain, ["range"] = range },
                                ["legend"] = new JsonObject
                                {
                                    ["title"] = null,
                                    ["orient"] = "bottom",
                                    ["direction"] = "horizontal",
                                    ["labelFontSize"] = 11,
                                },
                            },
                        },
                    },
                    new JsonObject
                    {
                        ["mark"] = new JsonObject { ["type"] = "text", ["fontSize"] = 11 },
                        ["encoding"] = new JsonObject { ["text"] = new JsonObject { ["field"] = "text", ["type"] = "nominal" } },
                    },
                },
            },
            ["resolve"] = new JsonObject { ["scale"] = new JsonObject { ["y"] = "independent" } },
            ["config"] = new JsonObject
            {
                ["view"] = new JsonObject { ["stroke"] = null },
                ["axis"] = new JsonObject { ["domain"] = false, ["ticks"] = false },
            },
        };
    }

    /// <summary>
    ///     Gives the text and the color category of a cell. A cell that refuses in a row refused at every level is not a
    ///     decision of the level and gets the muted color; a refusal in any other row is the strong red of the staircase.
    ///     A cell whose outcome differs on a platform is drawn with the outcome of the other platforms; the caller marks it.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="cell">The cell.</param>
    /// <param name="matrix">The matrix.</param>
    /// <returns>The text and the category.</returns>
    private static (string Text, string Category) Describe(MatrixRow row, Cell cell, Matrix matrix)
    {
        switch (cell.Kind)
        {
            case CellKind.Allow:
                var effect = matrix.Effects[cell.Value];
                var category = effect.Kind switch
                {
                    "target" => "acts on target",
                    "name" => "acts on the name",
                    _ => "allowed",
                };
                return (effect.Label, category);
            case CellKind.Refuse:
                return (cell.Value, row.RefusedAtEveryLevel ? "refused at every level" : "refused");
            case CellKind.Config:
                return (cell.Value, "n/a or config error");
            default:
                return ("n/a: " + cell.Value.Replace('-', ' '), "n/a or config error");
        }
    }

    /// <summary>
    ///     Upper-cases the first letter of a word.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <returns>The word with a capital first letter.</returns>
    private static string Capitalize(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];
}
