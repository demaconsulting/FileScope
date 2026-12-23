namespace DemaConsulting.FileScope;

/// <summary>
///     The logical location of a piece of content: a normalized, forward-slash, case-sensitive path relative to the root
///     of one resolver's namespace, whether or not the thing it names exists on disk.
/// </summary>
/// <remarks>
///     <para>
///         A location is the referrer of a reference: a Markdown string that is held in memory can still be
///         <c>docs/doc.md</c>, and its relative references resolve against <c>docs</c>. For a file opened from disk it is
///         the path relative to the base folder of the <see cref="Scope"/>. The type is distinct from a native path, so a
///         logical path cannot be mistaken for a file-system path.
///     </para>
///     <para>
///         Normalization is lexical: '\' becomes '/', '.' and empty segments disappear, <c>x/..</c> collapses, and leading
///         '..' segments are kept (<see cref="IsEscaping"/>), because a document above the base folder of a trusted scope
///         is a legitimate referrer there. Comparison is ordinal (case-sensitive) on every platform, so two spellings of
///         one file on a case-insensitive disk are two locations with one <see cref="Resource.Identity"/>. The default
///         value is the root. The type is immutable and thread-safe.
///     </para>
/// </remarks>
public readonly struct ContentLocation : IEquatable<ContentLocation>
{
    /// <summary>The normalized path; null for the default value, which is the root.</summary>
    private readonly string? _path;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ContentLocation"/> struct from an already normalized path.
    /// </summary>
    /// <param name="path">The normalized path.</param>
    private ContentLocation(string path) => _path = path;

    /// <summary>
    ///     Gets the root of the namespace, which is also the default value.
    /// </summary>
    public static ContentLocation Root => default;

    /// <summary>
    ///     Gets the normalized path: '/' separators, no '.' segments, no empty segments; empty for the root.
    /// </summary>
    public string Path => _path ?? string.Empty;

    /// <summary>
    ///     Gets a value indicating whether this is the root.
    /// </summary>
    public bool IsRoot => Path.Length == 0;

    /// <summary>
    ///     Gets a value indicating whether the location is above the root (it is '..' or starts with '../').
    /// </summary>
    public bool IsEscaping => Path == ".." || Path.StartsWith("../", StringComparison.Ordinal);

    /// <summary>
    ///     Gets the last segment, or the empty string for the root.
    /// </summary>
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>
    ///     Gets the extension of <see cref="Name"/> including the dot, or the empty string when there is none or the name
    ///     only starts with a dot.
    /// </summary>
    public string Extension
    {
        get
        {
            var name = Name;
            var dot = name.LastIndexOf('.');
            return dot <= 0 || name == ".." ? string.Empty : name[dot..];
        }
    }

    /// <summary>
    ///     Gets the folder that contains this location: the root for a top-level name.
    /// </summary>
    public ContentLocation Folder
    {
        get
        {
            // The parent of '..' is one more '..'; every other name is removed from the end
            if (Name == "..")
            {
                return new ContentLocation(Path + "/..");
            }

            var slash = Path.LastIndexOf('/');
            return slash < 0 ? Root : new ContentLocation(Path[..slash]);
        }
    }

    /// <summary>
    ///     Parses a location and throws when the text is not a relative logical path.
    /// </summary>
    /// <param name="path">The path as written; the empty string is the root. Must not be null.</param>
    /// <returns>The normalized location.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown when the text is not a relative path (a rooted path, a drive, a network or device path, a URL, a stream
    ///     selector, or text with a control character); <see cref="PathException.Fault"/> tells which.
    /// </exception>
    public static ContentLocation Parse(string path) =>
        TryParse(path, out var location, out var decision) ? location : throw new PathException(decision.Fault, decision.Input, decision.Hint);

    /// <summary>
    ///     Parses a location, returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <param name="path">The path as written; the empty string is the root. Must not be null.</param>
    /// <param name="location">The normalized location when allowed; otherwise the root.</param>
    /// <param name="decision">The decision: allowed, or the refusal with its fault.</param>
    /// <returns>True when the text is a relative logical path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    public static bool TryParse(string path, out ContentLocation location, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(path);
        location = Root;
        if (path.Length == 0)
        {
            decision = PathDecision.Allow(path);
            return true;
        }

        // Only a relative form is a location: every other form is refused with the reason of the one classifier
        if (!ReferenceSyntax.TryClassify(path, out var kind, out var text, out decision))
        {
            return false;
        }

        if (kind != ReferenceKind.Relative)
        {
            decision = PathDecision.Refuse(PathFault.Rooted, path, "remove the leading '/' or drive; a location is relative to the root of its namespace");
            return false;
        }

        var normalized = Normalize(text);
        if (IsBlank(normalized))
        {
            decision = PathDecision.Refuse(PathFault.InvalidName, path, "name a file");
            return false;
        }

        location = new ContentLocation(normalized);
        decision = PathDecision.Allow(path);
        return true;
    }

    /// <summary>
    ///     Resolves reference text, as a document wrote it, relative to the folder of this location (this is the referring
    ///     file).
    /// </summary>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="target">The resolved location when allowed; otherwise the root.</param>
    /// <param name="decision">The decision: allowed, or the refusal for a form that is never a relative local path.</param>
    /// <returns>True when the reference is a local relative path; false with the refusal for every other form.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reference"/> is null.</exception>
    public bool TryResolve(string reference, out ContentLocation target, out PathDecision decision) =>
        Folder.TryResolveInFolder(reference, out target, out decision);

    /// <summary>
    ///     Resolves reference text relative to this location taken as a folder.
    /// </summary>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="target">The resolved location when allowed; otherwise the root.</param>
    /// <param name="decision">
    ///     The decision: allowed, or the refusal. A rooted reference is refused with <see cref="PathFault.Rooted"/>,
    ///     because this namespace has no absolute paths.
    /// </param>
    /// <returns>True when the reference is a local relative path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reference"/> is null.</exception>
    public bool TryResolveInFolder(string reference, out ContentLocation target, out PathDecision decision)
    {
        target = Root;
        if (!ReferenceSyntax.TryClassify(reference, out var kind, out var text, out decision))
        {
            return false;
        }

        if (kind != ReferenceKind.Relative)
        {
            decision = PathDecision.Refuse(PathFault.Rooted, reference, "write a path relative to the referring document; this namespace has no absolute paths");
            return false;
        }

        var normalized = Normalize(Path.Length == 0 ? text : Path + "/" + text);
        if (IsBlank(normalized))
        {
            decision = PathDecision.Refuse(PathFault.InvalidName, reference, "name a file");
            return false;
        }

        target = new ContentLocation(normalized);
        decision = PathDecision.Allow(reference);
        return true;
    }

    /// <summary>
    ///     Compares two locations with a case-sensitive ordinal comparison.
    /// </summary>
    /// <param name="other">The other location.</param>
    /// <returns>True when both have the same normalized path.</returns>
    public bool Equals(ContentLocation other) => string.Equals(Path, other.Path, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is ContentLocation other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Path);

    /// <summary>
    ///     Returns the normalized path.
    /// </summary>
    /// <returns>The same text as <see cref="Path"/>.</returns>
    public override string ToString() => Path;

    /// <summary>
    ///     Compares two locations with a case-sensitive ordinal comparison.
    /// </summary>
    /// <param name="left">The first location.</param>
    /// <param name="right">The second location.</param>
    /// <returns>True when they are equal.</returns>
    public static bool operator ==(ContentLocation left, ContentLocation right) => left.Equals(right);

    /// <summary>
    ///     Compares two locations with a case-sensitive ordinal comparison.
    /// </summary>
    /// <param name="left">The first location.</param>
    /// <param name="right">The second location.</param>
    /// <returns>True when they differ.</returns>
    public static bool operator !=(ContentLocation left, ContentLocation right) => !left.Equals(right);

    /// <summary>
    ///     Decides whether a normalized path is only white space, which names nothing (the empty path is the root, not blank).
    /// </summary>
    /// <param name="normalized">The normalized path.</param>
    /// <returns>True when the path is not empty but has no visible character.</returns>
    private static bool IsBlank(string normalized) => normalized.Length > 0 && string.IsNullOrWhiteSpace(normalized);

    /// <summary>
    ///     Normalizes path text lexically: separators, '.', empty segments, and collapsible '..' segments.
    /// </summary>
    /// <param name="text">The relative text.</param>
    /// <returns>The normalized path; leading '..' segments are kept.</returns>
    private static string Normalize(string text)
    {
        var stack = new List<string>();
        foreach (var segment in text.Replace('\\', '/').Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment != "..")
            {
                stack.Add(segment);
            }
            else if (stack.Count > 0 && stack[^1] != "..")
            {
                stack.RemoveAt(stack.Count - 1);
            }
            else
            {
                stack.Add("..");
            }
        }

        return string.Join('/', stack);
    }
}
