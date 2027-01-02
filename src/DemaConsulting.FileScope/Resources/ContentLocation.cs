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
///     <para>
///         <b>A file on another volume than the base folder.</b> On Windows a file on another drive than the base folder
///         of a <see cref="Scope"/> has no path relative to it, so the location a scope gives it
///         (<see cref="Resource.Location"/>) is <i>anchored</i>: its <see cref="Path"/> is the resolved path as the caller
///         wrote it, with '/' separators and a drive (<c>X:/docs/build.log</c>), and it is never a link target. An anchored
///         location behaves as a location in every way that a consumer uses one: <see cref="Name"/>,
///         <see cref="Extension"/>, and <see cref="Folder"/> are those of the path, <see cref="TryResolve"/> resolves a
///         relative reference against the folder of the file (a '..' cannot go above the drive), the resolver opens the
///         result by its path, and it is never <see cref="IsRoot"/> or <see cref="IsEscaping"/>. Only a resolver makes
///         one: <see cref="TryParse"/> and <see cref="Parse"/> still refuse a rooted path, so text that a document wrote
///         can never name an anchored location, and a consumer that turns a location back into text with
///         <see cref="Parse"/> gets the <see cref="PathFault.Rooted"/> refusal instead of a wrong file. The path of an
///         anchored location is the name of the file as it was written, so a consumer that shows it shows no more than the
///         caller wrote; the real path stays in <see cref="Resource.Identity"/>. On Linux and macOS every path has a
///         location relative to the base folder (a mount is a folder), so no location is anchored there.
///     </para>
/// </remarks>
public readonly struct ContentLocation : IEquatable<ContentLocation>
{
    /// <summary>The length of the drive anchor of an anchored location, <c>X:/</c>.</summary>
    private const int AnchorLength = 3;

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
    ///     Gets a value indicating whether this location is anchored: the path of a file on another volume than the base
    ///     folder, written with its drive (<c>X:/docs/a.md</c>); see the remarks of the type.
    /// </summary>
    /// <remarks>
    ///     Unambiguous, because a relative path never holds a ':' (the classifier refuses it as an alternate data stream),
    ///     so no normalized relative location can look like a drive.
    /// </remarks>
    internal bool IsAnchored => Path.Length >= AnchorLength && char.IsAsciiLetter(Path[0]) && Path[1] == ':' && Path[2] == '/';

    /// <summary>
    ///     Gets the folder that contains this location: the root for a top-level name; for an anchored location the drive
    ///     root is the top.
    /// </summary>
    public ContentLocation Folder
    {
        get
        {
            // The top of an anchored location is its drive root ('X:/'), which is its own parent, as on the disk
            if (IsAnchored)
            {
                var last = Path.LastIndexOf('/');
                return new ContentLocation(Path[..(last < AnchorLength ? AnchorLength : last)]);
            }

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

        // An anchored location stays on its drive: only the part after the drive is normalized, and a '..' stops at the
        // drive root as it does on the disk
        var anchor = IsAnchored ? Path[..AnchorLength] : string.Empty;
        var inside = anchor.Length == 0 ? Path : Path[AnchorLength..];
        var normalized = Normalize(inside.Length == 0 ? text : inside + "/" + text, keepParents: anchor.Length == 0);
        if (IsBlank(normalized))
        {
            decision = PathDecision.Refuse(PathFault.InvalidName, reference, "name a file");
            return false;
        }

        target = new ContentLocation(anchor + normalized);
        decision = PathDecision.Allow(reference);
        return true;
    }

    /// <summary>
    ///     Makes the anchored location of a resolved path on a drive, for a file on another volume than the base folder of
    ///     a scope.
    /// </summary>
    /// <param name="fullPath">The fully qualified path as the scope resolved it, for example <c>X:\docs\a.md</c>.</param>
    /// <param name="location">The anchored location when the path is a drive path; otherwise the root.</param>
    /// <returns>True when the path is a drive path, whose location is the path with '/' separators.</returns>
    internal static bool TryAnchor(string fullPath, out ContentLocation location)
    {
        location = Root;
        var text = fullPath.Replace('\\', '/');

        // Only a drive path can be anchored, and a second ':' would be a stream selector, which no location may hold
        if (text.Length < AnchorLength || !char.IsAsciiLetter(text[0]) || text[1] != ':' || text[2] != '/' || text.IndexOf(':', 2) >= 0)
        {
            return false;
        }

        location = new ContentLocation(text[..AnchorLength] + Normalize(text[AnchorLength..], keepParents: false));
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
    /// <param name="keepParents">True to keep the leading '..' segments; false to drop them (the top is a drive root).</param>
    /// <returns>The normalized path.</returns>
    private static string Normalize(string text, bool keepParents = true)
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
            else if (keepParents)
            {
                stack.Add("..");
            }
        }

        return string.Join('/', stack);
    }
}
