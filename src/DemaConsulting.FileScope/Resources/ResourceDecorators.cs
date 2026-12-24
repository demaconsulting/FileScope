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

        // An unknown length is read in 8 KiB chunks and refused once a chunk would pass the limit, so an endless stream cannot
        // exhaust memory: at most the limit plus one chunk is read, and at most the limit is held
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
///     An internal declaration by a resolver that it has no namespace for rooted and above-the-root references, so that
///     its <see cref="PathFault.Rooted"/> and <see cref="PathFault.Escapes"/> mean "not mine to judge" rather than "refused".
/// </summary>
/// <remarks>
///     <para>
///         Only <see cref="MemoryResources"/> (which holds logical locations below a root) declares it, and the decorators
///         pass the declaration of the resolver they wrap. A resolver that does not implement it (a <see cref="Scope"/>, a
///         host's own resolver) owns every form, so each refusal it returns is final in an overlay: a host policy that
///         refuses with <see cref="PathFault.Rooted"/> or <see cref="PathFault.Escapes"/> can never be bypassed by a layer
///         below it.
///     </para>
///     <para>
///         The declaration is internal on purpose. A public marker would let any resolver opt out of refusal finality,
///         which is the security property of layering; an internal one cannot be applied by accident or from outside the
///         package, and a public form can still be added later without breaking anyone.
///     </para>
/// </remarks>
internal interface IDeclinesForeignForms
{
    /// <summary>
    ///     Gets a value indicating whether <see cref="PathFault.Rooted"/> and <see cref="PathFault.Escapes"/> from this
    ///     resolver mean that it has no namespace for the form (the layer below decides) instead of a refusal.
    /// </summary>
    bool DeclinesRootedAndEscaping { get; }
}

/// <summary>
///     Reads the declaration of <see cref="IDeclinesForeignForms"/> of a resolver.
/// </summary>
internal static class ForeignForms
{
    /// <summary>
    ///     Decides whether a resolver declares that it has no namespace for rooted and above-the-root references.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <returns>True only for a resolver that declares it, or a decorator over one; false for every other resolver.</returns>
    public static bool Declines(IResourceResolver resolver) => resolver is IDeclinesForeignForms { DeclinesRootedAndEscaping: true };
}

/// <summary>
///     The layered resolver that <see cref="ResourceResolverExtensions.Overlay"/> creates.
/// </summary>
internal sealed class OverlayResolver : IResourceResolver, IDeclinesForeignForms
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

    /// <summary>
    ///     Gets a value indicating whether every layer declines rooted and above-the-root references, so that an outer
    ///     overlay may pass them on; a single layer that owns them makes the refusal final.
    /// </summary>
    public bool DeclinesRootedAndEscaping => _layers.All(ForeignForms.Declines);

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

            // A miss is the next layer's to judge, and so is a form that this layer explicitly declares it has no namespace
            // for (memory, for an absolute path); every other refusal is final, including a Rooted or Escapes refusal from a
            // layer that owns those forms, so no layer below can bypass it
            var passesOn = decision.Fault == PathFault.NotFound
                || (decision.Fault is PathFault.Rooted or PathFault.Escapes && ForeignForms.Declines(_layers[index]));
            if (!passesOn)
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
internal sealed class LimitedResolver(IResourceResolver inner, ResourceLimits limits) : IResourceResolver, IDeclinesForeignForms
{
    /// <summary>The identities counted so far.</summary>
    private readonly HashSet<string> _counted = new(StringComparer.Ordinal);

    /// <summary>Guards <see cref="_counted"/>.</summary>
    private readonly object _gate = new();

    /// <summary>
    ///     Gets a value indicating whether the wrapped resolver declines rooted and above-the-root references.
    /// </summary>
    public bool DeclinesRootedAndEscaping => ForeignForms.Declines(inner);

    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        if (!inner.TryOpen(reference, referrer, out resource, out decision))
        {
            return false;
        }

        // From here the caller's resource is held in a local. The count and the length are plain reads of immutable
        // members, so nothing below can throw before the ownership decision; once it is made, either the caller owns the
        // resource (returned at once) or a using statement disposes it on every path, including a stream that throws while
        // it is buffered and a throwing dispose
        var opened = resource;
        resource = null;
        var counted = TryCount(opened.Identity, out var max);
        if (counted && opened.Length is { } known && known <= limits.MaxBytes)
        {
            // Allowed without reading: the caller owns the resource now
            resource = opened;
            return true;
        }

        using (opened)
        {
            if (!counted)
            {
                decision = PathDecision.Refuse(PathFault.TooMany, reference, $"read at most {max} distinct resources");
                return false;
            }

            if (opened.Length is { } length)
            {
                // A known length is judged before any byte is read
                decision = BoundedReader.TooLarge(reference, $"the resource is {length} bytes and the limit is {limits.MaxBytes}");
                return false;
            }

            // An unknown length is buffered up to the limit and then served from memory; the original is disposed when the
            // block ends, once it was read or when reading it threw
            if (!BoundedReader.TryRead(opened, reference, limits.MaxBytes, out var bytes, out decision))
            {
                return false;
            }

            resource = new Resource(new MemoryStream(bytes, writable: false), opened.Location, opened.Identity, bytes.Length, opened.ReducedGuarantees);
            return true;
        }
    }

    /// <summary>
    ///     Counts a resource by identity: a repeat of a counted identity is free, and a new one beyond the count limit is
    ///     refused.
    /// </summary>
    /// <param name="identity">The identity of the opened resource.</param>
    /// <param name="max">The count limit when it was reached; otherwise zero.</param>
    /// <returns>True when the resource is within the count limit (and is now counted).</returns>
    private bool TryCount(string identity, out int max)
    {
        max = 0;
        lock (_gate)
        {
            if (!_counted.Contains(identity) && limits.MaxCount is { } limit && _counted.Count >= limit)
            {
                max = limit;
                return false;
            }

            _counted.Add(identity);
            return true;
        }
    }
}

/// <summary>
///     The predicate decorator that <see cref="ResourceResolverExtensions.Filter"/> creates.
/// </summary>
/// <param name="inner">The wrapped resolver.</param>
/// <param name="deny">The predicate: null to allow, otherwise the reason to refuse.</param>
internal sealed class FilterResolver(IResourceResolver inner, Func<ResourceInfo, string?> deny) : IResourceResolver, IDeclinesForeignForms
{
    /// <summary>
    ///     Gets a value indicating whether the wrapped resolver declines rooted and above-the-root references.
    /// </summary>
    public bool DeclinesRootedAndEscaping => ForeignForms.Declines(inner);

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
internal sealed class SearchFolderResolver(IResourceResolver inner, ContentLocation[] folders) : IResourceResolver, IDeclinesForeignForms
{
    /// <summary>
    ///     Gets a value indicating whether the wrapped resolver declines rooted and above-the-root references.
    /// </summary>
    public bool DeclinesRootedAndEscaping => ForeignForms.Declines(inner);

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
internal sealed class CancellationResolver(IResourceResolver inner, CancellationToken token) : IResourceResolver, IDeclinesForeignForms
{
    /// <summary>
    ///     Gets a value indicating whether the wrapped resolver declines rooted and above-the-root references.
    /// </summary>
    public bool DeclinesRootedAndEscaping => ForeignForms.Declines(inner);

    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        token.ThrowIfCancellationRequested();
        return inner.TryOpen(reference, referrer, out resource, out decision);
    }
}
