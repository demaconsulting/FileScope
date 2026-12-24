using System.Diagnostics.CodeAnalysis;

namespace DemaConsulting.FileScope;

/// <summary>
///     A decorator that records every resolution of the resolver it wraps, as an audit or dependency list.
/// </summary>
/// <remarks>
///     Create it with <see cref="ResourceResolverExtensions.Recording"/>. Each call appends one
///     <see cref="ResourceAccess"/>, whether it was allowed or refused, so a host can report which files a build read,
///     invalidate caches, or tell which overlay layer supplied a resource (an identity starting with <c>memory:</c> came
///     from memory). Safe to use from several threads.
/// </remarks>
public sealed class RecordingResources : IResourceResolver, IDeclinesForeignForms
{
    /// <summary>The wrapped resolver.</summary>
    private readonly IResourceResolver _inner;

    /// <summary>The recorded resolutions, in call order.</summary>
    private readonly List<ResourceAccess> _accesses = [];

    /// <summary>Guards <see cref="_accesses"/>.</summary>
    private readonly object _gate = new();

    /// <summary>
    ///     Initializes a new instance of the <see cref="RecordingResources"/> class.
    /// </summary>
    /// <param name="inner">The resolver to record.</param>
    internal RecordingResources(IResourceResolver inner) => _inner = inner;

    /// <summary>
    ///     Gets a snapshot of the recorded resolutions, in call order.
    /// </summary>
    [SuppressMessage(
        "Major Code Smell",
        "S2365:Properties should not make collection or array copies",
        Justification = "A deliberate snapshot: the list is built under a lock so a caller can enumerate it while resolutions continue; the property is part of the approved design and documented as a snapshot.")]
    public IReadOnlyList<ResourceAccess> Accesses
    {
        get
        {
            lock (_gate)
            {
                return _accesses.ToList();
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether the wrapped resolver declines rooted and above-the-root references; explicit,
    ///     because the declaration is internal and not part of the public surface.
    /// </summary>
    bool IDeclinesForeignForms.DeclinesRootedAndEscaping => ForeignForms.Declines(_inner);

    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        var opened = _inner.TryOpen(reference, referrer, out resource, out decision);
        lock (_gate)
        {
            _accesses.Add(new ResourceAccess(reference, referrer, resource?.Location, resource?.Identity, decision));
        }

        return opened;
    }
}
