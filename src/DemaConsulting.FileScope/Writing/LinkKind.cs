namespace DemaConsulting.FileScope;

/// <summary>
///     The kinds of link that a scratch workspace can create for tests.
/// </summary>
/// <remarks>
///     Use <see cref="ScratchDirectory.CanCreateLink"/> to learn whether this machine can create a kind, and
///     <see cref="ScratchDirectory.TryCreateLink(LinkKind, string, string, out string, out string)"/> to create one.
/// </remarks>
public enum LinkKind
{
    /// <summary>A second name of an existing file. It needs no privilege on any system.</summary>
    HardLink = 0,

    /// <summary>A Windows directory junction to a folder. It needs no privilege; other systems do not have junctions.</summary>
    Junction = 1,

    /// <summary>A symbolic link to a file. On Windows it needs Developer Mode or an administrator.</summary>
    SymbolicLinkFile = 2,

    /// <summary>A symbolic link to a folder. On Windows it needs Developer Mode or an administrator.</summary>
    SymbolicLinkFolder = 3,
}
