using DemaConsulting.FileScope.SecurityMatrix;

namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of the guards of the security matrix: the staircase check (<c>MatrixCheck</c>, the lint step
///     <c>security-matrix</c>) and the heatmap generator are run in process on small matrices written in the tests, each
///     with one fault, and must report exactly that fault. They assert no text of a checked-in file; the matrix of the
///     repository is run by <c>FileScopeTests.SecurityMatrix</c> and by the lint step itself.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>The name of the platform condition the matrices of these tests use.</summary>
    private const string MatrixPlatform = "p-ambiguous";

    /// <summary>
    ///     Validates that the check passes a sound matrix, so that the faults below are the only reason the others fail.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixCheck_SoundMatrix_NoViolation()
    {
        // Arrange: tier 0 never refuses, tier 1 first refuses at block
        var matrix = MatrixLoader.Parse(MatrixText(
            MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"),
            MatrixRowText("b", 1, "{allow: allowed}", "{allow: allowed}", "{refuse: LinkRefused}")));

        // Act
        var problems = MatrixCheck.Run(matrix);

        // Assert
        Assert.Empty(problems);
    }

    /// <summary>
    ///     Validates that a row in which a stricter level allows what a looser level refuses fails the check.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixCheck_StricterLevelAllowsWhatLooserRefuses_Fails()
    {
        // Arrange: within refuses and block allows again
        var matrix = MatrixLoader.Parse(MatrixText(
            MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"),
            MatrixRowText("b", 1, "{allow: allowed}", "{refuse: LinkRefused}", "{allow: allowed}")));

        // Act
        var problems = MatrixCheck.Run(matrix);

        // Assert
        Assert.Equal(["row 'b': block allows what a looser level refuses"], problems);
    }

    /// <summary>
    ///     Validates that a tier whose first refusing level is stricter than the one of an earlier tier fails the check
    ///     (the refused region would shrink going down the tiers).
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixCheck_TierRefusesAtAStricterLevelThanAnEarlierTier_Fails()
    {
        // Arrange: tier 0 first refuses at within, tier 1 only at block
        var matrix = MatrixLoader.Parse(MatrixText(
            MatrixRowText("a", 0, "{allow: allowed}", "{refuse: LinkRefused}", "{refuse: LinkRefused}"),
            MatrixRowText("b", 1, "{allow: allowed}", "{allow: allowed}", "{refuse: LinkRefused}")));

        // Act
        var problems = MatrixCheck.Run(matrix);

        // Assert
        Assert.Equal(["tier 1: first refused at block, later than tier 0 at within"], problems);
    }

    /// <summary>
    ///     Validates that an exception to the staircase that a row does not declare fails the check.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixCheck_UndeclaredException_Fails()
    {
        // Arrange: a configuration error at follow, and no declaration of it
        var matrix = MatrixLoader.Parse(MatrixText(
            MatrixRowText("a", 0, "{config: InvalidOption}", "{allow: allowed}", "{allow: allowed}")));

        // Act
        var problems = MatrixCheck.Run(matrix);

        // Assert
        Assert.Equal(["row 'a': an exception of kind 'config-error' occurs and is not declared in 'markers'"], problems);
    }

    /// <summary>
    ///     Validates that a declared exception that no longer occurs in its row fails the check.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixCheck_StaleDeclaredException_Fails()
    {
        // Arrange: the row declares a configuration error that none of its cells is
        var matrix = MatrixLoader.Parse(MatrixText(
            MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}", "config-error")));

        // Act
        var problems = MatrixCheck.Run(matrix);

        // Assert
        Assert.Equal(["row 'a': 'markers' declares 'config-error', which does not occur in the row"], problems);
    }

    /// <summary>
    ///     Validates that the staircase is also checked for the matrix as it reads on a platform that a cell states a
    ///     different outcome for: a matrix that is sound everywhere else but breaks the monotone rule there fails.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixCheck_PlatformOutcomeBreaksTheStaircase_Fails()
    {
        // Arrange: sound as written, but where the platform condition holds block allows what within refuses
        var matrix = MatrixLoader.Parse(MatrixText(
            [
                MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"),
                MatrixRowText(
                    "b",
                    1,
                    "{allow: allowed}",
                    "{refuse: LinkRefused}",
                    "{refuse: LinkRefused, on: {" + MatrixPlatform + ": {allow: allowed}}}",
                    "platform-difference"),
            ],
            usePlatform: true));

        // Act
        var problems = MatrixCheck.Run(matrix);

        // Assert
        Assert.Equal([$"[where {MatrixPlatform}] row 'b': block allows what a looser level refuses"], problems);
    }

    /// <summary>
    ///     Validates that the heatmap generator refuses to draw a matrix that fails the check, so that a picture of an
    ///     unsound model is never produced.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixHeatmap_UnsoundMatrix_RefusedNothingDrawn()
    {
        // Arrange: the staircase is broken in row 'b'
        var matrix = MatrixLoader.Parse(MatrixText(
            MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"),
            MatrixRowText("b", 1, "{allow: allowed}", "{refuse: LinkRefused}", "{allow: allowed}")));

        // Act
        var exception = Assert.Throws<MatrixException>(() => HeatmapGenerator.Generate(matrix, 0));

        // Assert
        Assert.Contains("row 'b': block allows what a looser level refuses", exception.Message, StringComparison.Ordinal);
        Assert.Contains("nothing was generated", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that a cell whose outcome differs on a platform is marked with a dagger in both heatmaps, and a cell
    ///     that does not differ is not.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixHeatmap_PlatformDifference_MarkedWithDaggerInBothFigures()
    {
        // Arrange: one cell that differs on a platform and the rest that do not; sound on both readings
        var matrix = MatrixLoader.Parse(MatrixText(
            [
                MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"),
                MatrixRowText(
                    "b",
                    1,
                    "{allow: allowed}",
                    "{allow: allowed}",
                    "{refuse: LinkRefused, on: {" + MatrixPlatform + ": {refuse: Denied}}}",
                    "platform-difference"),
            ],
            usePlatform: true));

        // Act
        var figures = HeatmapGenerator.Generate(matrix, 0);

        // Assert
        Assert.Equal(2, figures.Count);
        Assert.All(figures, figure =>
        {
            Assert.Contains("\"text\": \"LinkRefused †\"", figure.Text, StringComparison.Ordinal);
            Assert.Equal(1, figure.Text.Count(c => c == '†'));
        });
    }

    /// <summary>
    ///     Validates that an empty matrix file is reported as a matrix error and not as a null reference.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixLoad_EmptyFile_ReportsMatrixError()
    {
        // Act
        var exception = Assert.Throws<MatrixException>(() => MatrixLoader.Parse(string.Empty));

        // Assert
        Assert.Equal("the matrix is empty: it holds no document", exception.Message);
    }

    /// <summary>
    ///     Validates that a section written without a value is reported as a matrix error and not as a null reference.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixLoad_NullSection_ReportsMatrixError()
    {
        // Arrange: the requires section is a key without a value
        var text = MatrixText(MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"))
            .Replace("requires: {}", "requires:", StringComparison.Ordinal);

        // Act
        var exception = Assert.Throws<MatrixException>(() => MatrixLoader.Parse(text));

        // Assert
        Assert.Equal("the matrix does not follow the schema: requires has no value (write {} for none)", exception.Message);
    }

    /// <summary>
    ///     Validates that two tiers with the same identifier are reported as a matrix error and not as an argument
    ///     exception of the dictionary of tiers.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixLoad_DuplicateTierId_ReportsMatrixError()
    {
        // Arrange: both tiers are number 0
        var text = MatrixText(MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"))
            .Replace("{id: 1, name: links}", "{id: 0, name: links}", StringComparison.Ordinal);

        // Act
        var exception = Assert.Throws<MatrixException>(() => MatrixLoader.Parse(text));

        // Assert
        Assert.Equal("the matrix does not follow the schema: tiers: the id '0' is defined more than once", exception.Message);
    }

    /// <summary>
    ///     Validates that two groups with the same identifier are reported as a matrix error, so that the generator,
    ///     which draws one band per group, never meets them.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixLoad_DuplicateGroupId_ReportsMatrixError()
    {
        // Arrange: the walk group is written twice
        var text = MatrixText(MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"))
            .Replace("  - {id: walk, title: Walk}", "  - {id: walk, title: Walk}\n  - {id: walk, title: Walk again}", StringComparison.Ordinal);

        // Act
        var exception = Assert.Throws<MatrixException>(() => MatrixLoader.Parse(text));

        // Assert
        Assert.Equal("the matrix does not follow the schema: groups: the id 'walk' is defined more than once", exception.Message);
    }

    /// <summary>
    ///     Validates that two rows with the same identifier are reported as a matrix error.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixLoad_DuplicateRowId_ReportsMatrixError()
    {
        // Arrange: two rows are called a
        var text = MatrixText(
            MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"),
            MatrixRowText("a", 1, "{allow: allowed}", "{allow: allowed}", "{refuse: LinkRefused}"));

        // Act
        var exception = Assert.Throws<MatrixException>(() => MatrixLoader.Parse(text));

        // Assert
        Assert.Equal("the matrix does not follow the schema: rows: the id 'a' is defined more than once", exception.Message);
    }

    /// <summary>
    ///     Validates that a key written twice in a mapping (here, an effect) is reported as a matrix error and not
    ///     silently resolved to the last one.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixLoad_DuplicateMappingKey_ReportsMatrixError()
    {
        // Arrange: the allowed effect is written twice
        var text = MatrixText(MatrixRowText("a", 0, "{allow: allowed}", "{allow: allowed}", "{allow: allowed}"))
            .Replace("  allowed: {kind: plain, label: allowed}", "  allowed: {kind: plain, label: allowed}\n  allowed: {kind: plain, label: again}", StringComparison.Ordinal);

        // Act
        var exception = Assert.Throws<MatrixException>(() => MatrixLoader.Parse(text));

        // Assert
        Assert.Equal("the matrix does not follow the schema: line 10: the key 'allowed' is written more than once", exception.Message);
    }

    /// <summary>
    ///     Writes a small matrix: the vocabularies the checks need, the rows given, and (optionally) one platform
    ///     condition that a row states an outcome for.
    /// </summary>
    /// <param name="rows">The rows, as <see cref="MatrixRowText"/> writes them.</param>
    /// <returns>The YAML text.</returns>
    private static string MatrixText(params string[] rows) => MatrixText(rows, usePlatform: false);

    /// <summary>
    ///     Writes a small matrix: the vocabularies the checks need, the rows given, and (optionally) one platform
    ///     condition that a row states an outcome for.
    /// </summary>
    /// <param name="rows">The rows, as <see cref="MatrixRowText"/> writes them.</param>
    /// <param name="usePlatform">True to define the platform condition (a condition no cell uses fails the check).</param>
    /// <returns>The YAML text.</returns>
    private static string MatrixText(string[] rows, bool usePlatform)
    {
        string[] lines =
        [
            "schema: 1",
            "levels: [follow, within, block]",
            "tiers:",
            "  - {id: 0, name: ordinary}",
            "  - {id: 1, name: links}",
            "groups:",
            "  - {id: walk, title: Walk}",
            "effects:",
            "  allowed: {kind: plain, label: allowed}",
            "requires: {}",
            usePlatform ? $"platforms: {{{MatrixPlatform}: a platform fact}}" : "platforms: {}",
            "exceptions:",
            "  config-error: a",
            "  not-applicable: b",
            "  kind-difference: c",
            "  option-row: d",
            "  fixture-substitute: e",
            "  name-rule: f",
            "  platform-difference: g",
            "rows:",
            .. rows,
        ];
        return string.Join('\n', lines);
    }

    /// <summary>
    ///     Writes one row of a small matrix, in the walk group, with a read scenario.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="tier">The tier.</param>
    /// <param name="follow">The cell of the follow level, in flow form.</param>
    /// <param name="within">The cell of the within level, in flow form.</param>
    /// <param name="block">The cell of the block level, in flow form.</param>
    /// <param name="markers">The exceptions the row declares.</param>
    /// <returns>The YAML text of the row.</returns>
    private static string MatrixRowText(string id, int tier, string follow, string within, string block, params string[] markers) => string.Join(
        '\n',
        $"  - id: {id}",
        $"    tier: {tier}",
        "    group: walk",
        "    title: a row",
        "    scenario: {op: read, way: plain, final: file}",
        $"    markers: [{string.Join(", ", markers)}]",
        "    cells:",
        $"      follow: {follow}",
        $"      within: {within}",
        $"      block: {block}");
}
