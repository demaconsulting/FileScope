using System.Diagnostics.CodeAnalysis;

namespace DemaConsulting.FileScope;

/// <summary>
///     Reads a resource into memory under a byte limit; shared by <c>TryReadAllBytes</c> and the limit decorator.
/// </summary>
internal static class BoundedReader
{
    /// <summary>
    ///     Reads the whole stream of a resource, refusing content longer than the limit.
    /// </summary>
    /// <param name="resource">The opened resource; the caller disposes it.</param>
    /// <param name="reference">The reference as written, for the refusal.</param>
    /// <param name="maxBytes">The largest content in bytes.</param>
    /// <param name="content">The content when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision: allowed, or <see cref="PathFault.TooLarge"/>.</param>
    /// <returns>True when the content was read within the limit.</returns>
    public static bool TryRead(Resource resource, string reference, long maxBytes, [NotNullWhen(true)] out byte[]? content, out PathDecision decision)
    {
        content = null;

        // A known length is judged before any byte is read
        if (resource.Length is { } length && length > maxBytes)
        {
            decision = TooLarge(reference, $"the resource is {length} bytes and the limit is {maxBytes}");
            return false;
        }

        // An unknown length is read in chunks and stopped one byte past the limit, so an endless stream cannot exhaust memory
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = resource.Stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + count > maxBytes)
            {
                decision = TooLarge(reference, $"the resource is longer than the limit of {maxBytes} bytes");
                return false;
            }

            buffer.Write(chunk, 0, count);
        }

        content = buffer.ToArray();
        decision = PathDecision.Allow(reference);
        return true;
    }

    /// <summary>
    ///     Creates the refusal of a resource over the size limit.
    /// </summary>
    /// <param name="reference">The reference as written.</param>
    /// <param name="hint">The size facts, as the fix text.</param>
    /// <returns>A <see cref="PathFault.TooLarge"/> refusal.</returns>
    public static PathDecision TooLarge(string reference, string hint) => PathDecision.Refuse(PathFault.TooLarge, reference, hint);
}

/// <summary>
///     The layered resolver that <see cref="ResourceResolverExtensions.Overlay"/> creates.
/// </summary>
internal sealed class OverlayResolver : IResourceResolver
{
    /// <summary>The layers, top first; at least two.</summary>
    private readonly IResourceResolver[] _layers;

    /// <summary>
    ///     Initializes a new instance of the <see cref="OverlayResolver"/> class.
    /// </summary>
    /// <param name="layers">The layers, top first.</param>
    public OverlayResolver(IResourceResolver[] layers) => _layers = layers;

    /// <summary>
    ///     Gets the layers of a resolver: those of an overlay, or the resolver itself.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <returns>The layers, top first.</returns>
    public static IEnumerable<IResourceResolver> LayersOf(IResourceResolver resolver) =>
        resolver is OverlayResolver overlay ? overlay._layers : [resolver];

    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        resource = null;
        decision = default;
        for (var index = 0; index < _layers.Length; index++)
        {
            if (_layers[index].TryOpen(reference, referrer, out resource, out decision))
            {
                return true;
            }

            // A masked entry ends the search as a miss; no layer below may supply it
            if (decision.Fault == PathFault.Hidden)
            {
                decision = PathDecision.Refuse(PathFault.NotFound, reference);
                return false;
            }

            // A miss, or a form that this layer has no namespace for, is the next layer's to judge; any other refusal is final
            if (decision.Fault is not (PathFault.NotFound or PathFault.Rooted or PathFault.Escapes))
            {
                return false;
            }
        }

        return false;
    }
}

/// <summary>
///     The limit decorator that <see cref="ResourceResolverExtensions.WithLimits"/> creates.
/// </summary>
/// <param name="inner">The wrapped resolver.</param>
/// <param name="limits">The limits.</param>
internal sealed class LimitedResolver(IResourceResolver inner, ResourceLimits limits) : IResourceResolver
{
    /// <summary>The identities counted so far.</summary>
    private readonly HashSet<string> _counted = new(StringComparer.Ordinal);

    /// <summary>Guards <see cref="_counted"/>.</summary>
    private readonly object _gate = new();

    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        if (!inner.TryOpen(reference, referrer, out resource, out decision))
        {
            return false;
        }

        // Count the distinct resources; a repeat of a counted one is free
        lock (_gate)
        {
            if (!_counted.Contains(resource.Identity) && limits.MaxCount is { } max && _counted.Count >= max)
            {
                resource.Dispose();
                resource = null;
                decision = PathDecision.Refuse(PathFault.TooMany, reference, $"read at most {max} distinct resources");
                return false;
            }

            _counted.Add(resource.Identity);
        }

        if (resource.Length is not null)
        {
            // A known length is judged before any byte is read
            if (resource.Length > limits.MaxBytes)
            {
                var length = resource.Length;
                resource.Dispose();
                resource = null;
                decision = BoundedReader.TooLarge(reference, $"the resource is {length} bytes and the limit is {limits.MaxBytes}");
                return false;
            }

            return true;
        }

        // An unknown length is buffered up to the limit and then served from memory
        var original = resource;
        if (!BoundedReader.TryRead(original, reference, limits.MaxBytes, out var bytes, out decision))
        {
            original.Dispose();
            resource = null;
            return false;
        }

        original.Dispose();
        resource = new Resource(new MemoryStream(bytes, writable: false), original.Location, original.Identity, bytes.Length, original.ReducedGuarantees);
        return true;
    }
}

/// <summary>
///     The predicate decorator that <see cref="ResourceResolverExtensions.Filter"/> creates.
/// </summary>
/// <param name="inner">The wrapped resolver.</param>
/// <param name="deny">The predicate: null to allow, otherwise the reason to refuse.</param>
internal sealed class FilterResolver(IResourceResolver inner, Func<ResourceInfo, string?> deny) : IResourceResolver
{
    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        if (!inner.TryOpen(reference, referrer, out resource, out decision))
        {
            return false;
        }

        // The predicate sees the opened resource; a throwing predicate must not leak the handle
        string? reason;
        try
        {
            reason = deny(new ResourceInfo(reference, referrer, resource.Location, resource.Identity, resource.Length));
        }
        catch
        {
            resource.Dispose();
            resource = null;
            throw;
        }

        if (reason is null)
        {
            return true;
        }

        resource.Dispose();
        resource = null;
        decision = PathDecision.Refuse(PathFault.Denied, reference, reason);
        return false;
    }
}

/// <summary>
///     The resource-path decorator that <see cref="ResourceResolverExtensions.WithSearchFolders"/> creates.
/// </summary>
/// <param name="inner">The wrapped resolver.</param>
/// <param name="folders">The folders to try, in order.</param>
internal sealed class SearchFolderResolver(IResourceResolver inner, ContentLocation[] folders) : IResourceResolver
{
    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        if (inner.TryOpen(reference, referrer, out resource, out decision))
        {
            return true;
        }

        // Only a miss is searched past; a refusal is final
        if (!decision.IsMissing())
        {
            return false;
        }

        var miss = decision;
        foreach (var folder in folders)
        {
            if (!folder.TryResolveInFolder(reference, out var candidate, out _))
            {
                continue;
            }

            if (inner.TryOpen(candidate.IsRoot ? "." : candidate.Path, ContentLocation.Root, out resource, out var next))
            {
                decision = next;
                return true;
            }

            if (!next.IsMissing())
            {
                decision = next;
                return false;
            }
        }

        decision = miss;
        return false;
    }
}

/// <summary>
///     The cancellation decorator that <see cref="ResourceResolverExtensions.WithCancellation"/> creates.
/// </summary>
/// <param name="inner">The wrapped resolver.</param>
/// <param name="token">The token to observe.</param>
internal sealed class CancellationResolver(IResourceResolver inner, CancellationToken token) : IResourceResolver
{
    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        token.ThrowIfCancellationRequested();
        return inner.TryOpen(reference, referrer, out resource, out decision);
    }
}
