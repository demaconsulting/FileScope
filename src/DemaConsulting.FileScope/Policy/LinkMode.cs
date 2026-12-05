namespace DemaConsulting.FileScope;

/// <summary>
///     How a scope treats symbolic links and junctions.
/// </summary>
/// <remarks>
///     The user of a tool, not the tool author, decides whether a link may be followed. The three modes cover today's
///     behavior (follow), workspaces that contain links (within), and security boundaries (block). Hard links are not
///     links in this sense; the contained modes refuse files with more than one hard link separately.
/// </remarks>
public enum LinkMode
{
    /// <summary>
    ///     Links are followed wherever they lead, and roots are not enforced; the trusted default of command-line tools.
    /// </summary>
    Follow,

    /// <summary>
    ///     A link is followed only when its final target is under an allowed root; the target is reached from a held
    ///     folder handle, never by path.
    /// </summary>
    Within,

    /// <summary>
    ///     Every link is refused, and every path must be under an allowed root.
    /// </summary>
    Block,
}
