namespace DemaConsulting.FileScope;

/// <summary>
///     The file-system identities of the folders entered during one glob, so no folder is entered twice.
/// </summary>
/// <remarks>
///     A guard that only compares a folder with its ancestors stops a link cycle but still enters two sibling links to
///     the same folder twice (LintMark bug 23); remembering the identity (volume and file identifier, read from the opened
///     handle) of every folder entered catches cycles and aliases alike. With the name-based fallback the identity is
///     derived from the real path. One instance serves one call and is not thread-safe.
/// </remarks>
internal sealed class VisitedSet
{
    /// <summary>The identities entered so far.</summary>
    private readonly HashSet<FileIdentity> _entered = [];

    /// <summary>
    ///     Gets the number of folders entered.
    /// </summary>
    public int Count => _entered.Count;

    /// <summary>
    ///     Records a folder about to be entered.
    /// </summary>
    /// <param name="identity">The identity of the opened folder.</param>
    /// <returns>True when the folder was not entered before; false when it was, and must not be entered again.</returns>
    public bool TryEnter(FileIdentity identity) => _entered.Add(identity);
}
