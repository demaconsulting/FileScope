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
    ///     Validates the cells that are Windows name rules (the extended-length prefix spelling of a root-relative or
    ///     outside path; the other Windows name rules, a trailing dot or space, an alternate stream, a written 8.3 alias,
    ///     are covered by unit and system tests, not by matrix rows): the library gives the recorded decision. Skipped
    ///     elsewhere.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_WindowsNameCells_GiveTheRecordedDecision() =>
        AssertMatrixCells(SecurityMatrixRun.Windows);

    /// <summary>
    ///     Validates the cells that need a volume which keeps a name with an unpaired surrogate (NTFS): a real entry whose
    ///     name has no normalized form is no reason to refuse a read. Skipped where the volume cannot hold such a name.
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
    ///     Validates the reads of the matrix with the base folder of the scope on another volume than the files (a second
    ///     drive on Windows, a second mount on Linux), through every read entry point, <c>TryReadAllText</c>,
    ///     <c>TryOpenRead</c>, and the resolver <c>TryOpen</c>: each gives the decision that the cell records for one
    ///     volume, at every level, so the two entry points agree for every input of the matrix. Skipped, with the reason,
    ///     where the machine has no second volume.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_ReadCells_BaseOnAnotherVolume_GiveTheRecordedDecisionThroughEveryEntryPoint()
    {
        CrossVolume.Require();
        AssertMatrixCells(SecurityMatrixRun.CrossVolumeCells, SecurityMatrixRun.ResultsAcross(Placement.BaseElsewhere));
    }

    /// <summary>
    ///     Validates the reads of the matrix with the files and the roots named on another volume than the base folder of
    ///     the scope, through every read entry point, at every level: the decision is the one the cell records for one
    ///     volume. Skipped, with the reason, where a file cannot be named on a second volume (Windows drive letters only).
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrix_ReadCells_FilesOnAnotherVolume_GiveTheRecordedDecisionThroughEveryEntryPoint()
    {
        CrossVolume.RequireSpelling();
        AssertMatrixCells(SecurityMatrixRun.CrossVolumeCells, SecurityMatrixRun.ResultsAcross(Placement.FileElsewhere));
    }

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
    ///     Validates that a tree that did not change is never read as an effect: every move and write classification of the
    ///     matrix executor fails for a tree equal to the tree before the call, so a cell cannot pass for an operation that
    ///     did nothing.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_UnchangedTree_FailsEveryMoveAndWriteClassification()
    {
        // Arrange
        var before = EffectsBefore();
        var after = EffectsBefore();
        var hard = new HashSet<string> { "root/docs/hard.txt" };
        var results = new List<string>
        {
            MatrixEffects.ClassifyMove(before, after, "root/docs/s.txt", "root/docs/n.txt", hard),
            MatrixEffects.ClassifyMove(before, after, "root/docs/lnk.txt", "root/docs/n.txt", hard),
            MatrixEffects.ClassifyMove(before, after, "root/docs/s.txt", "root/docs/d.txt", hard),
            MatrixEffects.ClassifyMove(before, after, "root/docs/s.txt", "root/docs/lnk.txt", hard),
            MatrixEffects.ClassifyMove(before, after, "root/docs/s.txt", "root/docs/hard.txt", hard),
            MatrixEffects.ClassifyMove(before, after, "root/dir", "root/moved/dir2", hard),
            MatrixEffects.ClassifyWrite(before, after, "root/docs/s.txt", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(before, after, "root/docs/new.txt", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(before, after, "root/docs/lnk.txt", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(before, after, "root/docs/dangling", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(before, after, "root/docs/hard.txt", EffectsBase, hard, "NEW"),
        };

        // Act
        var effects = results.Where(r => r != MatrixEffects.Unchanged
            && !r.StartsWith(MatrixEffects.WrongEffectPrefix, StringComparison.Ordinal)).ToList();

        // Assert
        Assert.Empty(effects);
    }

    /// <summary>
    ///     Validates that the effect of a move is read from the tree: the source is gone and the destination holds the
    ///     type and content of the source (a moved link is a link with the same target), the replaced destination is gone
    ///     without touching a link's target or a hard link's other name, and the control cases are named by what they did.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_MoveThatDidWhatItSays_IsNamedByItsEffect()
    {
        // Arrange
        var hard = new HashSet<string> { "root/docs/hard.txt" };

        // Act
        var moved = MatrixEffects.ClassifyMove(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/docs/n.txt=F:ORIG"), "root/docs/s.txt", "root/docs/n.txt", hard);
        var linkMoved = MatrixEffects.ClassifyMove(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/lnk.txt", "root/docs/n.txt=L:" + EffectsRealText), "root/docs/lnk.txt", "root/docs/n.txt", hard);
        var replaced = MatrixEffects.ClassifyMove(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/docs/d.txt=F:ORIG"), "root/docs/s.txt", "root/docs/d.txt", hard);
        var linkReplaced = MatrixEffects.ClassifyMove(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/docs/lnk.txt=F:ORIG"), "root/docs/s.txt", "root/docs/lnk.txt", hard);
        var nameReplaced = MatrixEffects.ClassifyMove(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/docs/hard.txt=F:ORIG"), "root/docs/s.txt", "root/docs/hard.txt", hard);
        var folderMoved = MatrixEffects.ClassifyMove(
            EffectsBefore(),
            EffectsApply(EffectsBefore(), "-root/dir", "-root/dir/inner.txt", "root/moved=D", "root/moved/dir2=D", "root/moved/dir2/inner.txt=F:I"),
            "root/dir",
            "root/moved/dir2",
            hard);

        // Assert
        Assert.Equal(["moved", "link-moved", "replaced", "link-replaced", "name-replaced", "moved"], [moved, linkMoved, replaced, linkReplaced, nameReplaced, folderMoved]);
    }

    /// <summary>
    ///     Validates that a move that left a wrong tree is no effect: the source kept (a copy), a moved link with another
    ///     target, a destination with other content, the target of the replaced link written instead of the link, and an
    ///     unrelated entry changed.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_MoveThatLeftAWrongTree_IsNoEffect()
    {
        // Arrange
        var hard = new HashSet<string>();
        var copy = EffectsApply(EffectsBefore(), "root/docs/n.txt=F:ORIG");
        var otherTarget = EffectsApply(EffectsBefore(), "-root/docs/lnk.txt", "root/docs/n.txt=L:" + EffectsOutsideText);
        var otherContent = EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/docs/n.txt=F:CHANGED");
        var targetWritten = EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/real.txt=F:ORIG");
        var unrelated = EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/docs/n.txt=F:ORIG", "outside/f.txt=F:TOUCHED");

        // Act
        var results = new[]
        {
            MatrixEffects.ClassifyMove(EffectsBefore(), copy, "root/docs/s.txt", "root/docs/n.txt", hard),
            MatrixEffects.ClassifyMove(EffectsBefore(), otherTarget, "root/docs/lnk.txt", "root/docs/n.txt", hard),
            MatrixEffects.ClassifyMove(EffectsBefore(), otherContent, "root/docs/s.txt", "root/docs/n.txt", hard),
            MatrixEffects.ClassifyMove(EffectsBefore(), targetWritten, "root/docs/s.txt", "root/docs/lnk.txt", hard),
            MatrixEffects.ClassifyMove(EffectsBefore(), unrelated, "root/docs/s.txt", "root/docs/n.txt", hard),
        };

        // Assert
        Assert.All(results, r => Assert.StartsWith(MatrixEffects.WrongEffectPrefix, r, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Validates that the effect of a write is read from the tree: a write at a link that kept the link changed the
    ///     target (or created it when the link dangled), a write that replaced the link left the target alone, and a write
    ///     at a hard-linked name replaced that name only.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_WriteThatDidWhatItSays_IsNamedByItsEffect()
    {
        // Arrange
        var hard = new HashSet<string> { "root/docs/hard.txt" };

        // Act
        var atTarget = MatrixEffects.ClassifyWrite(EffectsBefore(), EffectsApply(EffectsBefore(), "root/real.txt=F:NEW"), "root/docs/lnk.txt", EffectsBase, hard, "NEW");
        var targetCreated = MatrixEffects.ClassifyWrite(EffectsBefore(), EffectsApply(EffectsBefore(), "root/gone.txt=F:NEW"), "root/docs/dangling", EffectsBase, hard, "NEW");
        var linkReplaced = MatrixEffects.ClassifyWrite(EffectsBefore(), EffectsApply(EffectsBefore(), "root/docs/lnk.txt=F:NEW"), "root/docs/lnk.txt", EffectsBase, hard, "NEW");
        var nameReplaced = MatrixEffects.ClassifyWrite(EffectsBefore(), EffectsApply(EffectsBefore(), "root/docs/hard.txt=F:NEW"), "root/docs/hard.txt", EffectsBase, hard, "NEW");
        var replaced = MatrixEffects.ClassifyWrite(EffectsBefore(), EffectsApply(EffectsBefore(), "root/docs/s.txt=F:NEW"), "root/docs/s.txt", EffectsBase, hard, "NEW");
        var created = MatrixEffects.ClassifyWrite(EffectsBefore(), EffectsApply(EffectsBefore(), "root/new=D", "root/new/dir=D", "root/new/dir/t.txt=F:NEW"), "root/new/dir/t.txt", EffectsBase, hard, "NEW");
        var landed = MatrixEffects.ClassifyWrite(EffectsBefore(), EffectsApply(EffectsBefore(), "outside/t.txt=F:NEW"), "outside/t.txt", EffectsBase, hard, "NEW");

        // Assert
        Assert.Equal(
            ["written-at-target", "target-created", "link-replaced", "name-replaced", "replaced", "created", "landed-outside"],
            [atTarget, targetCreated, linkReplaced, nameReplaced, replaced, created, landed]);
    }

    /// <summary>
    ///     Validates that a write that left a wrong tree is no effect: the target written and the link replaced too, the
    ///     link kept but another entry written, the other name of a hard link changed, and an unrelated entry changed.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_WriteThatLeftAWrongTree_IsNoEffect()
    {
        // Arrange
        var hard = new HashSet<string> { "root/docs/hard.txt" };
        var both = EffectsApply(EffectsBefore(), "root/real.txt=F:NEW", "root/docs/lnk.txt=F:NEW");
        var elsewhere = EffectsApply(EffectsBefore(), "root/docs/s.txt=F:NEW");
        var sibling = EffectsApply(EffectsBefore(), "root/docs/hard.txt=F:NEW", "outside/h.txt=F:NEW");
        var unrelated = EffectsApply(EffectsBefore(), "root/real.txt=F:NEW", "outside/f.txt=F:TOUCHED");
        var otherContent = EffectsApply(EffectsBefore(), "root/real.txt=F:OTHER");

        // Act
        var results = new[]
        {
            MatrixEffects.ClassifyWrite(EffectsBefore(), both, "root/docs/lnk.txt", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(EffectsBefore(), elsewhere, "root/docs/lnk.txt", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(EffectsBefore(), sibling, "root/docs/hard.txt", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(EffectsBefore(), unrelated, "root/docs/lnk.txt", EffectsBase, hard, "NEW"),
            MatrixEffects.ClassifyWrite(EffectsBefore(), otherContent, "root/docs/lnk.txt", EffectsBase, hard, "NEW"),
        };

        // Assert
        Assert.All(results, r => Assert.StartsWith(MatrixEffects.WrongEffectPrefix, r, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Validates that a write that replaced the link and left its target unchanged is named a link replaced and never a
    ///     write at the target, so the two effects cannot be mistaken for each other.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_TargetUnchangedButLinkReplaced_NotWrittenAtTarget()
    {
        // Arrange
        var after = EffectsApply(EffectsBefore(), "root/docs/lnk.txt=F:NEW");

        // Act
        var effect = MatrixEffects.ClassifyWrite(EffectsBefore(), after, "root/docs/lnk.txt", EffectsBase, new HashSet<string>(), "NEW");

        // Assert
        Assert.Equal("link-replaced", effect);
    }

    /// <summary>
    ///     Validates that the effect of a deletion is read from the tree: a file or a tree is gone, a link is removed as a
    ///     name (its description in the tree before is a link) and its target stays, and a tree that did not change is
    ///     named unchanged, never an effect.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_DeleteThatDidWhatItSays_IsNamedByItsEffect()
    {
        // Act
        var file = MatrixEffects.ClassifyDelete(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/s.txt"), "root/docs/s.txt");
        var hardName = MatrixEffects.ClassifyDelete(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/hard.txt"), "root/docs/hard.txt");
        var link = MatrixEffects.ClassifyDelete(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/lnk.txt"), "root/docs/lnk.txt");
        var folderLink = MatrixEffects.ClassifyDelete(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/docs/folder-link"), "root/docs/folder-link");
        var tree = MatrixEffects.ClassifyDelete(EffectsBefore(), EffectsApply(EffectsBefore(), "-root/dir", "-root/dir/inner.txt"), "root/dir");
        var unchanged = MatrixEffects.ClassifyDelete(EffectsBefore(), EffectsBefore(), "root/docs/s.txt");

        // Assert
        Assert.Equal(
            ["deleted", "deleted", "link-removed", "link-removed", "deleted", MatrixEffects.Unchanged],
            [file, hardName, link, folderLink, tree, unchanged]);
    }

    /// <summary>
    ///     Validates that a deletion that left a wrong tree is no effect: the target of a deleted link removed too, an
    ///     unrelated entry removed, something added, and a tree that lost only part of a deleted tree.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_DeleteThatLeftAWrongTree_IsNoEffect()
    {
        // Arrange
        var targetToo = EffectsApply(EffectsBefore(), "-root/docs/lnk.txt", "-root/real.txt");
        var unrelated = EffectsApply(EffectsBefore(), "-root/docs/s.txt", "-outside/f.txt");
        var added = EffectsApply(EffectsBefore(), "-root/docs/s.txt", "root/docs/extra.txt=F:X");
        var partial = EffectsApply(EffectsBefore(), "-root/dir");

        // Act
        var results = new[]
        {
            MatrixEffects.ClassifyDelete(EffectsBefore(), targetToo, "root/docs/lnk.txt"),
            MatrixEffects.ClassifyDelete(EffectsBefore(), unrelated, "root/docs/s.txt"),
            MatrixEffects.ClassifyDelete(EffectsBefore(), added, "root/docs/s.txt"),
            MatrixEffects.ClassifyDelete(EffectsBefore(), partial, "root/dir"),
        };

        // Assert
        Assert.All(results, r => Assert.StartsWith(MatrixEffects.WrongEffectPrefix, r, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Validates that a listing is read against the real folder: the names and kinds match (a link listed as a link, a
    ///     hard-linked file as a file, a link to a folder resolved to its folder), and a listing that omits an entry, adds
    ///     one, or reports a link as a folder (followed) is no effect.
    /// </summary>
    [Fact]
    public void FileScope_SecurityMatrixEffects_ListingThatOmitsAnEntryOrFollowsALink_IsNoEffect()
    {
        // Arrange
        var before = EffectsBefore();
        (string, EntryKind)[] docs =
        [
            ("d.txt", EntryKind.File), ("dangling", EntryKind.Link), ("folder-link", EntryKind.Link), ("hard.txt", EntryKind.File), ("lnk.txt", EntryKind.Link), ("s.txt", EntryKind.File),
        ];

        // Act
        var right = MatrixEffects.ClassifyList(docs, before, "root/docs", EffectsBase);
        var throughLink = MatrixEffects.ClassifyList([("f.txt", EntryKind.File), ("h.txt", EntryKind.File)], before, "root/docs/folder-link", EffectsBase);
        var omits = MatrixEffects.ClassifyList(docs[1..], before, "root/docs", EffectsBase);
        var adds = MatrixEffects.ClassifyList([.. docs, ("extra.txt", EntryKind.File)], before, "root/docs", EffectsBase);
        var followed = MatrixEffects.ClassifyList(docs.Select(e => e.Item1 == "folder-link" ? (e.Item1, EntryKind.Folder) : e).ToList(), before, "root/docs", EffectsBase);
        var notAFolder = MatrixEffects.ClassifyList([], before, "root/docs/s.txt", EffectsBase);

        // Assert
        Assert.Equal(["listed", "listed"], [right, throughLink]);
        Assert.All([omits, adds, followed, notAFolder], r => Assert.StartsWith(MatrixEffects.WrongListingPrefix, r, StringComparison.Ordinal));
    }

    /// <summary>The base folder of the trees of the effect tests (nothing is created there).</summary>
    private static readonly string EffectsBase = Path.GetFullPath(Path.Join(Path.GetTempPath(), "fs-effects-base"));

    /// <summary>The target text of the link to a file inside the root.</summary>
    private static readonly string EffectsRealText = Path.Join(EffectsBase, "root", "real.txt");

    /// <summary>The target text of a link to a file outside the root.</summary>
    private static readonly string EffectsOutsideText = Path.Join(EffectsBase, "outside", "f.txt");

    /// <summary>
    ///     Builds the tree the effect tests start from: a file, a link to a file inside, a link to a folder outside, a
    ///     dangling link, a hard-linked name, a destination file and a folder.
    /// </summary>
    /// <returns>A new snapshot.</returns>
    private static SortedDictionary<string, string> EffectsBefore() => EffectsApply(
        new SortedDictionary<string, string>(StringComparer.Ordinal),
        "outside=D",
        "outside/f.txt=F:SECRET",
        "outside/h.txt=F:HARD",
        "root=D",
        "root/real.txt=F:REAL",
        "root/docs=D",
        "root/docs/s.txt=F:ORIG",
        "root/docs/d.txt=F:DST",
        "root/docs/hard.txt=F:HARD",
        "root/docs/lnk.txt=L:" + EffectsRealText,
        "root/docs/folder-link=L:" + Path.Join(EffectsBase, "outside"),
        "root/docs/dangling=L:" + Path.Join(EffectsBase, "root", "gone.txt"),
        "root/dir=D",
        "root/dir/inner.txt=F:I");

    /// <summary>
    ///     Applies edits to a snapshot: <c>key=description</c> sets an entry and <c>-key</c> removes one.
    /// </summary>
    /// <param name="tree">The snapshot, changed in place.</param>
    /// <param name="edits">The edits.</param>
    /// <returns>The same snapshot.</returns>
    private static SortedDictionary<string, string> EffectsApply(SortedDictionary<string, string> tree, params string[] edits)
    {
        foreach (var edit in edits)
        {
            if (edit.StartsWith('-'))
            {
                tree.Remove(edit[1..]);
                continue;
            }

            var parts = edit.Split('=', 2);
            tree[parts[0]] = parts[1];
        }

        return tree;
    }

    /// <summary>
    ///     Reports the cells of one group: fails with every disagreement, passes with the counts of executed and skipped
    ///     cells in the test output, and skips the fact only when no cell of the group could run on this machine.
    /// </summary>
    /// <param name="group">The group.</param>
    private static void AssertMatrixCells(string group) =>
        AssertMatrixCells(group, SecurityMatrixRun.Results.Where(r => r.Group == group).ToList());

    /// <summary>
    ///     Reports the given cells of one group as <see cref="AssertMatrixCells(string)"/> does.
    /// </summary>
    /// <param name="group">The group, for the messages.</param>
    /// <param name="cells">The cells.</param>
    private static void AssertMatrixCells(string group, IReadOnlyList<CellResult> cells)
    {
        // Arrange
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
