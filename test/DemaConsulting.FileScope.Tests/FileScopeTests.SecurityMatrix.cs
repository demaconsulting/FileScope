using DemaConsulting.FileScope.SecurityMatrix;

namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of the security matrix (docs/security_model/security-matrix.yaml): every cell, one per scenario and
///     level, is executed against the real library, so the heatmap generated from the file is the tested specification.
///     A cell is skipped only when the machine lacks what the data says the cell requires (a platform, or a capability
///     such as file symbolic links that a run need not require); a run that requires links fails instead of skipping.
///     The staircase of the data is checked by the lint check of the same name; this file checks it on the observed
///     decisions of the library.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates the cells that need nothing special (hard links at most): the library gives the recorded decision and
    ///     the recorded effect, every refusal changes nothing, and every form of a write agrees.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_PortableCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.Portable);

    /// <summary>
    ///     Validates the cells that need file symbolic links (a privilege on Windows): the library gives the recorded
    ///     decision and effect.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_FileLinkCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.FileLinks);

    /// <summary>
    ///     Validates the cells that need injected mounts and file systems (the native primitives): the library gives the
    ///     recorded decision and effect.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_EnvironmentCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.EnvironmentCells);

    /// <summary>
    ///     Validates the cells that are Windows name rules (a trailing dot or space, an alternate stream, a written 8.3
    ///     alias, the extended-length prefix): the library gives the recorded decision. Skipped elsewhere.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_WindowsNameCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.Windows);

    /// <summary>
    ///     Validates the cells that need a volume which keeps a name with an unpaired surrogate (NTFS): a real entry whose
    ///     name has no normalized form is refused where deny patterns are set and is no reason to refuse where none are.
    ///     Skipped where the volume cannot hold such a name.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_LoneSurrogateNameCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.LoneSurrogateCells);

    /// <summary>
    ///     Validates the spelling cells that need a scratch volume that ignores case: a case variant of an entry gets the
    ///     decision of the plain spelling. Skipped where the volume tells names apart by case.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_CaseInsensitiveCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.CaseInsensitive);

    /// <summary>
    ///     Validates the cells that need a real second volume (a move across mounts at Follow): the library gives the
    ///     recorded decision. Skipped where no writable folder on another mount exists.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_SecondVolumeCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.SecondVolumeCells);

    /// <summary>
    ///     Validates the cells that are not applicable at Follow: Follow has no roots, so a scope that is given a root at
    ///     Follow is refused as a configuration error, which is the reason every such cell states.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_NotApplicableCells_NoRootsAtFollow() =>
        AssertMatrixCells(SecurityMatrixRun.NotApplicable);

    /// <summary>
    ///     Validates the monotone rule on what the library did, not on what the data says: in every row, once a level
    ///     refuses every stricter level that ran refuses. A cell that did not run (skipped) is not a decision.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_ObservedDecisions_NeverLooserAtAStricterLevel()
    {
        // Arrange
        var matrix = SecurityMatrixRun.Matrix;
        var results = SecurityMatrixRun.Results;
        var problems = new List<string>();

        // Act
        foreach (var row in matrix.Rows)
        {
            var refused = results.Where(r => r.Row == row).OrderBy(r => r.LevelIndex).Select(c => c.Refused).ToList();
            var violation = Staircase.FirstViolation(refused);
            if (violation >= 0)
            {
                problems.Add($"row '{row.Id}': {matrix.Levels[violation]} allowed what a looser level refused");
            }
        }

        // Assert
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    ///     Validates the tier staircase on what the library did: going down the tiers the first level that refuses never
    ///     moves to a stricter one. Rows refused at every level are no decision of the level and rows with options
    ///     compare for equal options only, as the data declares; a row with a skipped cell is not compared.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_ObservedTiers_FirstRefusingLevelNeverStricterDownTheTiers()
    {
        // Arrange
        var matrix = SecurityMatrixRun.Matrix;
        var results = SecurityMatrixRun.Results;
        var tiered = new List<(int Tier, string Id, int Boundary)>();

        // Act
        foreach (var row in matrix.Rows)
        {
            var cells = results.Where(r => r.Row == row).OrderBy(r => r.LevelIndex).ToList();
            var complete = cells.All(c => c.Status != CellStatus.Skipped);
            var observedEverywhere = cells.All(c => c.Refused == true);
            if (complete && !observedEverywhere && !row.Markers.Contains(Vocabulary.OptionRow))
            {
                tiered.Add((row.Tier, row.Id, Staircase.Boundary(cells.Select(c => c.Refused).ToList())));
            }
        }

        var problems = Staircase.CheckTiers(tiered, matrix.Levels);

        // Assert
        Assert.True(tiered.Count > 0, "no row ran completely");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    ///     Reports the cells of one group: fails with every disagreement, passes with the counts of executed and skipped
    ///     cells in the test output, and skips the fact only when no cell of the group could run on this machine.
    /// </summary>
    /// <param name="group">The group.</param>
    private static void AssertMatrixCells(string group)
    {
        // Arrange
        var cells = SecurityMatrixRun.Results.Where(r => r.Group == group).ToList();
        var failed = cells.Where(c => c.Status == CellStatus.Failed).ToList();
        var skipped = cells.Where(c => c.Status == CellStatus.Skipped).ToList();
        var executed = cells.Count - skipped.Count;

        // Act
        var summary = $"{group}: {cells.Count} cells, executed {executed}, skipped {skipped.Count}"
            + (skipped.Count == 0 ? string.Empty : " (" + string.Join("; ", skipped.Select(c => c.Detail).Distinct().Order()) + ")");
        TestContext.Current.TestOutputHelper?.WriteLine(summary);
        foreach (var cell in skipped)
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"skipped {cell.Row.Id}/{SecurityMatrixRun.Matrix.Levels[cell.LevelIndex]}: {cell.Detail}");
        }

        // Assert
        Assert.True(failed.Count == 0, summary + Environment.NewLine + string.Join(Environment.NewLine, failed.Select(c => c.Detail)));
        Assert.SkipWhen(cells.Count > 0 && executed == 0, summary);
    }
}
