using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     An in-memory resolver: named byte content at logical locations, with no file system.
/// </summary>
/// <remarks>
///     <para>
///         Content is held by location below the root. A relative reference resolves against the referrer's folder, so a
///         document held in memory as <c>docs/doc.md</c> reaches <c>docs/img/a.png</c> as <c>img/a.png</c>. A rooted
///         reference is refused with <see cref="PathFault.Rooted"/> and a reference that leaves the root with
///         <see cref="PathFault.Escapes"/>; in an overlay both fall through to the layer below, which judges them. Memory
///         is the only resolver that declares this (internally), so an overlay never lets another layer's refusal fall
///         through.
///     </para>
///     <para>
///         <see cref="Hide"/> masks a location: used as the top layer of an overlay it makes an entry of a lower layer read
///         as missing (an unsaved delete), while <see cref="Remove"/> uncovers the lower layer again. A directly opened
///         hidden location reports <see cref="PathFault.Hidden"/>, which an overlay reports as
///         <see cref="PathFault.NotFound"/>.
///     </para>
///     <para>
///         Content is copied when it is added, so a caller cannot change the input of a running operation. Locations are
///         compared case-sensitively (ordinal) unless the instance was created to ignore case, for a host that overlays
///         a case-insensitive disk; then <see cref="Resource.Location"/> and <see cref="Resource.Identity"/> use the
///         spelling that was added first, so all spellings are one resource. Safe to use from several threads.
///     </para>
/// </remarks>
public sealed class MemoryResources : IResourceResolver, IDeclinesForeignForms
{
    /// <summary>Guards both collections.</summary>
    private readonly object _gate = new();

    /// <summary>The content by location, keyed with the comparer chosen at construction.</summary>
    private readonly Dictionary<string, Entry> _files;

    /// <summary>The masked locations, keyed with the same comparer.</summary>
    private readonly HashSet<string> _hidden;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MemoryResources"/> class.
    /// </summary>
    /// <param name="ignoreCase">
    ///     True to compare locations ignoring case; false (the default) for the ordinal, case-sensitive comparison that
    ///     <see cref="ContentLocation"/> uses.
    /// </param>
    public MemoryResources(bool ignoreCase = false)
    {
        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        _files = new Dictionary<string, Entry>(comparer);
        _hidden = new HashSet<string>(comparer);
    }

    /// <summary>
    ///     Gets a value indicating whether <see cref="PathFault.Rooted"/> and <see cref="PathFault.Escapes"/> mean that memory
    ///     has no namespace for the form; always true, so an overlay passes both to the layer below. Explicit, because the
    ///     declaration is internal and not part of the public surface.
    /// </summary>
    bool IDeclinesForeignForms.DeclinesRootedAndEscaping => true;

    /// <summary>
    ///     Gets the locations that hold content, in ordinal order; hidden locations are not included.
    /// </summary>
    [SuppressMessage(
        "Major Code Smell",
        "S2365:Properties should not make collection or array copies",
        Justification = "A deliberate snapshot: the list is built under a lock so a caller can enumerate it while content is changed; the property is part of the approved design and documented as a snapshot.")]
    public IReadOnlyList<ContentLocation> Locations
    {
        get
        {
            lock (_gate)
            {
                return _files.Values.Select(entry => entry.Location).OrderBy(location => location.Path, StringComparer.Ordinal).ToList();
            }
        }
    }

    /// <summary>
    ///     Adds or replaces content at a location, and uncovers the location if it was hidden.
    /// </summary>
    /// <param name="location">The location, a relative logical path below the root. Must not be null.</param>
    /// <param name="content">The bytes; they are copied.</param>
    /// <returns>This instance, so calls chain.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="location"/> is null.</exception>
    /// <exception cref="PathException">Thrown when <paramref name="location"/> is not a relative logical path.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="location"/> is the root or above it.</exception>
    public MemoryResources Add(string location, ReadOnlySpan<byte> content)
    {
        var parsed = Below(location);
        var bytes = content.ToArray();
        lock (_gate)
        {
            // Replacing keeps the spelling that was added first, so every spelling stays one resource
            var spelled = _files.TryGetValue(parsed.Path, out var existing) ? existing.Location : parsed;
            _files[parsed.Path] = new Entry(spelled, bytes);
            _hidden.Remove(parsed.Path);
        }

        return this;
    }

    /// <summary>
    ///     Adds or replaces UTF-8 text (without a byte-order mark) at a location.
    /// </summary>
    /// <param name="location">The location, a relative logical path below the root. Must not be null.</param>
    /// <param name="text">The text. Must not be null.</param>
    /// <returns>This instance, so calls chain.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="location"/> or <paramref name="text"/> is null.</exception>
    /// <exception cref="PathException">Thrown when <paramref name="location"/> is not a relative logical path.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="location"/> is the root or above it.</exception>
    public MemoryResources Add(string location, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Add(location, new UTF8Encoding(false).GetBytes(text));
    }

    /// <summary>
    ///     Drops the entry at a location, and any mask on it; a lower overlay layer may then supply it again.
    /// </summary>
    /// <param name="location">The location. Must not be null.</param>
    /// <returns>This instance, so calls chain.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="location"/> is null.</exception>
    /// <exception cref="PathException">Thrown when <paramref name="location"/> is not a relative logical path.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="location"/> is the root or above it.</exception>
    public MemoryResources Remove(string location)
    {
        var parsed = Below(location);
        lock (_gate)
        {
            _files.Remove(parsed.Path);
            _hidden.Remove(parsed.Path);
        }

        return this;
    }

    /// <summary>
    ///     Masks a location: an overlay reports it as missing even when a lower layer has it (an unsaved delete). Any
    ///     content at the location is dropped.
    /// </summary>
    /// <param name="location">The location. Must not be null.</param>
    /// <returns>This instance, so calls chain.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="location"/> is null.</exception>
    /// <exception cref="PathException">Thrown when <paramref name="location"/> is not a relative logical path.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="location"/> is the root or above it.</exception>
    public MemoryResources Hide(string location)
    {
        var parsed = Below(location);
        lock (_gate)
        {
            _files.Remove(parsed.Path);
            _hidden.Add(parsed.Path);
        }

        return this;
    }

    /// <summary>
    ///     Decides whether content is held at a location (a hidden location holds none).
    /// </summary>
    /// <param name="location">The location.</param>
    /// <returns>True when content is held at the location.</returns>
    public bool Contains(ContentLocation location)
    {
        lock (_gate)
        {
            return _files.ContainsKey(location.Path);
        }
    }

    /// <summary>
    ///     Tries to open the content that a reference names.
    /// </summary>
    /// <remarks>
    ///     Resolves the reference with <see cref="ContentLocation.TryResolve"/>: a remote, network, device, stream,
    ///     drive-relative, or control-character reference is refused before any lookup, a rooted reference is refused with
    ///     <see cref="PathFault.Rooted"/>, and a target above the root with <see cref="PathFault.Escapes"/>. A location
    ///     with no content is <see cref="PathFault.NotFound"/>, or <see cref="PathFault.Hidden"/> when it is masked. The
    ///     stream is a read-only seekable stream over the stored bytes and the identity is <c>memory:</c> and the path.
    /// </remarks>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="referrer">The logical location of the referring file.</param>
    /// <param name="resource">The opened resource when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision.</param>
    /// <returns>True when the resource was opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reference"/> is null.</exception>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        resource = null;
        if (!referrer.TryResolve(reference, out var target, out decision))
        {
            return false;
        }

        // The namespace ends at its root: a target above it is not something this layer can hold
        if (target.IsEscaping)
        {
            decision = PathDecision.Refuse(PathFault.Escapes, reference, "keep the reference below the root of the document set");
            return false;
        }

        Entry? entry;
        bool hidden;
        lock (_gate)
        {
            entry = _files.TryGetValue(target.Path, out var found) ? found : null;
            hidden = _hidden.Contains(target.Path);
        }

        if (entry is null)
        {
            decision = PathDecision.Refuse(hidden ? PathFault.Hidden : PathFault.NotFound, reference);
            return false;
        }

        var bytes = entry.Content;
        resource = new Resource(new MemoryStream(bytes, writable: false), entry.Location, "memory:" + entry.Location.Path, bytes.Length);
        decision = PathDecision.Allow(reference);
        return true;
    }

    /// <summary>
    ///     Parses a location that names an entry below the root.
    /// </summary>
    /// <param name="location">The location as written. Must not be null.</param>
    /// <returns>The parsed location.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="location"/> is null.</exception>
    /// <exception cref="PathException">Thrown when the text is not a relative logical path.</exception>
    /// <exception cref="ArgumentException">Thrown when the location is the root or above it.</exception>
    private static ContentLocation Below(string location)
    {
        var parsed = ContentLocation.Parse(location);
        return parsed.IsRoot || parsed.IsEscaping
            ? throw new ArgumentException("A resource location must name an entry below the root.", nameof(location))
            : parsed;
    }

    /// <summary>
    ///     One stored entry: its canonical location and its bytes.
    /// </summary>
    /// <param name="Location">The spelling that was added first.</param>
    /// <param name="Content">The copied bytes.</param>
    private sealed record Entry(ContentLocation Location, byte[] Content);
}
