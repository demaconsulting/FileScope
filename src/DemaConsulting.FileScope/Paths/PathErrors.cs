using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The stable reason why FileScope refused a path, a name, or an access.
/// </summary>
/// <remarks>
///     Every refusal in FileScope carries exactly one fault so that hosts can react to the reason without parsing
///     message text. The values are part of the public contract: new values may be added, existing values are never
///     renumbered or removed.
/// </remarks>
public enum PathFault
{
    /// <summary>No fault: the path or access is allowed.</summary>
    None,

    /// <summary>A fully qualified or otherwise rooted path where a relative path is required.</summary>
    Rooted,

    /// <summary>A relative path whose '..' segments leave the folder it must stay under.</summary>
    Escapes,

    /// <summary>A Windows drive-relative path such as 'C:docs', resolved against a hidden per-drive folder.</summary>
    DriveRelative,

    /// <summary>A Windows root-relative path such as '\docs', resolved against the current drive.</summary>
    RootRelative,

    /// <summary>A Windows device-namespace path such as '\\.\COM1' or '\\?\GLOBALROOT\...'.</summary>
    DeviceNamespace,

    /// <summary>A name that is empty, contains a forbidden character, or ends with a dot or space.</summary>
    InvalidName,

    /// <summary>A reserved Windows device name such as 'CON' or 'NUL.txt'.</summary>
    ReservedName,

    /// <summary>A name longer than 255 UTF-16 code units.</summary>
    TooLong,

    /// <summary>A name that selects an NTFS alternate data stream ('file:stream').</summary>
    AlternateStream,

    /// <summary>A short (8.3) alias such as 'PROGRA~1' that names an entry under another spelling.</summary>
    ShortName,

    /// <summary>A symbolic link or junction that the scope's link mode refuses.</summary>
    LinkRefused,

    /// <summary>A file with more than one hard link, refused in the contained link modes.</summary>
    HardLinkRefused,

    /// <summary>A path, as written or as opened, that is not under any allowed root.</summary>
    OutsideRoots,

    /// <summary>
    ///     An entry on a network share or on a file system that is not known to be local, refused in the contained modes
    ///     unless reduced guarantees were accepted.
    /// </summary>
    NetworkRefused,

    /// <summary>An access that the scope's access rules deny: a write in a read-only scope, a change through a file root, or a path that a deny pattern matches.</summary>
    Denied,

    /// <summary>An entry that is not a regular file where a regular file is required.</summary>
    NotRegularFile,

    /// <summary>An entry that does not exist.</summary>
    NotFound,

    /// <summary>An entry that exists where it must not.</summary>
    Exists,

    /// <summary>A pattern that matched nothing.</summary>
    NoMatch,

    /// <summary>A spelling that matches more than one entry when case is ignored.</summary>
    Ambiguous,

    /// <summary>An entry that changed while it was being used.</summary>
    Changed,

    /// <summary>An undefined or empty variable in an expanded path.</summary>
    UndefinedVariable,

    /// <summary>An option or option value that is not valid.</summary>
    InvalidOption,

    /// <summary>A path or operation that is not supported in this call or on this platform.</summary>
    Unsupported,

    /// <summary>
    ///     A glob pattern that cannot be parsed: empty, '**' that is not a whole segment, an unterminated or reversed
    ///     character class, or a brace pattern with too many alternatives.
    /// </summary>
    InvalidPattern,

    /// <summary>
    ///     An entry on another mounted file system than the folder that contains it (a bind mount or another volume
    ///     mounted inside a root), refused in the contained modes even when reduced guarantees were accepted, unless the
    ///     mounted folder is itself an allowed root.
    /// </summary>
    MountCrossing,

    /// <summary>
    ///     A folder that still has entries where an empty folder is required (the safe non-recursive deletion of an empty
    ///     folder); nothing was removed.
    /// </summary>
    NotEmpty,

    /// <summary>
    ///     A reference with a remote scheme ('http', 'https', 'ftp', ...): a resolver never fetches it. Added in 0.2.1.
    /// </summary>
    RemoteRefused,

    /// <summary>
    ///     A resource longer than the size limit of a resolver (see <see cref="ResourceLimits"/>). Added in 0.2.1.
    /// </summary>
    TooLarge,

    /// <summary>
    ///     More distinct resources than the count limit of a resolver (see <see cref="ResourceLimits"/>). Added in 0.2.1.
    /// </summary>
    TooMany,

    /// <summary>
    ///     An entry that a layer of an overlay removed on purpose (see <see cref="MemoryResources.Hide"/>): it exists below
    ///     and is masked above. It appears only between layers: an overlay reports it as <see cref="NotFound"/>. Added in
    ///     0.2.1.
    /// </summary>
    Hidden,
}

/// <summary>
///     Reports an invalid path input: a form, name, or escape that FileScope refuses before any access.
/// </summary>
/// <remarks>
///     Derives from <see cref="ArgumentException"/> so that tools which already catch argument errors handle it
///     without change. <see cref="Exception.Message"/> is the one-line message of the shared message catalog, so it
///     is identical to <see cref="PathDecision.Message"/> for the same fault and input. Instances are immutable.
/// </remarks>
public class PathException : ArgumentException
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="PathException"/> class for a fault and the input as written.
    /// </summary>
    /// <remarks>
    ///     The message is built from the shared message catalog, so callers never format messages themselves.
    /// </remarks>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it; <see langword="null"/> is reported as empty.</param>
    /// <param name="hint">One fix to suggest, or <see langword="null"/> to use the catalog's default fix.</param>
    [SuppressMessage(
        "ApiDesign",
        "RS0027:API with optional parameter(s) should have the most parameters among its public overloads",
        Justification = "The shipped shape: the short form defaults the hint to the catalog's fix, the long form with an inner exception uses the hint exactly as given, so the two must stay distinct overloads.")]
    public PathException(PathFault fault, string input, string? hint = null)
        : this(fault, input ?? string.Empty, PathMessages.ResolveHint(fault, input ?? string.Empty, hint), null)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathException"/> class with an inner exception.
    /// </summary>
    /// <remarks>
    ///     Used when an operating-system error is the cause of an input fault, so the original error is kept. The
    ///     hint is used exactly as given (no catalog default is applied).
    /// </remarks>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it; <see langword="null"/> is reported as empty.</param>
    /// <param name="hint">The fix to suggest, or <see langword="null"/> for none.</param>
    /// <param name="innerException">The exception that caused this one, or <see langword="null"/>.</param>
    public PathException(PathFault fault, string input, string? hint, Exception? innerException)
        : base(PathMessages.Format(fault, input ?? string.Empty, hint), innerException)
    {
        Fault = fault;
        Input = input ?? string.Empty;
        Hint = hint;
    }

    /// <summary>
    ///     Gets the reason for the refusal.
    /// </summary>
    public PathFault Fault { get; }

    /// <summary>
    ///     Gets the path as the caller wrote it.
    /// </summary>
    public string Input { get; }

    /// <summary>
    ///     Gets the one fix suggested in the message, or <see langword="null"/> when there is none.
    /// </summary>
    public string? Hint { get; }

    /// <summary>
    ///     Gets the decision that the non-throwing form of the refused operation reports.
    /// </summary>
    /// <returns>A refused decision with the same fault, input, message, and hint as this exception.</returns>
    internal PathDecision ToDecision() => new(false, Fault, Input, Message, Hint);
}

/// <summary>
///     Reports an access refusal: a valid path that the scope's link mode, roots, or access rules do not allow.
/// </summary>
/// <remarks>
///     Derives from <see cref="UnauthorizedAccessException"/> so that tools which already catch access errors handle
///     it without change. The message comes from the same catalog as <see cref="PathException"/>. Instances are
///     immutable.
/// </remarks>
public class PathAccessException : UnauthorizedAccessException
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="PathAccessException"/> class for a fault and the input as written.
    /// </summary>
    /// <remarks>
    ///     The message is built from the shared message catalog, so callers never format messages themselves.
    /// </remarks>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it; <see langword="null"/> is reported as empty.</param>
    /// <param name="hint">One fix to suggest, or <see langword="null"/> to use the catalog's default fix.</param>
    [SuppressMessage(
        "ApiDesign",
        "RS0027:API with optional parameter(s) should have the most parameters among its public overloads",
        Justification = "The shipped shape: the short form defaults the hint to the catalog's fix, the long form with an inner exception uses the hint exactly as given, so the two must stay distinct overloads.")]
    public PathAccessException(PathFault fault, string input, string? hint = null)
        : this(fault, input ?? string.Empty, PathMessages.ResolveHint(fault, input ?? string.Empty, hint), null)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathAccessException"/> class with an inner exception.
    /// </summary>
    /// <remarks>
    ///     Used when an operating-system error is the cause of a refusal, so the original error is kept. The hint is
    ///     used exactly as given (no catalog default is applied).
    /// </remarks>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it; <see langword="null"/> is reported as empty.</param>
    /// <param name="hint">The fix to suggest, or <see langword="null"/> for none.</param>
    /// <param name="innerException">The exception that caused this one, or <see langword="null"/>.</param>
    public PathAccessException(PathFault fault, string input, string? hint, Exception? innerException)
        : this(fault, input, hint, null, innerException)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathAccessException"/> class that names the refused link
    ///     component, for the throwing form of an operation whose decision carries <see cref="PathDecision.LinkPath"/>.
    /// </summary>
    /// <remarks>
    ///     Internal, so the public constructors keep their shipped shape; the message is built from the shared catalog
    ///     with the link path, so it equals the decision's message.
    /// </remarks>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it; <see langword="null"/> is reported as empty.</param>
    /// <param name="hint">The fix to suggest, or <see langword="null"/> for none.</param>
    /// <param name="linkPath">The caller's text through the refused link component, or <see langword="null"/>.</param>
    /// <param name="innerException">The exception that caused this one, or <see langword="null"/>.</param>
    internal PathAccessException(PathFault fault, string input, string? hint, string? linkPath, Exception? innerException)
        : base(PathMessages.Format(fault, input ?? string.Empty, hint, linkPath), innerException)
    {
        Fault = fault;
        Input = input ?? string.Empty;
        Hint = hint;
        LinkPath = linkPath;
    }

    /// <summary>
    ///     Gets the reason for the refusal.
    /// </summary>
    public PathFault Fault { get; }

    /// <summary>
    ///     Gets the path as the caller wrote it.
    /// </summary>
    public string Input { get; }

    /// <summary>
    ///     Gets the one fix suggested in the message, or <see langword="null"/> when there is none.
    /// </summary>
    public string? Hint { get; }

    /// <summary>
    ///     Gets the symbolic link or junction a <see cref="PathFault.LinkRefused"/> refusal is about, as the caller wrote
    ///     it, or <see langword="null"/>; the same value as <see cref="PathDecision.LinkPath"/> of the decision the
    ///     non-throwing form reports (a prefix of <see cref="Input"/>, never a link's target).
    /// </summary>
    public string? LinkPath { get; }

    /// <summary>
    ///     Gets the decision that the non-throwing form of the refused operation reports.
    /// </summary>
    /// <returns>A refused decision with the same fault, input, message, hint, and link path as this exception.</returns>
    internal PathDecision ToDecision() => new(false, Fault, Input, Message, Hint) { LinkPath = LinkPath };
}

/// <summary>
///     The outcome of a check: allowed, or refused with the same fault, message, and hint as the exception that the
///     throwing form of the operation would raise.
/// </summary>
/// <param name="IsAllowed">True when the path or access is allowed.</param>
/// <param name="Fault">The reason for a refusal; <see cref="PathFault.None"/> when allowed.</param>
/// <param name="Input">The path as the caller wrote it.</param>
/// <param name="Message">The one-line message of a refusal; empty when allowed.</param>
/// <param name="Hint">The one fix suggested in the message, or <see langword="null"/>.</param>
public readonly record struct PathDecision(bool IsAllowed, PathFault Fault, string Input, string Message, string? Hint)
{
    /// <summary>
    ///     Gets a value indicating whether an allowed operation of a contained scope ran with reduced guarantees.
    /// </summary>
    /// <remarks>
    ///     True only on an allowed decision of a scope in the within or block mode that accepted reduced guarantees,
    ///     when the operation used the name-based fallback primitives, started from a root that is not on a known
    ///     local file system, or opened a folder or entry that is not on one (for example a network or userspace file
    ///     system mounted inside a local root). Such an operation is still contained by the handle-relative walk, but
    ///     the hard-link and removed-name refusals may not hold for it (threat model residual risks R11 and R15). False
    ///     for every refusal, for the follow mode, which has no containment to reduce, and for lexical checks that
    ///     perform no I/O. Without the opt-in such an operation is refused instead, and in a scope that reports race
    ///     safety a form whose result cannot carry this marker refuses it too (<see cref="RefuseUnreported"/>).
    /// </remarks>
    public bool ReducedGuarantees { get; init; }

    /// <summary>
    ///     Gets the symbolic link or junction a <see cref="PathFault.LinkRefused"/> refusal is about, as the caller wrote
    ///     it, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         When set, it is a prefix of <see cref="Input"/> that ends at a segment boundary: the caller's own text up to
    ///         and including the refused link component (relative to the base folder when the caller wrote a relative
    ///         path, fully qualified when the caller wrote one), so a tool can tell the user which component to change,
    ///         and <see cref="Message"/> names it. It equals <see cref="Input"/> when the named entry itself is the link.
    ///         It is never derived from a link's target, so it reveals nothing the caller did not write.
    ///     </para>
    ///     <para>
    ///         It is <see langword="null"/> for every other fault, for an allowed decision, and for a link refusal whose
    ///         component cannot be named in the caller's text: a link above the written path (for example inside the base
    ///         folder), a link inside a tree that a tree deletion refuses (decision C18, named in the hint), a link met
    ///         through another link's target, or a refusal that the operating system reported for the
    ///         whole path when the link changed before it could be found again. The message then names only the path.
    ///     </para>
    ///     <para>
    ///         Like <see cref="ReducedGuarantees"/> it is not part of the positional constructor or
    ///         <c>Deconstruct</c>, and it takes part in equality, the hash code, and <c>ToString</c>, as every property of
    ///         a record does: two decisions that differ only in it are not equal. The library never produces two such
    ///         decisions, because whenever it sets the property it also names the link in the message.
    ///     </para>
    /// </remarks>
    public string? LinkPath { get; init; }

    /// <summary>
    ///     Creates the decision that allows an input.
    /// </summary>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>An allowed decision with no fault, message, or hint.</returns>
    internal static PathDecision Allow(string input) => new(true, PathFault.None, input, string.Empty, null);

    /// <summary>
    ///     Returns this decision marked as reduced when an allowed operation lost a guarantee.
    /// </summary>
    /// <remarks>
    ///     A refusal is never marked: nothing was read or changed, so no guarantee was relied on. A decision that is
    ///     already marked stays marked, so markers from several steps of one operation accumulate.
    /// </remarks>
    /// <param name="reduced">True when a step of the operation ran with reduced guarantees.</param>
    /// <returns>The decision, marked when it is allowed and <paramref name="reduced"/> is true.</returns>
    internal PathDecision WithReducedGuarantees(bool reduced) =>
        IsAllowed && reduced && !ReducedGuarantees ? this with { ReducedGuarantees = true } : this;

    /// <summary>
    ///     Creates the decision that refuses an input with a fault, using the shared message catalog.
    /// </summary>
    /// <param name="fault">The reason for the refusal; must not be <see cref="PathFault.None"/>.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="hint">One fix to suggest, or <see langword="null"/> to use the catalog's default fix.</param>
    /// <returns>A refused decision whose message matches the exception of the throwing form.</returns>
    internal static PathDecision Refuse(PathFault fault, string input, string? hint = null)
    {
        var resolvedHint = PathMessages.ResolveHint(fault, input, hint);
        return new PathDecision(false, fault, input, PathMessages.Format(fault, input, resolvedHint), resolvedHint);
    }

    /// <summary>
    ///     Creates the <see cref="PathFault.LinkRefused"/> refusal of an input that names the refused link component.
    /// </summary>
    /// <remarks>
    ///     The single source of a link refusal, so the message and <see cref="LinkPath"/> always agree: with a link path
    ///     the message names it (or says the path itself is the link), without one it is the message of
    ///     <see cref="Refuse"/>.
    /// </remarks>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="linkPath">
    ///     The caller's text through the link component (a prefix of <paramref name="input"/>), or <see langword="null"/>
    ///     when it cannot be named.
    /// </param>
    /// <param name="hint">One fix to suggest, or <see langword="null"/> to use the catalog's default fix.</param>
    /// <returns>A refused decision with <see cref="PathFault.LinkRefused"/> and the link path.</returns>
    internal static PathDecision RefuseLink(string input, string? linkPath, string? hint = null)
    {
        var resolvedHint = PathMessages.ResolveHint(PathFault.LinkRefused, input, hint);
        return new PathDecision(
            false,
            PathFault.LinkRefused,
            input,
            PathMessages.Format(PathFault.LinkRefused, input, resolvedHint, linkPath),
            resolvedHint)
        { LinkPath = linkPath };
    }

    /// <summary>
    ///     Creates the refusal of an operation that ran with reduced guarantees through a form whose result cannot report
    ///     it.
    /// </summary>
    /// <remarks>
    ///     No operation may run with reduced guarantees without reporting it. In a scope that reports race safety, the
    ///     reduction can only come from a folder or entry that is not on a known local file system, so the refusal is
    ///     <see cref="PathFault.NetworkRefused"/>, what the operation gets without the opt-in, with a fix that names the
    ///     <c>Try</c> form, whose decision carries the report. This is the single source of that message.
    /// </remarks>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>A refused decision with <see cref="PathFault.NetworkRefused"/>, never marked reduced.</returns>
    internal static PathDecision RefuseUnreported(string input) =>
        Refuse(PathFault.NetworkRefused, input, "use the Try form of the operation, which reports the reduced guarantee");

    /// <summary>
    ///     Creates the exception that the throwing form of an operation raises for this refused decision.
    /// </summary>
    /// <remarks>
    ///     Input faults become <see cref="PathException"/>, access refusals <see cref="PathAccessException"/>, and a
    ///     missing entry <see cref="FileNotFoundException"/>, so callers keep their usual .NET exception types.
    /// </remarks>
    /// <returns>The exception to throw.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the decision is an allowed decision.</exception>
    internal Exception ToException()
    {
        if (IsAllowed)
        {
            throw new InvalidOperationException("An allowed decision has no exception.");
        }

        return Fault switch
        {
            PathFault.NotFound or PathFault.Hidden => new FileNotFoundException(Message, Input),
            _ when PathMessages.IsInputFault(Fault) => new PathException(Fault, Input, Hint, null),
            _ => new PathAccessException(Fault, Input, Hint, LinkPath, null),
        };
    }
}

/// <summary>
///     The message catalog shared by every FileScope refusal.
/// </summary>
/// <remarks>
///     Every message follows one template - what (with the input in single quotes), why, and at most one fix - and is
///     one line of US English, so tools can print it as their own error and agent hosts can pass it to a language
///     model. Keeping the text in one place guarantees that the throwing and the non-throwing forms of an operation
///     report identical messages. Stateless and thread-safe.
/// </remarks>
internal static class PathMessages
{
    /// <summary>
    ///     Builds the one-line message for a fault, an input, and an optional fix.
    /// </summary>
    /// <remarks>
    ///     A <see cref="PathFault.LinkRefused"/> refusal with a link path names the link: "is a symbolic link or junction"
    ///     when the path itself is the link, "passes through the symbolic link or junction '...'" when it is a component
    ///     before the end. Without a link path, and for every other fault, the link path is ignored.
    /// </remarks>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="hint">The fix to append, or <see langword="null"/> for none.</param>
    /// <param name="linkPath">The caller's text through a refused link component, or <see langword="null"/>.</param>
    /// <returns>The message, ending with a period.</returns>
    public static string Format(PathFault fault, string input, string? hint, string? linkPath = null)
    {
        var what = fault == PathFault.LinkRefused && linkPath is not null
            ? DescribeLink(input, linkPath)
            : Describe(fault, Quote(input));
        return hint is null ? what + "." : $"{what}; {OneLine(hint)}.";
    }

    /// <summary>
    ///     Describes a refused link component of the quoted input (the message without its fix).
    /// </summary>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="linkPath">The caller's text through the refused link component.</param>
    /// <returns>The description, without a trailing period.</returns>
    private static string DescribeLink(string input, string linkPath) =>
        string.Equals(input, linkPath, StringComparison.Ordinal)
            ? $"Path {Quote(input)} is a symbolic link or junction that the scope refuses"
            : $"Path {Quote(input)} passes through the symbolic link or junction {Quote(linkPath)} that the scope refuses";

    /// <summary>
    ///     Returns the caller's hint, or the catalog's default fix for the fault when the caller gave none.
    /// </summary>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <param name="hint">The caller's hint, or <see langword="null"/>.</param>
    /// <returns>The hint to report, or <see langword="null"/> when there is no fix.</returns>
    public static string? ResolveHint(PathFault fault, string input, string? hint) => hint ?? DefaultHint(fault, input);

    /// <summary>
    ///     Decides whether a fault is an input fault (reported as <see cref="PathException"/>) rather than an access
    ///     refusal (reported as <see cref="PathAccessException"/>).
    /// </summary>
    /// <param name="fault">The fault to classify.</param>
    /// <returns>True for faults that describe the written input itself.</returns>
    public static bool IsInputFault(PathFault fault) => fault is PathFault.Rooted or PathFault.Escapes
        or PathFault.DriveRelative or PathFault.RootRelative or PathFault.DeviceNamespace or PathFault.InvalidName
        or PathFault.ReservedName or PathFault.TooLong or PathFault.AlternateStream or PathFault.ShortName
        or PathFault.Ambiguous or PathFault.UndefinedVariable or PathFault.InvalidOption or PathFault.Unsupported
        or PathFault.NoMatch or PathFault.Exists or PathFault.InvalidPattern or PathFault.RemoteRefused;

    /// <summary>
    ///     Describes what is wrong with the quoted input for a fault (the message without its fix).
    /// </summary>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="quoted">The input, already quoted and made single-line.</param>
    /// <returns>The description, without a trailing period.</returns>
    private static string Describe(PathFault fault, string quoted) => fault switch
    {
        PathFault.None => $"Path {quoted} is allowed",
        PathFault.Rooted => $"Path {quoted} is rooted where a relative path is required",
        PathFault.Escapes => $"Path {quoted} escapes the folder it must stay under",
        PathFault.DriveRelative => $"Path {quoted} is drive-relative",
        PathFault.RootRelative => $"Path {quoted} is relative to the root of the current drive",
        PathFault.DeviceNamespace => $"Path {quoted} is a device namespace path",
        PathFault.InvalidName => $"Path {quoted} contains an invalid name",
        PathFault.ReservedName => $"Path {quoted} contains a reserved device name",
        PathFault.TooLong => $"Path {quoted} contains a name longer than 255 characters",
        PathFault.AlternateStream => $"Path {quoted} names an alternate data stream",
        PathFault.ShortName => $"Path {quoted} uses a short (8.3) name alias",
        PathFault.LinkRefused => $"Path {quoted} passes through a symbolic link or junction that the scope refuses",
        PathFault.HardLinkRefused => $"Path {quoted} names a file with more than one hard link",
        PathFault.OutsideRoots => $"Path {quoted} is outside the allowed roots",
        PathFault.NetworkRefused => $"Path {quoted} is on a network share or a file system not known to be local",
        PathFault.Denied => $"Path {quoted} is denied by the scope's access rules",
        PathFault.NotRegularFile => $"Path {quoted} is not a regular file",
        PathFault.NotFound => $"Path {quoted} does not exist",
        PathFault.Exists => $"Path {quoted} already exists",
        PathFault.NoMatch => $"Pattern {quoted} matched nothing",
        PathFault.Ambiguous => $"Path {quoted} matches more than one entry when case is ignored",
        PathFault.Changed => $"Path {quoted} changed while it was being used",
        PathFault.UndefinedVariable => $"Path {quoted} uses an undefined or empty variable",
        PathFault.InvalidOption => $"Option value {quoted} is not valid",
        PathFault.Unsupported => $"Path {quoted} is not supported here",
        PathFault.InvalidPattern => $"Pattern {quoted} is not a valid glob pattern",
        PathFault.MountCrossing => $"Path {quoted} is on another mounted file system than the folder that contains it",
        PathFault.NotEmpty => $"Path {quoted} is a folder that is not empty",
        PathFault.RemoteRefused => $"Path {quoted} is a remote reference that is never fetched",
        PathFault.TooLarge => $"Path {quoted} is larger than the size limit",
        PathFault.TooMany => $"Path {quoted} is beyond the limit on the number of distinct resources",
        PathFault.Hidden => $"Path {quoted} was removed by an overlay layer",
        _ => $"Path {quoted} is refused",
    };

    /// <summary>
    ///     Returns the catalog's default fix for a fault, or <see langword="null"/> when no single fix exists.
    /// </summary>
    /// <param name="fault">The reason for the refusal.</param>
    /// <param name="input">The path as the caller wrote it.</param>
    /// <returns>The default fix, or <see langword="null"/>.</returns>
    private static string? DefaultHint(PathFault fault, string input) => fault switch
    {
        PathFault.Rooted => "write a path relative to its base folder",
        PathFault.Escapes => "remove the '..' segments that leave the folder",
        PathFault.DriveRelative => DriveRelativeHint(input),
        PathFault.RootRelative => "write it with a drive letter or as a relative path",
        PathFault.DeviceNamespace => "use an ordinary drive or relative path",
        PathFault.InvalidName => "remove characters such as ': * ? \" < > |' and trailing dots or spaces",
        PathFault.ReservedName => "rename the segment, for example by appending '_'",
        PathFault.TooLong => "shorten the name",
        PathFault.AlternateStream => "remove the ':' and the stream name",
        PathFault.ShortName => "write the full long name",
        PathFault.LinkRefused => "name the link's target directly or use a link mode that allows links",
        PathFault.HardLinkRefused => "copy the file instead of hard-linking it",
        PathFault.OutsideRoots => "add a folder that contains it to the allowed roots",
        PathFault.NetworkRefused => "use a root on a local file system or accept reduced guarantees explicitly",
        PathFault.MountCrossing => "add the mounted folder to the allowed roots",
        PathFault.NotEmpty => "delete its entries first or use DeleteTree",
        PathFault.RemoteRefused => "download the file and reference it by a relative path",
        PathFault.Ambiguous => "write the exact case",
        PathFault.Changed => "retry the operation",
        PathFault.Exists => "choose another name or remove the existing entry",
        PathFault.UndefinedVariable => "define the variable or write '$${' for a literal '${'",
        _ => null,
    };

    /// <summary>
    ///     Builds the fix for a drive-relative path: the same path with a separator after the drive designator.
    /// </summary>
    /// <param name="input">The drive-relative path as written, such as 'C:docs'.</param>
    /// <returns>The fix text naming the fully qualified spelling.</returns>
    private static string DriveRelativeHint(string input)
    {
        if (input.Length >= 2 && input[1] == ':')
        {
            return $"write '{OneLine(input[..2])}/{OneLine(input[2..])}' or a relative path";
        }

        return "write a fully qualified or relative path";
    }

    /// <summary>
    ///     Quotes an input for a message, replacing control characters so the message stays on one line.
    /// </summary>
    /// <param name="input">The input as written.</param>
    /// <returns>The input in single quotes.</returns>
    internal static string Quote(string input) => "'" + OneLine(input) + "'";

    /// <summary>
    ///     Replaces every control character with '?', so that no input can break a message across lines.
    /// </summary>
    /// <param name="text">The text to sanitize.</param>
    /// <returns>The text without control characters.</returns>
    internal static string OneLine(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(char.IsControl(c) ? '?' : c);
        }

        return builder.ToString();
    }
}
