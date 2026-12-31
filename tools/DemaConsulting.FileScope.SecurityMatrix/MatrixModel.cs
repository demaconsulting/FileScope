namespace DemaConsulting.FileScope.SecurityMatrix;

/// <summary>
///     What a cell of the matrix says about one scenario at one level.
/// </summary>
internal enum CellKind
{
    /// <summary>The operation is allowed and has the stated effect.</summary>
    Allow,

    /// <summary>The operation is refused with the stated fault.</summary>
    Refuse,

    /// <summary>The scope or the call is a configuration error at this level, not an access decision.</summary>
    Config,

    /// <summary>The scenario has nothing to decide at this level.</summary>
    NotApplicable,
}

/// <summary>
///     The closed description of one scenario the tests execute: an operation, the entries it meets, and the scope.
/// </summary>
/// <remarks>
///     Every member is optional in the file; a member that a cell's <c>as</c> block names replaces the row's member for
///     that level only.
/// </remarks>
internal sealed class ScenarioSpec
{
    /// <summary>Gets or sets the operation (read, write, create-new, create-folder, delete, move, ...).</summary>
    public string? Op { get; set; }

    /// <summary>Gets or sets how the final name is reached (plain, missing, link-in, link-out, escape, mount, network).</summary>
    public string? Way { get; set; }

    /// <summary>Gets or sets the entry at the final name (missing, file, folder, link-in, hard, ...).</summary>
    public string? Final { get; set; }

    /// <summary>Gets or sets the entry at the destination of a move.</summary>
    public string? Dst { get; set; }

    /// <summary>Gets or sets a value indicating whether a move may replace the destination.</summary>
    public bool? Overwrite { get; set; }

    /// <summary>Gets or sets the named fixture that holds the entries (the plain tree when absent).</summary>
    public string? Tree { get; set; }

    /// <summary>Gets or sets the path as written, relative to the root (it may hold the tokens {root}, {outside}, {base}, {other}, {high}, {low}, {fffe}, {overlong}).</summary>
    public string? Path { get; set; }

    /// <summary>Gets or sets the destination path of a move as written.</summary>
    public string? To { get; set; }

    /// <summary>Gets or sets the deny patterns of the scope.</summary>
    public List<string>? Deny { get; set; }

    /// <summary>
    ///     Returns a copy of this scenario in which every member that <paramref name="replacement"/> sets is replaced.
    /// </summary>
    /// <param name="replacement">The members to replace, or <see langword="null"/> for none.</param>
    /// <returns>The merged scenario.</returns>
    public ScenarioSpec With(ScenarioSpec? replacement) => new()
    {
        Op = replacement?.Op ?? Op,
        Way = replacement?.Way ?? Way,
        Final = replacement?.Final ?? Final,
        Dst = replacement?.Dst ?? Dst,
        Overwrite = replacement?.Overwrite ?? Overwrite,
        Tree = replacement?.Tree ?? Tree,
        Path = replacement?.Path ?? Path,
        To = replacement?.To ?? To,
        Deny = replacement?.Deny ?? Deny,
    };
}

/// <summary>
///     A cell as written in the file: exactly one of allow, refuse, config, or na.
/// </summary>
internal sealed class CellSpec
{
    /// <summary>Gets or sets the effect of an allowed operation.</summary>
    public string? Allow { get; set; }

    /// <summary>Gets or sets the fault of a refusal.</summary>
    public string? Refuse { get; set; }

    /// <summary>Gets or sets the fault of a configuration error.</summary>
    public string? Config { get; set; }

    /// <summary>Gets or sets the reason the cell is not applicable.</summary>
    public string? Na { get; set; }

    /// <summary>Gets or sets the extra conditions only this cell needs.</summary>
    public List<string>? Requires { get; set; }

    /// <summary>Gets or sets the members of the scenario that this level replaces (a stated stand-in).</summary>
    public ScenarioSpec? As { get; set; }

    /// <summary>Gets or sets a note for the reader.</summary>
    public string? Note { get; set; }

    /// <summary>
    ///     Gets or sets the outcomes that differ on a platform, by platform condition: where the condition holds the cell
    ///     says this instead of what it says otherwise (marker platform-difference).
    /// </summary>
    public Dictionary<string, CellSpec>? On { get; set; }
}

/// <summary>A tier, defined by what the entry is.</summary>
internal sealed class TierSpec
{
    /// <summary>Gets or sets the tier number.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the tier name.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>An operation band of the lookup picture.</summary>
internal sealed class GroupSpec
{
    /// <summary>Gets or sets the identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;
}

/// <summary>An allowed outcome: its hue and its cell text.</summary>
internal sealed class EffectSpec
{
    /// <summary>Gets or sets the kind: plain, target, or name.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Gets or sets the cell text.</summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>A row as written in the file.</summary>
internal sealed class RowSpec
{
    /// <summary>Gets or sets the identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the tier.</summary>
    public int Tier { get; set; }

    /// <summary>Gets or sets the operation band.</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>Gets or sets the title printed on the heatmap.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the identifiers of the oracle scenarios the row covers.</summary>
    public List<string> Oracle { get; set; } = [];

    /// <summary>Gets or sets the scenario.</summary>
    public ScenarioSpec Scenario { get; set; } = new();

    /// <summary>Gets or sets the extra scenarios that must give the same three cells.</summary>
    public List<ScenarioSpec> Variants { get; set; } = [];

    /// <summary>Gets or sets the options (read-only, allow-hard-links, accept-reduced).</summary>
    public List<string> Options { get; set; } = [];

    /// <summary>Gets or sets the conditions the machine must meet for any cell of the row.</summary>
    public List<string> Requires { get; set; } = [];

    /// <summary>Gets or sets the exceptions the row declares.</summary>
    public List<string> Markers { get; set; } = [];

    /// <summary>Gets or sets the cells by level.</summary>
    public Dictionary<string, CellSpec> Cells { get; set; } = [];
}

/// <summary>A row that spells the scenario of another row differently.</summary>
internal sealed class SpellingSpec
{
    /// <summary>Gets or sets the identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the identifier of the row whose scenario is spelled.</summary>
    public string Base { get; set; } = string.Empty;

    /// <summary>Gets or sets the kind of spelling.</summary>
    public string Spelling { get; set; } = string.Empty;

    /// <summary>Gets or sets the path as written for this spelling.</summary>
    public string? Path { get; set; }

    /// <summary>Gets or sets the destination path as written for this spelling.</summary>
    public string? To { get; set; }

    /// <summary>Gets or sets the extra conditions of the spelling.</summary>
    public List<string> Requires { get; set; } = [];

    /// <summary>Gets or sets the exceptions the row declares.</summary>
    public List<string> Markers { get; set; } = [];

    /// <summary>Gets or sets the cells that differ from the base row, by level.</summary>
    public Dictionary<string, CellSpec> Cells { get; set; } = [];
}

/// <summary>The file as written.</summary>
internal sealed class MatrixFile
{
    /// <summary>Gets or sets the schema number.</summary>
    public int Schema { get; set; }

    /// <summary>Gets or sets the levels, in increasing strictness.</summary>
    public List<string> Levels { get; set; } = [];

    /// <summary>Gets or sets the tiers.</summary>
    public List<TierSpec> Tiers { get; set; } = [];

    /// <summary>Gets or sets the operation bands.</summary>
    public List<GroupSpec> Groups { get; set; } = [];

    /// <summary>Gets or sets the allowed outcomes by identifier.</summary>
    public Dictionary<string, EffectSpec> Effects { get; set; } = [];

    /// <summary>Gets or sets the machine conditions by identifier, with the reason each can be unmet.</summary>
    public Dictionary<string, string> Requires { get; set; } = [];

    /// <summary>Gets or sets the platform conditions by identifier, with the platform and the fact each names.</summary>
    public Dictionary<string, string> Platforms { get; set; } = [];

    /// <summary>Gets or sets the kinds of exception by identifier, with the text the document prints.</summary>
    public Dictionary<string, string> Exceptions { get; set; } = [];

    /// <summary>Gets or sets the rows.</summary>
    public List<RowSpec> Rows { get; set; } = [];

    /// <summary>Gets or sets the spelling rows.</summary>
    public List<SpellingSpec> Spellings { get; set; } = [];
}

/// <summary>One resolved cell.</summary>
/// <param name="Kind">What the cell says.</param>
/// <param name="Value">The effect (allow), the fault (refuse, config), or the reason (na).</param>
/// <param name="Requires">The extra conditions of the cell.</param>
/// <param name="As">The scenario members this level replaces, or <see langword="null"/>.</param>
/// <param name="Note">A note for the reader, or <see langword="null"/>.</param>
/// <param name="OnPlatform">The outcomes that differ where a platform condition holds, by condition, or <see langword="null"/>.</param>
internal sealed record Cell(
    CellKind Kind,
    string Value,
    IReadOnlyList<string> Requires,
    ScenarioSpec? As,
    string? Note,
    IReadOnlyDictionary<string, Cell>? OnPlatform = null)
{
    /// <summary>Gets a value indicating whether the outcome differs on a platform.</summary>
    public bool HasPlatformDifference => OnPlatform is { Count: > 0 };

    /// <summary>
    ///     Gives the cell as it reads where a platform condition holds.
    /// </summary>
    /// <param name="platform">The platform condition, or <see langword="null"/> for the cell as it reads everywhere else.</param>
    /// <returns>The outcome for the platform, or this cell when it does not differ there.</returns>
    public Cell On(string? platform) =>
        platform is not null && OnPlatform is not null && OnPlatform.TryGetValue(platform, out var other) ? other : this with { OnPlatform = null };

    /// <summary>Gets a value indicating whether the cell is an access decision (an allowance or a refusal).</summary>
    public bool IsDecision => Kind is CellKind.Allow or CellKind.Refuse;

    /// <summary>Gets a value indicating whether the cell refuses.</summary>
    public bool IsRefusal => Kind == CellKind.Refuse;
}

/// <summary>One resolved row, with its scenario and its three cells.</summary>
/// <param name="Id">The identifier.</param>
/// <param name="Tier">The tier.</param>
/// <param name="Group">The operation band.</param>
/// <param name="Title">The title printed on the heatmap.</param>
/// <param name="Oracle">The oracle scenarios the row covers.</param>
/// <param name="Scenario">The scenario.</param>
/// <param name="Variants">The extra scenarios that must give the same cells.</param>
/// <param name="Options">The options.</param>
/// <param name="Requires">The conditions for any cell of the row.</param>
/// <param name="Markers">The exceptions the row declares.</param>
/// <param name="Cells">The cells, one per level in the order of the levels.</param>
/// <param name="BaseId">The identifier of the row this one spells differently, or <see langword="null"/>.</param>
/// <param name="Spelling">The kind of spelling, or <see langword="null"/>.</param>
internal sealed record MatrixRow(
    string Id,
    int Tier,
    string Group,
    string Title,
    IReadOnlyList<string> Oracle,
    ScenarioSpec Scenario,
    IReadOnlyList<ScenarioSpec> Variants,
    IReadOnlyList<string> Options,
    IReadOnlyList<string> Requires,
    IReadOnlyList<string> Markers,
    IReadOnlyList<Cell> Cells,
    string? BaseId,
    string? Spelling)
{
    /// <summary>Gets a value indicating whether the row spells the scenario of another row differently.</summary>
    public bool IsSpelling => BaseId is not null;

    /// <summary>
    ///     Gets a value indicating whether the row is refused at every level: every cell is a refusal. It is then no
    ///     decision of the level (the entry is refused whatever the level).
    /// </summary>
    public bool RefusedAtEveryLevel => Cells.All(c => c.IsRefusal);

    /// <summary>
    ///     Gets the index of the first level that refuses, ignoring cells that are no access decision, or the number of
    ///     cells when no level refuses.
    /// </summary>
    public int Boundary
    {
        get
        {
            for (var i = 0; i < Cells.Count; i++)
            {
                if (Cells[i].IsRefusal)
                {
                    return i;
                }
            }

            return Cells.Count;
        }
    }
}

/// <summary>The loaded matrix: the vocabularies and the resolved rows in file order (rows, then spelling rows).</summary>
/// <param name="Levels">The levels in increasing strictness.</param>
/// <param name="Tiers">The tiers by number.</param>
/// <param name="Groups">The operation bands in order.</param>
/// <param name="Effects">The allowed outcomes.</param>
/// <param name="Requires">The machine conditions and their reasons.</param>
/// <param name="Platforms">The platform conditions and what each names.</param>
/// <param name="Exceptions">The kinds of exception and their text.</param>
/// <param name="Rows">The resolved rows.</param>
/// <param name="File">The file as written.</param>
internal sealed record Matrix(
    IReadOnlyList<string> Levels,
    IReadOnlyDictionary<int, string> Tiers,
    IReadOnlyList<GroupSpec> Groups,
    IReadOnlyDictionary<string, EffectSpec> Effects,
    IReadOnlyDictionary<string, string> Requires,
    IReadOnlyDictionary<string, string> Platforms,
    IReadOnlyDictionary<string, string> Exceptions,
    IReadOnlyList<MatrixRow> Rows,
    MatrixFile File)
{
    /// <summary>
    ///     Gives the matrix as it reads where a platform condition holds: every cell that differs there says the
    ///     platform's outcome. The staircase must hold for it as for the matrix everywhere else.
    /// </summary>
    /// <param name="platform">The platform condition.</param>
    /// <returns>The matrix for the platform.</returns>
    public Matrix For(string platform) =>
        this with { Rows = [.. Rows.Select(r => r with { Cells = [.. r.Cells.Select(c => c.On(platform))] })] };
}

/// <summary>Reports a matrix file that cannot be read.</summary>
public sealed class MatrixException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="MatrixException"/> class.</summary>
    /// <param name="message">What is wrong.</param>
    public MatrixException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MatrixException"/> class.</summary>
    /// <param name="message">What is wrong.</param>
    /// <param name="inner">The cause.</param>
    public MatrixException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
