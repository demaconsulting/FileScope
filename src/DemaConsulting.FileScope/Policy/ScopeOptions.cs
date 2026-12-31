using System.Collections.ObjectModel;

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
///     How much an atomic write promises once it has replaced its destination: survival of a power loss or an
///     operating-system crash, or only atomicity.
/// </summary>
/// <remarks>
///     Every atomic write (<see cref="Scope.WriteFile"/>, <see cref="Scope.WriteAllText"/>, <see cref="Scope.Write"/>,
///     and <see cref="AtomicWriteStream.Commit"/>) replaces its destination in one step whatever the durability, so a
///     concurrent reader never sees a partial file and a killed program never leaves one. The durability decides what a
///     power loss or an operating-system crash right after the write can leave. The replacement at open
///     (<see cref="Scope.CreateOrReplace"/>) and the exclusive creation (<see cref="Scope.CreateNew"/>) follow it for the
///     name only: when durable they flush the folder after their change, and the content of their streams is the
///     caller's to flush. Values may be added; existing values are never renumbered or removed.
/// </remarks>
public enum Durability
{
    /// <summary>
    ///     The default: the content is flushed to storage before the destination is replaced and, on Linux and macOS, the
    ///     destination's folder is flushed after the replacement, as is the parent of every folder the write created
    ///     (macOS with <c>F_FULLFSYNC</c>, as for the content), so
    ///     after a power loss or an operating-system crash the destination holds the new, complete file. Windows has no
    ///     supported way for a standard user to flush a folder: the content is flushed and NTFS journals the rename, so
    ///     recovery yields the old or the new complete file, but the replacement itself may be rolled back.
    /// </summary>
    Durable,

    /// <summary>
    ///     Atomic but not durable: nothing is flushed, which is faster for many small outputs. Concurrent readers still
    ///     never see a partial file and a killed program never leaves one, but after a power loss or an operating-system
    ///     crash the destination may be empty, partial, or the old file.
    /// </summary>
    Relaxed,
}

/// <summary>
///     The caller's description of a scope: its base folder, link mode, allowed roots, deny patterns, write access, and
///     opt-ins.
/// </summary>
/// <remarks>
///     A scope is created from these options with <see cref="Scope.Create(ScopeOptions)"/>, which validates them. The
///     defaults describe the trusted scope of a command-line tool (decision C12): links are followed and no roots are
///     enforced. An agent host that uses the scope as a security boundary selects <see cref="FileScope.LinkMode.Within"/>
///     or <see cref="FileScope.LinkMode.Block"/> and gives the allowed roots. The record is immutable (the roots and the
///     deny patterns are copied when they are set) and compares by value, the roots and the patterns included in order
///     with ordinal comparison, so it may be shared between threads and used as a key.
/// </remarks>
public sealed record ScopeOptions
{
    /// <summary>The copy of the roots that the options own.</summary>
    private readonly IReadOnlyList<string> _roots = StringList.None;

    /// <summary>The copy of the deny patterns that the options own.</summary>
    private readonly IReadOnlyList<string> _denyPatterns = StringList.None;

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
    ///     (<see cref="PathFault.InvalidOption"/>). Each root must be an existing folder, which allows everything below
    ///     it, or an existing regular file, which behaves exactly like a folder root that contains only that file: the
    ///     same <see cref="LinkMode"/>, <see cref="AllowHardLinks"/>, and reduced-guarantee rules apply to it, nothing
    ///     else in its folder is allowed, a link at its name is refused in the block mode, and only the file itself,
    ///     found by its file identity, is allowed (a different file that has its name later is outside the roots). A
    ///     file root is read-only
    ///     (every write, creation, and deletion through it is refused with <see cref="PathFault.Denied"/>, so add a
    ///     folder root to write; a folder root of the same scope that contains the file wins, so a file root never narrows a
    ///     folder root). A path that does not exist or is neither a regular file nor a folder (a device, pipe,
    ///     or socket) is refused with <see cref="PathFault.NotFound"/>. Each root is captured as the real path of its
    ///     open handle when the scope is created. The options keep a copy of the given collection, made when it is
    ///     set (also through <c>with</c>), so changing that collection later does not change the options; the copy is
    ///     read-only, compares by value (in order, ordinal), and cannot be cast back to a mutable list.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when the value set is null.</exception>
    public IReadOnlyList<string> Roots
    {
        get => _roots;
        init => _roots = StringList.Copy(value);
    }

    /// <summary>
    ///     Gets the deny patterns: paths below a root that the scope never reads, lists, queries, writes, creates,
    ///     deletes, or moves, however they are reached; empty by default.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A deny pattern is a narrowing rule (threat model R21): it can only refuse. Patterns are FileScope globs
    ///         (<see cref="GlobPattern"/>) written relative to a root with '/' as the separator, matched ignoring case on
    ///         every platform (over-blocking is safe, under-blocking is not) with brace alternatives expanded. Each is
    ///         anchored to the deepest root that grants the access, so <c>docs/secrets/**</c> is the folder
    ///         <c>secrets</c> below the root's <c>docs</c> and <c>**/.git</c> is a <c>.git</c> entry at any depth; for
    ///         nested roots the pattern is written for the root that contains the entry. An entry is denied when its path
    ///         below the root, or any folder above it, matches, so a pattern that matches a folder withholds everything in
    ///         it. The root itself is never denied.
    ///     </para>
    ///     <para>
    ///         The patterns are matched against the real on-disk path of the opened entry (the resolved target for a link),
    ///         never against the spelling the caller wrote, and a scope applies them to every operation alike: reads,
    ///         metadata, listings and globs (a denied entry is reported as a diagnostic, never silently omitted),
    ///         writes and every change of a name, including both ends of a move and the targets of writes through links.
    ///         A name shaped like a short (8.3) alias is refused where an alias could reach a denied name. A refusal is
    ///         <see cref="PathFault.Denied"/> and confirms that the path is denied.
    ///     </para>
    ///     <para>
    ///         There is no boundary in the <see cref="FileScope.LinkMode.Follow"/> mode, so deny patterns are refused
    ///         there with <see cref="PathFault.InvalidOption"/> when the scope is created, as roots are. An empty or
    ///         malformed pattern, a rooted or drive pattern, and a pattern with a leading '..' are refused with
    ///         <see cref="PathFault.InvalidPattern"/>, because they could never match below a root. The options keep a
    ///         copy of the given collection, made when it is set (also through <c>with</c>), so changing that collection
    ///         later does not change the options; the copy is read-only, compares by value (in order, ordinal), and cannot
    ///         be cast back to a mutable list.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when the value set is null.</exception>
    public IReadOnlyList<string> DenyPatterns
    {
        get => _denyPatterns;
        init => _denyPatterns = StringList.Copy(value);
    }

    /// <summary>
    ///     Gets a value indicating whether the scope allows only reading; every write, creation, and deletion is then
    ///     refused with <see cref="PathFault.Denied"/>. A path that only a file root allows is read-only whatever this value is.
    /// </summary>
    public bool ReadOnly { get; init; }

    /// <summary>
    ///     Gets a value indicating whether files with more than one hard link may be read, queried (metadata and
    ///     existence), written, deleted, or moved in the contained modes (decision D2 refuses them by default, because a
    ///     hard link inside a root can name a file outside every root; the rule covers every name an operation names
    ///     directly: a read, a write and its target, <c>Delete</c>, <c>DeleteIf</c>, <c>Move</c> (the source and an
    ///     existing destination), and the top name of <c>DeleteTree</c>). A file inside a tree that <c>DeleteTree</c>
    ///     removes is removed as a name whatever its link count. The follow mode ignores this option.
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
    ///     <see cref="PathDecision.ReducedGuarantees"/> (threat model residual risks R11 and R15). The follow mode
    ///     ignores this option: there are no roots, so there is nothing to refuse.
    /// </remarks>
    public bool AcceptReducedGuarantees { get; init; }

    /// <summary>
    ///     Gets what an atomic write promises after a power loss or an operating-system crash;
    ///     <see cref="FileScope.Durability.Durable"/> by default.
    /// </summary>
    /// <remarks>
    ///     <see cref="FileScope.Durability.Relaxed"/> skips every flush of an atomic write (the content's and, on Linux and
    ///     macOS, the folder's) while keeping the one-step replacement, for a tool that writes many small outputs it can
    ///     regenerate. An undefined value is refused with <see cref="PathFault.InvalidOption"/> when the scope is created.
    ///     The replacement at open (<see cref="Scope.CreateOrReplace"/>) and the exclusive creation
    ///     (<see cref="Scope.CreateNew"/>) flush, when durable, the destination's folder after the replacement or the
    ///     creation (on Linux and macOS), and the parent of every folder they create, so the name survives a power loss;
    ///     relaxed, they flush nothing. Their content belongs to the caller, who flushes the returned stream to storage
    ///     (for example <c>FileStream.Flush(true)</c>) when that matters.
    /// </remarks>
    public Durability Durability { get; init; } = Durability.Durable;

    /// <summary>
    ///     The read-only copy of the roots or the deny patterns the options own, compared by value.
    /// </summary>
    /// <remarks>
    ///     The record's synthesized equality compares each field with its default equality comparer, which calls this
    ///     class's <see cref="Equals(object?)"/>, so options with equal roots are equal without a hand-written record
    ///     equality that could miss a property added later. The roots are held in a private array that no caller can
    ///     reach; the base class refuses every change through <see cref="IList{T}"/>.
    /// </remarks>
    private sealed class StringList : ReadOnlyCollection<string>
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="StringList"/> class over a private copy.
        /// </summary>
        /// <param name="roots">The private copy of the roots.</param>
        private StringList(string[] roots)
            : base(roots)
        {
        }

        /// <summary>
        ///     Gets the empty roots of options that set none.
        /// </summary>
        public static StringList None { get; } = new([]);

        /// <summary>
        ///     Copies roots into a new read-only list, so later changes of the source are not seen.
        /// </summary>
        /// <param name="roots">The roots as given; a null element is copied and refused when a scope is created.</param>
        /// <returns>The copy.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="roots"/> is null.</exception>
        public static StringList Copy(IReadOnlyList<string> roots)
        {
            ArgumentNullException.ThrowIfNull(roots);
            return new StringList([.. roots]);
        }

        /// <summary>
        ///     Decides whether another root list holds the same roots in the same order (ordinal comparison).
        /// </summary>
        /// <param name="obj">The other object.</param>
        /// <returns>True for a root list with equal roots in the same order.</returns>
        public override bool Equals(object? obj) =>
            obj is StringList other && this.SequenceEqual(other, StringComparer.Ordinal);

        /// <summary>
        ///     Combines the ordinal hash codes of the roots in order, consistent with <see cref="Equals(object?)"/>.
        /// </summary>
        /// <returns>The hash code.</returns>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var root in this)
            {
                hash.Add(root, StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }

        /// <summary>
        ///     Lists the roots, so the options' text form shows them.
        /// </summary>
        /// <returns>The roots in brackets, separated by commas.</returns>
        public override string ToString() => "[" + string.Join(", ", this) + "]";
    }
}
