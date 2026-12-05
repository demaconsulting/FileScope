using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     Validates and builds file names that are valid on Windows, Linux, and macOS alike.
/// </summary>
/// <remarks>
///     Tools generate file names from model element names, document titles, and package identifiers. A name that is
///     valid on Linux but not on Windows breaks generated documentation for Windows users, and an unvalidated package
///     identifier in an output path allows an escape, so one portable rule applies on every operating system.
///     Stateless and thread-safe.
/// </remarks>
public static class PortableName
{
    /// <summary>
    ///     The longest portable name in UTF-16 code units.
    /// </summary>
    internal const int MaxLength = 255;

    /// <summary>
    ///     The number of hexadecimal digits of the stable hash appended to a truncated name.
    /// </summary>
    private const int HashDigits = 8;

    /// <summary>
    ///     The characters that no portable name may contain.
    /// </summary>
    private const string Forbidden = "/\\:*?\"<>|";

    /// <summary>
    ///     The reserved Windows device names, compared ignoring case; the 'COM' and 'LPT' names are added with digits.
    /// </summary>
    private static readonly HashSet<string> ReservedNames = BuildReservedNames();

    /// <summary>
    ///     Validates a single name segment against the portable rule.
    /// </summary>
    /// <remarks>
    ///     A portable name is not empty, not '.' or '..', contains none of '/ \ : * ? " &lt; &gt; |' and no character below
    ///     U+0020, does not end with a dot or space, is at most 255 UTF-16 code units long, and is not a reserved
    ///     device name ('CON', 'PRN', 'AUX', 'NUL', 'COM0' to 'COM9', 'LPT0' to 'LPT9', and their superscript-digit
    ///     forms) with or without an extension.
    /// </remarks>
    /// <param name="segment">The name to validate. Must not be null.</param>
    /// <param name="fault">
    ///     The reason the name is not portable: <see cref="PathFault.InvalidName"/>, <see cref="PathFault.TooLong"/>,
    ///     or <see cref="PathFault.ReservedName"/>; <see cref="PathFault.None"/> when it is valid.
    /// </param>
    /// <returns>True when the name is portable.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="segment"/> is null.</exception>
    public static bool IsValid(string segment, out PathFault fault) => IsValid(segment, checkReserved: true, out fault);

    /// <summary>
    ///     Maps arbitrary text to a portable name deterministically.
    /// </summary>
    /// <remarks>
    ///     Each forbidden or control character becomes '_', trailing dots and spaces are removed, a reserved device
    ///     name gets '_' appended to its base name, empty results and '.' or '..' become '_', and a name longer than
    ///     255 code units is truncated and given a stable hash suffix of the whole text, so equal input always maps to
    ///     equal output and different long inputs rarely collide.
    /// </remarks>
    /// <param name="text">The text to map. Must not be null.</param>
    /// <returns>A name for which <see cref="IsValid(string, out PathFault)"/> returns true.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="text"/> is null.</exception>
    public static string From(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // Replace every character that a portable name may not contain
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c < ' ' || Forbidden.Contains(c, StringComparison.Ordinal) ? '_' : c);
        }

        // Remove trailing dots and spaces, which Windows strips silently
        var name = builder.ToString().TrimEnd('.', ' ');
        if (name.Length == 0)
        {
            name = "_";
        }

        // Make a reserved device name ordinary by extending its base name
        if (IsReserved(name))
        {
            var dot = name.IndexOf('.', StringComparison.Ordinal);
            name = dot < 0 ? name + "_" : name[..dot] + "_" + name[dot..];
        }

        // Truncate an over-long name, keeping a stable hash of the whole text so distinct inputs stay distinct
        if (name.Length > MaxLength)
        {
            var keep = MaxLength - HashDigits - 1;
            if (char.IsHighSurrogate(name[keep - 1]))
            {
                keep--;
            }

            var prefix = name[..keep].TrimEnd('.', ' ');
            name = prefix + "_" + StableHash(text).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
        }

        return name;
    }

    /// <summary>
    ///     Groups texts that <see cref="From"/> maps to the same portable name.
    /// </summary>
    /// <remarks>
    ///     Names are compared ignoring case, because two names that differ only in case collide on Windows and macOS.
    ///     The same text given twice is not a collision.
    /// </remarks>
    /// <param name="texts">The texts to map. Must not be null and must not contain null.</param>
    /// <returns>For each portable name produced by more than one distinct text, the texts in input order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="texts"/> or one of its items is null.</exception>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> FindCollisions(IEnumerable<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);

        // Group the distinct texts by their portable name, ignoring case
        var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in texts)
        {
            if (text is null)
            {
                throw new ArgumentNullException(nameof(texts), "A text is null.");
            }

            if (!seen.Add(text))
            {
                continue;
            }

            var name = From(text);
            if (!groups.TryGetValue(name, out var list))
            {
                list = [];
                groups.Add(name, list);
            }

            list.Add(text);
        }

        // Keep only the names that more than one text maps to
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, list) in groups)
        {
            if (list.Count > 1)
            {
                result.Add(name, list);
            }
        }

        return result;
    }

    /// <summary>
    ///     Decides whether a NuGet package identifier or version may be used as a path segment.
    /// </summary>
    /// <remarks>
    ///     A safe segment is a portable name (so it cannot be '..', rooted, or reserved) made only of the characters
    ///     NuGet allows: ASCII letters and digits, '.', '-', '_', and '+'.
    /// </remarks>
    /// <param name="segment">The identifier or version. Must not be null.</param>
    /// <returns>True when the segment is safe to use in an output path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="segment"/> is null.</exception>
    public static bool IsSafePackageSegment(string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        return IsValid(segment, out _) &&
               segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+');
    }

    /// <summary>
    ///     Validates a name segment, optionally without the reserved device name rule.
    /// </summary>
    /// <remarks>
    ///     <see cref="FsPath.ResolveUnder(string, string)"/> skips the reserved-name rule on Linux, where 'CON' is an ordinary name.
    /// </remarks>
    /// <param name="segment">The name to validate. Must not be null.</param>
    /// <param name="checkReserved">True to refuse reserved device names.</param>
    /// <param name="fault">The reason the name is not valid, or <see cref="PathFault.None"/>.</param>
    /// <returns>True when the name is valid.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="segment"/> is null.</exception>
    internal static bool IsValid(string segment, bool checkReserved, out PathFault fault)
    {
        ArgumentNullException.ThrowIfNull(segment);

        // Empty, '.', '..', forbidden characters, and trailing dots or spaces are invalid names
        if (segment.Length == 0 || segment is "." or ".." ||
            segment.Any(c => c < ' ' || Forbidden.Contains(c, StringComparison.Ordinal)) ||
            segment[^1] is '.' or ' ')
        {
            fault = PathFault.InvalidName;
            return false;
        }

        // Over-long names cannot be created on Windows or macOS
        if (segment.Length > MaxLength)
        {
            fault = PathFault.TooLong;
            return false;
        }

        // Reserved device names open a device on Windows, with or without an extension
        if (checkReserved && IsReserved(segment))
        {
            fault = PathFault.ReservedName;
            return false;
        }

        fault = PathFault.None;
        return true;
    }

    /// <summary>
    ///     Decides whether a name is a reserved device name, with or without an extension.
    /// </summary>
    /// <remarks>Also used by the Writing subsystem to refuse an output that Windows would open as a device.</remarks>
    /// <param name="name">The name.</param>
    /// <returns>True when the base name (before the first dot, without trailing spaces) is reserved.</returns>
    internal static bool IsReserved(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        var baseName = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        return ReservedNames.Contains(baseName);
    }

    /// <summary>
    ///     Builds the set of reserved device names.
    /// </summary>
    /// <returns>The names, compared ignoring case.</returns>
    private static HashSet<string> BuildReservedNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL" };
        foreach (var prefix in new[] { "COM", "LPT" })
        {
            for (var digit = 0; digit <= 9; digit++)
            {
                names.Add(prefix + digit.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            // Superscript one, two, and three are reserved as well
            names.Add(prefix + "\u00B9");
            names.Add(prefix + "\u00B2");
            names.Add(prefix + "\u00B3");
        }

        return names;
    }

    /// <summary>
    ///     Computes a stable 32-bit FNV-1a hash of the UTF-16 code units of a text.
    /// </summary>
    /// <remarks>
    ///     <see cref="string.GetHashCode()"/> is randomized per process, so a dedicated hash keeps generated names
    ///     identical across runs and machines.
    /// </remarks>
    /// <param name="text">The text.</param>
    /// <returns>The hash.</returns>
    private static uint StableHash(string text)
    {
        // FNV-1a offset basis and prime for 32 bits
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }
}
