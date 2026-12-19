namespace DemaConsulting.FileScope;

/// <summary>
///     The form of a path as written, which decides how FileScope resolves or refuses it.
/// </summary>
/// <remarks>
///     Windows has several path forms that resolve against hidden state or bypass normal path handling; classifying
///     them explicitly lets callers and the policy refuse them with a specific reason instead of resolving them.
/// </remarks>
public enum PathForm
{
    /// <summary>A relative path such as 'docs/a.md', resolved against an explicit base folder.</summary>
    Relative,

    /// <summary>A fully qualified path such as 'C:\docs' on Windows or '/docs' on Linux and macOS.</summary>
    FullyQualified,

    /// <summary>A Windows extended-length drive path such as '\\?\C:\docs', treated as its ordinary form.</summary>
    ExtendedLength,

    /// <summary>A network path such as '\\server\share\docs' or '\\?\UNC\server\share\docs'.</summary>
    Network,

    /// <summary>A Windows device-namespace path such as '\\.\COM1' or '\\?\GLOBALROOT\...'; always refused.</summary>
    DeviceNamespace,

    /// <summary>A Windows drive-relative path such as 'C:docs'; always refused.</summary>
    DriveRelative,

    /// <summary>A Windows root-relative path such as '\docs'; always refused.</summary>
    RootRelative,
}

/// <summary>
///     The lexical rules of one operating-system family: which characters separate segments and which path forms exist.
/// </summary>
/// <remarks>
///     FileScope parses with the rules of the current operating system, but the rules are an explicit value so that
///     tests run the Windows and the POSIX rule sets on every operating system. Instances are immutable and
///     thread-safe.
/// </remarks>
internal sealed class PathRules
{
    /// <summary>
    ///     The Windows rules: '\' and '/' separate segments, and drive, network, and device forms exist.
    /// </summary>
    public static readonly PathRules Windows = new(isWindows: true);

    /// <summary>
    ///     The Linux and macOS rules: only '/' separates segments, and every path starting with '/' is fully qualified.
    /// </summary>
    public static readonly PathRules Posix = new(isWindows: false);

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathRules"/> class.
    /// </summary>
    /// <param name="isWindows">True for the Windows rules.</param>
    private PathRules(bool isWindows) => IsWindows = isWindows;

    /// <summary>
    ///     Gets the rules of the operating system the process runs on.
    /// </summary>
    public static PathRules Current { get; } = OperatingSystem.IsWindows() ? Windows : Posix;

    /// <summary>
    ///     Gets a value indicating whether these are the Windows rules.
    /// </summary>
    public bool IsWindows { get; }

    /// <summary>
    ///     Gets the separator written by normalization: '\' on Windows and '/' elsewhere.
    /// </summary>
    public char Separator => IsWindows ? '\\' : '/';

    /// <summary>
    ///     Decides whether a character separates segments under these rules.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns>True for '/' always and for '\' on Windows.</returns>
    public bool IsSeparator(char c) => c == '/' || (IsWindows && c == '\\');
}

/// <summary>
///     Name hazards found in the segments of a path; detected lexically and decided by the Policy subsystem.
/// </summary>
[Flags]
internal enum PathHazards
{
    /// <summary>No hazard.</summary>
    None = 0,

    /// <summary>A segment contains ':' and so selects an NTFS alternate data stream (Windows rules only).</summary>
    AlternateStream = 1,

    /// <summary>A segment has the short-name shape '~' followed by digits before the extension (Windows rules only).</summary>
    ShortName = 2,

    /// <summary>A segment ends with a dot or a space, which Win32 path handling silently removes (Windows rules only).</summary>
    TrailingDotOrSpace = 4,
}

/// <summary>
///     A classified path split into its root and segments, the result of <see cref="PathSyntax.Parse"/>.
/// </summary>
/// <param name="Text">The path as written.</param>
/// <param name="Form">The classified form.</param>
/// <param name="Root">
///     The root in ordinary form ('C:\', '\\server\share\', or '/') for rooted forms; 'C:' for drive-relative,
///     the separator for root-relative, the namespace prefix for device paths, and empty for relative paths.
/// </param>
/// <param name="Segments">The non-empty segments after the root, as written (including '.' and '..').</param>
/// <param name="TrailingSeparator">True when the text ends with a separator after at least one segment.</param>
/// <param name="Hazards">The name hazards found in the segments.</param>
/// <param name="Rules">The rules the path was parsed with.</param>
internal sealed record ParsedPath(
    string Text,
    PathForm Form,
    string Root,
    IReadOnlyList<string> Segments,
    bool TrailingSeparator,
    PathHazards Hazards,
    PathRules Rules)
{
    /// <summary>
    ///     Gets a value indicating whether the path has a root that a walk can start from (fully qualified,
    ///     extended-length, or network).
    /// </summary>
    public bool IsFullyQualified => Form is PathForm.FullyQualified or PathForm.ExtendedLength or PathForm.Network;
}

/// <summary>
///     Classifies path text and splits it into a root and segments without touching the file system.
/// </summary>
/// <remarks>
///     This is the single place where FileScope decides what a path string means, so every other unit agrees on
///     forms, roots, and name hazards. Parsing never refuses a hazard; it only reports it, because only the Policy
///     subsystem decides. Stateless and thread-safe.
/// </remarks>
internal static class PathSyntax
{
    /// <summary>
    ///     Classifies a path and splits it into its root and segments.
    /// </summary>
    /// <remarks>
    ///     The first matching rule wins: invalid text, extended-length drive, extended-length network, other
    ///     namespace prefixes (device), network, drive (fully qualified or drive-relative), leading separator
    ///     (fully qualified on POSIX, root-relative on Windows), and otherwise relative.
    /// </remarks>
    /// <param name="path">The path as written. Must not be null.</param>
    /// <param name="rules">The lexical rules to apply.</param>
    /// <returns>The parsed path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidName"/> when the path is empty, contains NUL, or is a network path
    ///     without a server or share name.
    /// </exception>
    public static ParsedPath Parse(string path, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(rules);

        // Empty text and NUL characters are never valid paths: NUL truncates paths in native calls
        if (path.Length == 0 || path.Contains('\0', StringComparison.Ordinal))
        {
            throw new PathException(PathFault.InvalidName, path);
        }

        var (form, root, tail) = rules.IsWindows ? ClassifyWindows(path, rules) : ClassifyPosix(path);
        var segments = Split(tail, rules);
        var trailing = segments.Count > 0 && rules.IsSeparator(path[^1]);
        var hazards = rules.IsWindows ? FindHazards(segments) : PathHazards.None;
        return new ParsedPath(path, form, root, segments, trailing, hazards, rules);
    }

    /// <summary>
    ///     Decides whether a single segment has the short (8.3) name shape: '~' followed by digits, then the end of
    ///     the segment or an extension.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <returns>True when the segment looks like a generated short name.</returns>
    public static bool IsShortNameShape(string segment)
    {
        var tilde = segment.LastIndexOf('~');
        if (tilde <= 0)
        {
            return false;
        }

        // At least one digit must follow the tilde
        var index = tilde + 1;
        var digits = 0;
        while (index < segment.Length && char.IsAsciiDigit(segment[index]))
        {
            index++;
            digits++;
        }

        if (digits == 0)
        {
            return false;
        }

        // The digits end the segment or start an extension that contains no further dot
        return index == segment.Length ||
               (segment[index] == '.' && segment.IndexOf('.', index + 1) < 0);
    }

    /// <summary>
    ///     Returns the caller's own text of a path up to and including the surviving segment that has a given number of
    ///     surviving segments after it.
    /// </summary>
    /// <remarks>
    ///     Used to name the component of a path that a refusal is about (the link a walk refused) in the caller's own
    ///     words, never in a resolved or link-target form. The root of a rooted path is kept as written; empty and
    ///     <c>.</c> segments do not survive; <c>..</c> removes the surviving segment before it (or nothing, when there is
    ///     none, as above a base folder). So for <c>docs/../shared/a.md</c> with one trailing segment the result is
    ///     <c>docs/../shared</c>. Pure and thread-safe.
    /// </remarks>
    /// <param name="path">The path as the caller wrote it. Must not be null.</param>
    /// <param name="trailingSegments">How many surviving segments of the path follow the wanted one; zero or more.</param>
    /// <param name="rules">The lexical rules the path was written under.</param>
    /// <returns>
    ///     A prefix of <paramref name="path"/> that ends at a segment boundary, or <see langword="null"/> when the path
    ///     has no surviving segment with that many after it (for example a component above the written text) or cannot be
    ///     classified.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="rules"/> is null.</exception>
    public static string? PrefixThroughSegment(string path, int trailingSegments, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(rules);
        if (path.Length == 0 || trailingSegments < 0)
        {
            return null;
        }

        // The tail is a suffix of the text, so the root as written is everything before it
        string tail;
        try
        {
            (_, _, tail) = rules.IsWindows ? ClassifyWindows(path, rules) : ClassifyPosix(path);
        }
        catch (PathException)
        {
            return null;
        }

        // Record where each surviving segment ends in the original text, applying '.' and '..' as a collapse does
        var offset = path.Length - tail.Length;
        var ends = new List<int>();
        var start = 0;
        for (var index = 0; index <= tail.Length; index++)
        {
            if (index < tail.Length && !rules.IsSeparator(tail[index]))
            {
                continue;
            }

            var segment = tail.AsSpan(start, index - start);
            if (segment is "..")
            {
                if (ends.Count > 0)
                {
                    ends.RemoveAt(ends.Count - 1);
                }
            }
            else if (segment.Length > 0 && segment is not ".")
            {
                ends.Add(offset + index);
            }

            start = index + 1;
        }

        return trailingSegments < ends.Count ? path[..ends[ends.Count - 1 - trailingSegments]] : null;
    }

    /// <summary>
    ///     Classifies a path under the POSIX rules: a leading '/' is the root, everything else is relative.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The form, the root, and the text after the root.</returns>
    private static (PathForm Form, string Root, string Tail) ClassifyPosix(string path) =>
        path[0] == '/' ? (PathForm.FullyQualified, "/", path[1..]) : (PathForm.Relative, string.Empty, path);

    /// <summary>
    ///     Classifies a path under the Windows rules.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <param name="rules">The Windows rules.</param>
    /// <returns>The form, the root, and the text after the root.</returns>
    /// <exception cref="PathException">Thrown for a network path without a server or share name.</exception>
    private static (PathForm Form, string Root, string Tail) ClassifyWindows(string path, PathRules rules)
    {
        // Namespace prefixes: '\\?\' and '\\.\' (either separator)
        if (path.Length >= 4 && rules.IsSeparator(path[0]) && rules.IsSeparator(path[1]) &&
            path[2] is '?' or '.' && rules.IsSeparator(path[3]))
        {
            var rest = path[4..];
            if (path[2] == '?' && IsDriveRoot(rest, rules))
            {
                return (PathForm.ExtendedLength, char.ToUpperInvariant(rest[0]) + ":\\", rest[3..]);
            }

            if (path[2] == '?' && rest.Length > 4 && rest.StartsWith("UNC", StringComparison.OrdinalIgnoreCase) &&
                rules.IsSeparator(rest[3]))
            {
                var (networkRoot, networkTail) = SplitNetwork(path, rest[4..], rules);
                return (PathForm.Network, networkRoot, networkTail);
            }

            return (PathForm.DeviceNamespace, path[..4].Replace('/', '\\'), rest);
        }

        // Network: '\\server\share' (either separator)
        if (path.Length >= 2 && rules.IsSeparator(path[0]) && rules.IsSeparator(path[1]))
        {
            var (networkRoot, networkTail) = SplitNetwork(path, path[2..], rules);
            return (PathForm.Network, networkRoot, networkTail);
        }

        // Drive designator: fully qualified with a separator, drive-relative without one
        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':')
        {
            return IsDriveRoot(path, rules)
                ? (PathForm.FullyQualified, char.ToUpperInvariant(path[0]) + ":\\", path[3..])
                : (PathForm.DriveRelative, path[..2], path[2..]);
        }

        // A single leading separator is relative to the root of the current drive
        return rules.IsSeparator(path[0])
            ? (PathForm.RootRelative, "\\", path[1..])
            : (PathForm.Relative, string.Empty, path);
    }

    /// <summary>
    ///     Decides whether text starts with a drive letter, ':', and a separator.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="rules">The Windows rules.</param>
    /// <returns>True for 'C:\' and 'C:/' prefixes.</returns>
    private static bool IsDriveRoot(string text, PathRules rules) =>
        text.Length >= 3 && char.IsAsciiLetter(text[0]) && text[1] == ':' && rules.IsSeparator(text[2]);

    /// <summary>
    ///     Splits the text after a network prefix into the '\\server\share\' root and the remaining text.
    /// </summary>
    /// <param name="path">The whole path, for error reporting.</param>
    /// <param name="text">The text after the network prefix, starting with the server name.</param>
    /// <param name="rules">The Windows rules.</param>
    /// <returns>The root in ordinary form and the text after the share name.</returns>
    /// <exception cref="PathException">Thrown when the server or the share name is missing.</exception>
    private static (string Root, string Tail) SplitNetwork(string path, string text, PathRules rules)
    {
        var parts = new List<string>(2);
        var start = 0;
        var index = 0;
        while (parts.Count < 2 && index <= text.Length)
        {
            if (index == text.Length || rules.IsSeparator(text[index]))
            {
                parts.Add(text[start..index]);
                start = index + 1;
            }

            index++;
        }

        if (parts.Count < 2 || parts[0].Length == 0 || parts[1].Length == 0)
        {
            throw new PathException(PathFault.InvalidName, path, "write a network path as '\\\\server\\share\\...'");
        }

        var tail = start < text.Length ? text[start..] : string.Empty;
        return ($"\\\\{parts[0]}\\{parts[1]}\\", tail);
    }

    /// <summary>
    ///     Splits text into its non-empty segments.
    /// </summary>
    /// <param name="text">The text after the root.</param>
    /// <param name="rules">The rules that define the separators.</param>
    /// <returns>The segments, without empty segments from duplicate separators.</returns>
    private static List<string> Split(string text, PathRules rules)
    {
        var segments = new List<string>();
        var start = 0;
        for (var index = 0; index <= text.Length; index++)
        {
            if (index == text.Length || rules.IsSeparator(text[index]))
            {
                if (index > start)
                {
                    segments.Add(text[start..index]);
                }

                start = index + 1;
            }
        }

        return segments;
    }

    /// <summary>
    ///     Finds the Windows name hazards in a list of segments.
    /// </summary>
    /// <param name="segments">The segments ('.' and '..' are ignored).</param>
    /// <returns>The hazards found.</returns>
    private static PathHazards FindHazards(IReadOnlyList<string> segments)
    {
        var hazards = PathHazards.None;
        foreach (var segment in segments)
        {
            if (segment is "." or "..")
            {
                continue;
            }

            if (segment.Contains(':', StringComparison.Ordinal))
            {
                hazards |= PathHazards.AlternateStream;
            }

            if (IsShortNameShape(segment))
            {
                hazards |= PathHazards.ShortName;
            }

            if (segment[^1] is '.' or ' ')
            {
                hazards |= PathHazards.TrailingDotOrSpace;
            }
        }

        return hazards;
    }
}
