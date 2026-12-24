namespace DemaConsulting.FileScope;

/// <summary>
///     What kind of text a reference is, after syntax classification.
/// </summary>
internal enum ReferenceKind
{
    /// <summary>A relative path, resolved against the referrer.</summary>
    Relative,

    /// <summary>A rooted local path ('/x', 'C:/x', or a local 'file:' URI).</summary>
    Rooted,
}

/// <summary>
///     The one place that classifies reference text as a document wrote it.
/// </summary>
/// <remarks>
///     Everything that is never a local file (a remote URL, a network share, a device path, an alternate data stream, a
///     control character) is refused here, before any file-system access, so that no resolver can forget a case. Used by
///     <see cref="ContentLocation"/>, by <see cref="Scope"/>, and by <see cref="MemoryResources"/>. Stateless and
///     thread-safe. A fragment ('#page=2') or a query ('?v=1') is not stripped and a percent escape is not decoded (except
///     in a 'file:' URI): both belong to the consumer, which knows its own link syntax.
/// </remarks>
internal static class ReferenceSyntax
{
    /// <summary>
    ///     Classifies reference text.
    /// </summary>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="kind">The kind when the reference may be resolved.</param>
    /// <param name="path">The relative text (backslashes as forward slashes) or the rooted local path.</param>
    /// <param name="refusal">The refusal when the reference is never resolvable; otherwise the allowed decision.</param>
    /// <returns>True when the reference is a local relative or rooted path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reference"/> is null.</exception>
    public static bool TryClassify(string reference, out ReferenceKind kind, out string path, out PathDecision refusal)
    {
        ArgumentNullException.ThrowIfNull(reference);
        kind = ReferenceKind.Relative;
        path = string.Empty;

        // Empty text names nothing, and a control character can forge a message line or end a native path early
        if (string.IsNullOrWhiteSpace(reference))
        {
            refusal = PathDecision.Refuse(PathFault.InvalidName, reference, "name a file");
            return false;
        }

        if (HasControlCharacter(reference))
        {
            refusal = PathDecision.Refuse(PathFault.InvalidName, PathMessages.OneLine(reference), "remove the control character");
            return false;
        }

        // A device path or a network path is never a document resource; '/' and '\' both separate on Windows, so any
        // mix of two leading separators is one of them
        if (reference.Length >= 2 && IsSeparator(reference[0]) && IsSeparator(reference[1]))
        {
            var after = 2;
            while (after < reference.Length && IsSeparator(reference[after]))
            {
                after++;
            }

            refusal = after + 1 < reference.Length && reference[after] is '.' or '?' && IsSeparator(reference[after + 1])
                ? PathDecision.Refuse(PathFault.DeviceNamespace, reference, "use a relative path to a regular file")
                : PathDecision.Refuse(PathFault.NetworkRefused, reference, "copy the file under the document folder");
            return false;
        }

        // A URI: only 'file:' can name a local file, and 'data:' is inline content that the consumer decodes. A scheme may be
        // one character ('x://host/a'); a drive path ('C:/a') is not a URI because its colon is not followed by '//'
        var colon = reference.IndexOf(':');
        if (colon >= 1 && IsSchemeName(reference.AsSpan(0, colon)) && LooksLikeUri(reference, colon))
        {
            var scheme = reference[..colon];
            if (scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
            {
                return TryFileUri(reference, out kind, out path, out refusal);
            }

            refusal = scheme.Equals("data", StringComparison.OrdinalIgnoreCase)
                ? PathDecision.Refuse(PathFault.Unsupported, reference, "decode the data: URI in the consumer; it is inline content, not a resource")
                : PathDecision.Refuse(PathFault.RemoteRefused, reference, "download the file and reference it by relative path");
            return false;
        }

        // A drive designator: a rooted path with a separator after it, otherwise drive-relative
        if (colon == 1 && char.IsAsciiLetter(reference[0]))
        {
            if (reference.Length > 2 && reference[2] is '/' or '\\')
            {
                // Any further ':' selects an NTFS alternate data stream ('C:\a.txt:stream'), which no rooted path may name
                if (reference.IndexOf(':', 2) >= 0)
                {
                    refusal = PathDecision.Refuse(PathFault.AlternateStream, reference);
                    return false;
                }

                kind = ReferenceKind.Rooted;
                path = reference;
                refusal = PathDecision.Allow(reference);
                return true;
            }

            refusal = PathDecision.Refuse(PathFault.DriveRelative, reference);
            return false;
        }

        if (reference[0] is '/' or '\\')
        {
            // The same rule for a root-relative path ('/a.txt:stream'): a colon is refused on every platform, as it is in a
            // relative path
            if (colon >= 0)
            {
                refusal = PathDecision.Refuse(PathFault.AlternateStream, reference);
                return false;
            }

            kind = ReferenceKind.Rooted;
            path = reference;
            refusal = PathDecision.Allow(reference);
            return true;
        }

        // Any ':' left in a relative path is an NTFS alternate data stream selector ('data.csv:stream')
        if (colon >= 0)
        {
            refusal = PathDecision.Refuse(PathFault.AlternateStream, reference);
            return false;
        }

        path = reference.Replace('\\', '/');
        refusal = PathDecision.Allow(reference);
        return true;
    }

    /// <summary>
    ///     Decides whether a character separates path segments (on Windows both '/' and '\' do).
    /// </summary>
    /// <param name="ch">The character.</param>
    /// <returns>True for '/' and '\'.</returns>
    private static bool IsSeparator(char ch) => ch is '/' or '\\';

    /// <summary>
    ///     Decides whether text contains a C0 control character or DEL.
    /// </summary>
    /// <param name="text">The text to examine.</param>
    /// <returns>True when a control character is present.</returns>
    private static bool HasControlCharacter(string text) => text.Any(ch => ch < 0x20 || ch == 0x7F);

    /// <summary>
    ///     Decides whether the text before the first colon is a URI scheme rather than a stream selector.
    /// </summary>
    /// <remarks>
    ///     A name such as 'data.csv:stream' is a syntactically valid URI scheme ('.' is allowed in schemes) and also an
    ///     NTFS alternate data stream selector. Both are refused; only the reason differs. The reference is a URI when the
    ///     colon is followed by '//' or when the scheme is one of the well-known schemes without an authority; every other
    ///     colon is reported as an alternate stream. A one-character scheme is a URI only with '//' ('x://host/a'); a drive
    ///     path ('C:/a') has a single separator, so it is not.
    /// </remarks>
    /// <param name="reference">The reference as written.</param>
    /// <param name="colon">The index of the first colon.</param>
    /// <returns>True when the reference is a URI.</returns>
    private static bool LooksLikeUri(string reference, int colon)
    {
        if (colon + 2 < reference.Length && reference[colon + 1] == '/' && reference[colon + 2] == '/')
        {
            return true;
        }

        var scheme = reference[..colon];
        return scheme.Equals("file", StringComparison.OrdinalIgnoreCase) || scheme.Equals("data", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase) || scheme.Equals("javascript", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("urn", StringComparison.OrdinalIgnoreCase) || scheme.Equals("tel", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Decides whether text is a URI scheme name: a letter followed by letters, digits, '+', '-' or '.'.
    /// </summary>
    /// <param name="text">The text before the colon; at least one character.</param>
    /// <returns>True when the text is a valid scheme name.</returns>
    private static bool IsSchemeName(ReadOnlySpan<char> text)
    {
        if (!char.IsAsciiLetter(text[0]))
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Classifies a 'file:' URI: a local path when the authority is empty or 'localhost', a network file otherwise.
    /// </summary>
    /// <remarks>
    ///     The decoded path is classified again, so an escaped form cannot smuggle in what the plain form refuses (a
    ///     network share, a device path, a stream selector, a control character), and it must be absolute.
    /// </remarks>
    /// <param name="reference">The reference as written, starting with 'file:'.</param>
    /// <param name="kind">Always <see cref="ReferenceKind.Rooted"/> when allowed.</param>
    /// <param name="path">The percent-decoded local path.</param>
    /// <param name="refusal">The refusal, or the allowed decision.</param>
    /// <returns>True when the URI names a local path.</returns>
    private static bool TryFileUri(string reference, out ReferenceKind kind, out string path, out PathDecision refusal)
    {
        kind = ReferenceKind.Rooted;
        path = string.Empty;
        var rest = reference[5..];
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            var slash = rest.IndexOf('/', 2);
            var authority = slash < 0 ? rest[2..] : rest[2..slash];
            if (authority.Length != 0 && !authority.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            {
                refusal = PathDecision.Refuse(PathFault.NetworkRefused, reference, "use a relative path");
                return false;
            }

            rest = slash < 0 ? "/" : rest[slash..];
        }

        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(rest);
        }
        catch (UriFormatException)
        {
            refusal = PathDecision.Refuse(PathFault.InvalidName, reference, "fix the percent escapes in the file: URI");
            return false;
        }

        // On Windows '/C:/x' names the drive path 'C:/x'
        if (OperatingSystem.IsWindows() && decoded.Length >= 3 && decoded[0] == '/' && decoded[2] == ':')
        {
            decoded = decoded[1..];
        }

        if (!TryClassify(decoded, out var decodedKind, out path, out refusal))
        {
            refusal = PathDecision.Refuse(refusal.Fault, PathMessages.OneLine(reference), refusal.Hint);
            return false;
        }

        if (decodedKind != ReferenceKind.Rooted)
        {
            refusal = PathDecision.Refuse(PathFault.Unsupported, reference, "write an absolute path in a file: URI");
            return false;
        }

        refusal = PathDecision.Allow(reference);
        return true;
    }
}
