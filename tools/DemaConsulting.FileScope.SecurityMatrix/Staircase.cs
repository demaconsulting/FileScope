namespace DemaConsulting.FileScope.SecurityMatrix;

/// <summary>
///     The staircase rules: a stricter level never allows what a looser level refuses, and going down the tiers the
///     red region only grows. The rules are shared by the lint check over the data and by the test over the observed
///     decisions of the real library.
/// </summary>
internal static class Staircase
{
    /// <summary>
    ///     Finds the first cell that breaks the monotone rule of one row.
    /// </summary>
    /// <param name="refused">
    ///     One entry per level in the order of the levels: true when the level refuses, false when it allows, and
    ///     <see langword="null"/> when the cell is no access decision (a configuration error or not applicable).
    /// </param>
    /// <returns>The index of the first access decision that allows after an earlier one refused, or -1 for none.</returns>
    public static int FirstViolation(IReadOnlyList<bool?> refused)
    {
        var seenRefusal = false;
        for (var i = 0; i < refused.Count; i++)
        {
            if (refused[i] == true)
            {
                seenRefusal = true;
            }
            else if (refused[i] == false && seenRefusal)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    ///     Returns the index of the first level that refuses, or the number of levels when none does.
    /// </summary>
    /// <param name="refused">The refusals of one row, as for <see cref="FirstViolation"/>.</param>
    /// <returns>The boundary.</returns>
    public static int Boundary(IReadOnlyList<bool?> refused)
    {
        for (var i = 0; i < refused.Count; i++)
        {
            if (refused[i] == true)
            {
                return i;
            }
        }

        return refused.Count;
    }

    /// <summary>
    ///     Checks the tier staircase: every row of one tier has the same boundary, and the boundary never moves to a
    ///     stricter level as the tier number grows (the red region only grows going down).
    /// </summary>
    /// <param name="rows">The tier, the identifier, and the boundary of every row that is a decision of the level.</param>
    /// <param name="levels">The names of the levels, for messages.</param>
    /// <returns>One message per violation; empty when the rule holds.</returns>
    public static IReadOnlyList<string> CheckTiers(IEnumerable<(int Tier, string Id, int Boundary)> rows, IReadOnlyList<string> levels)
    {
        var problems = new List<string>();
        string Name(int boundary) => boundary < levels.Count ? levels[boundary] : "none";
        var byTier = rows.GroupBy(r => r.Tier).OrderBy(g => g.Key).ToList();
        int? previousBoundary = null;
        int? previousTier = null;
        foreach (var tier in byTier)
        {
            var boundaries = tier.Select(r => r.Boundary).Distinct().OrderBy(b => b).ToList();
            if (boundaries.Count > 1)
            {
                foreach (var row in tier.Where(r => r.Boundary != boundaries[0]))
                {
                    problems.Add($"tier {tier.Key}: row '{row.Id}' is first refused at {Name(row.Boundary)} but other rows of the tier at {Name(boundaries[0])}");
                }
            }

            var boundary = boundaries.Min();
            if (previousBoundary is not null && boundary > previousBoundary)
            {
                problems.Add($"tier {tier.Key}: first refused at {Name(boundary)}, later than tier {previousTier} at {Name(previousBoundary.Value)}");
            }

            previousBoundary = boundary;
            previousTier = tier.Key;
        }

        return problems;
    }
}
