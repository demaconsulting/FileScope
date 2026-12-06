namespace DemaConsulting.FileScope;

/// <summary>
///     The kind of access a scope is asked to decide on.
/// </summary>
public enum ScopeAccess
{
    /// <summary>Reading, listing, or querying the metadata of an entry.</summary>
    Read,

    /// <summary>Writing, creating, or deleting an entry.</summary>
    Write,
}

/// <summary>
///     The caller's description of a scope: its base folder, link mode, allowed roots, write access, and opt-ins.
/// </summary>
/// <remarks>
///     A scope is created from these options with <see cref="Scope.Create(ScopeOptions)"/>, which validates them. The
///     defaults describe the trusted scope of a command-line tool (decision C12): links are followed and no roots are
///     enforced. An agent host that uses the scope as a security boundary selects <see cref="FileScope.LinkMode.Within"/>
///     or <see cref="FileScope.LinkMode.Block"/> and gives the allowed roots. The record is immutable and may be shared
///     between threads.
/// </remarks>
public sealed record ScopeOptions
{
    /// <summary>
    ///     Gets the fully qualified folder that relative paths are resolved against; the process working directory is
    ///     never used.
    /// </summary>
    /// <remarks>Required. A relative base is refused with <see cref="PathFault.Unsupported"/> when the scope is created.</remarks>
    public required string BaseDirectory { get; init; }

    /// <summary>
    ///     Gets how symbolic links and junctions are treated; <see cref="FileScope.LinkMode.Follow"/> (trusted) by
    ///     default.
    /// </summary>
    public LinkMode LinkMode { get; init; } = LinkMode.Follow;

    /// <summary>
    ///     Gets the allowed roots, relative to <see cref="BaseDirectory"/> or fully qualified.
    /// </summary>
    /// <remarks>
    ///     Required (at least one) in the within and block modes and refused in the follow mode
    ///     (<see cref="PathFault.InvalidOption"/>). Each root must be an existing folder; it is captured as the real path
    ///     of its open handle when the scope is created.
    /// </remarks>
    public IReadOnlyList<string> Roots { get; init; } = [];

    /// <summary>
    ///     Gets a value indicating whether the scope allows only reading; every write, creation, and deletion is then
    ///     refused with <see cref="PathFault.Denied"/>.
    /// </summary>
    public bool ReadOnly { get; init; }

    /// <summary>
    ///     Gets a value indicating whether files with more than one hard link may be read, rewritten, or queried (metadata
    ///     and existence) in the contained modes (decision D2 refuses them by default, because a hard link inside a root
    ///     can name a file outside every root).
    /// </summary>
    public bool AllowHardLinks { get; init; }

    /// <summary>
    ///     Gets a value indicating whether the caller accepts reduced guarantees for a contained scope.
    /// </summary>
    /// <remarks>
    ///     Without this opt-in a contained scope fails closed: it is not created on a platform without race-safe
    ///     operations (<see cref="PathFault.Unsupported"/>) or with a root that is not on a known local file system
    ///     (<see cref="PathFault.NetworkRefused"/>), and an operation that meets a folder or entry on such a file system is
    ///     refused. With the opt-in those are used, and every operation that relied on them reports
    ///     <see cref="PathDecision.ReducedGuarantees"/> (threat model residual risks R11 and R15).
    /// </remarks>
    public bool AcceptReducedGuarantees { get; init; }
}
