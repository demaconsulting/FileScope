using System.Diagnostics.CodeAnalysis;

namespace DemaConsulting.FileScope;

/// <summary>
///     Convenience forms and decorators over <see cref="IResourceResolver"/>.
/// </summary>
/// <remarks>
///     The decorators wrap any resolver (a <see cref="Scope"/>, a <see cref="MemoryResources"/>, or a host's own) and
///     return a resolver, so they compose: <c>memory.Overlay(scope).WithLimits(limits).Recording()</c>. None of them
///     weakens the wrapped resolver: a refusal from the wrapped resolver is returned as it is, and every decorator opens
///     a resource only through the wrapped resolver. All are safe to use from several threads.
/// </remarks>
public static class ResourceResolverExtensions
{
    /// <summary>
    ///     Decides whether a decision means that there is no such resource: a miss that a search may continue past.
    /// </summary>
    /// <param name="decision">The decision to examine.</param>
    /// <returns>True for a refusal with <see cref="PathFault.NotFound"/> or <see cref="PathFault.Hidden"/>.</returns>
    public static bool IsMissing(this PathDecision decision) =>
        !decision.IsAllowed && decision.Fault is PathFault.NotFound or PathFault.Hidden;

    /// <summary>
    ///     Tries to open the resource that a reference names, with no referring file (the root).
    /// </summary>
    /// <param name="resolver">The resolver. Must not be null.</param>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="resource">The opened resource when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision.</param>
    /// <returns>True when the resource was opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolver"/> or <paramref name="reference"/> is null.</exception>
    public static bool TryOpen(this IResourceResolver resolver, string reference, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return resolver.TryOpen(reference, ContentLocation.Root, out resource, out decision);
    }

    /// <summary>
    ///     Reads a whole resource, bounded.
    /// </summary>
    /// <remarks>
    ///     A resource whose known length exceeds <paramref name="maxBytes"/> is refused before any byte is read; a stream
    ///     of unknown length is read in chunks of 8 KiB and refused as soon as a chunk would pass the limit, so at most
    ///     <paramref name="maxBytes"/> plus one chunk (8,192 bytes) is read from it and at most <paramref name="maxBytes"/>
    ///     is held in memory, and an endless stream cannot exhaust memory.
    /// </remarks>
    /// <param name="resolver">The resolver. Must not be null.</param>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="referrer">The logical location of the referring file.</param>
    /// <param name="maxBytes">The largest content in bytes. Must not be negative.</param>
    /// <param name="content">The content when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision: allowed, or the refusal, including <see cref="PathFault.TooLarge"/>.</param>
    /// <returns>True when the content was read.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolver"/> or <paramref name="reference"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxBytes"/> is negative.</exception>
    public static bool TryReadAllBytes(
        this IResourceResolver resolver,
        string reference,
        ContentLocation referrer,
        long maxBytes,
        [NotNullWhen(true)] out byte[]? content,
        out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        content = null;
        if (!resolver.TryOpen(reference, referrer, out var resource, out decision))
        {
            return false;
        }

        using (resource)
        {
            return BoundedReader.TryRead(resource, reference, maxBytes, out content, out decision);
        }
    }

    /// <summary>
    ///     Opens a resource, or throws the exception that matches the refusal.
    /// </summary>
    /// <param name="resolver">The resolver. Must not be null.</param>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="referrer">The logical location of the referring file; the root by default.</param>
    /// <returns>The opened resource; the caller disposes it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolver"/> or <paramref name="reference"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault, such as a remote URL or a network path.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal.</exception>
    /// <exception cref="FileNotFoundException">Thrown when there is no such resource.</exception>
    public static Resource Open(this IResourceResolver resolver, string reference, ContentLocation referrer = default)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return resolver.TryOpen(reference, referrer, out var resource, out var decision) ? resource : throw decision.ToException();
    }

    /// <summary>
    ///     Layers two resolvers: the top one answers first, the one below supplies what the top one does not have.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A <see cref="PathFault.NotFound"/> falls through to the layer below. So do <see cref="PathFault.Rooted"/> and
    ///         <see cref="PathFault.Escapes"/>, but only from a layer that declares it has no absolute or higher namespace,
    ///         which only <see cref="MemoryResources"/> (and a decorator over it) does: they then mean "not mine to judge",
    ///         and the layer below decides, so a trusted scope still reaches an absolute path or a parent folder while a
    ///         contained scope still refuses it. Every other refusal is final, including <c>Rooted</c> and <c>Escapes</c>
    ///         from a <see cref="Scope"/> or a host's own resolver, which are refusals and not a declaration, so a denial in
    ///         one layer can never be bypassed through another. A <see cref="PathFault.Hidden"/> entry stops the search and
    ///         is reported as <see cref="PathFault.NotFound"/>.
    ///     </para>
    ///     <para>
    ///         Remote, network, device, and stream references are refused by the first layer before either layer reads
    ///         anything. Chained overlays are one overlay with several layers, so a hidden entry masks every layer below
    ///         it.
    ///     </para>
    /// </remarks>
    /// <param name="top">The resolver that answers first. Must not be null.</param>
    /// <param name="below">The resolver that answers what the top one does not have. Must not be null.</param>
    /// <returns>The layered resolver.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="top"/> or <paramref name="below"/> is null.</exception>
    public static IResourceResolver Overlay(this IResourceResolver top, IResourceResolver below)
    {
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(below);
        return new OverlayResolver([.. OverlayResolver.LayersOf(top), .. OverlayResolver.LayersOf(below)]);
    }

    /// <summary>
    ///     Applies a size limit and an optional limit on the number of distinct resources to every resource that is opened.
    /// </summary>
    /// <remarks>
    ///     The result is stateful: it counts the distinct resources it has opened, so use one for each build or operation.
    ///     A resource longer than <see cref="ResourceLimits.MaxBytes"/> is refused with <see cref="PathFault.TooLarge"/>
    ///     before any byte is read; one of unknown length is buffered in chunks of 8 KiB up to the limit (at most the limit
    ///     plus one chunk is read from its stream, and at most the limit is held). The next distinct
    ///     <see cref="Resource.Identity"/> beyond <see cref="ResourceLimits.MaxCount"/> is refused with
    ///     <see cref="PathFault.TooMany"/>; a repeat of a counted resource and a miss do not count.
    /// </remarks>
    /// <param name="inner">The resolver to limit. Must not be null.</param>
    /// <param name="limits">The limits. Must not be null.</param>
    /// <returns>The limited resolver.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> or <paramref name="limits"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a limit is negative.</exception>
    public static IResourceResolver WithLimits(this IResourceResolver inner, ResourceLimits limits)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfNegative(limits.MaxBytes);
        if (limits.MaxCount is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), limits.MaxCount, "MaxCount must not be negative.");
        }

        return new LimitedResolver(inner, limits);
    }

    /// <summary>
    ///     Records every resolution of a resolver.
    /// </summary>
    /// <param name="inner">The resolver to record. Must not be null.</param>
    /// <returns>The recording resolver; read <see cref="RecordingResources.Accesses"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> is null.</exception>
    public static RecordingResources Recording(this IResourceResolver inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return new RecordingResources(inner);
    }

    /// <summary>
    ///     Adds a host predicate that can refuse a resource after the wrapped resolver opened it.
    /// </summary>
    /// <remarks>
    ///     The predicate sees the opened resource (memory and disk alike) and returns <see langword="null"/> to allow it or
    ///     the reason to refuse it; a refused resource is disposed unread and reported as <see cref="PathFault.Denied"/>
    ///     with the reason as its hint. A predicate that throws propagates its exception, and the resource is disposed.
    /// </remarks>
    /// <param name="inner">The resolver to filter. Must not be null.</param>
    /// <param name="deny">The predicate. Must not be null.</param>
    /// <returns>The filtering resolver.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> or <paramref name="deny"/> is null.</exception>
    public static IResourceResolver Filter(this IResourceResolver inner, Func<ResourceInfo, string?> deny)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(deny);
        return new FilterResolver(inner, deny);
    }

    /// <summary>
    ///     After a miss relative to the referrer, tries each folder in order (a resource path).
    /// </summary>
    /// <remarks>
    ///     Each folder is tried as <c>folder/reference</c> from the root. A refusal ends the search: it is returned as it
    ///     is and the later folders are not tried. A reference that is rooted is not searched. When every folder misses,
    ///     the original miss is returned.
    /// </remarks>
    /// <param name="inner">The resolver to search. Must not be null.</param>
    /// <param name="folders">The folders to try, in order. Must not be null.</param>
    /// <returns>The searching resolver.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> or <paramref name="folders"/> is null.</exception>
    public static IResourceResolver WithSearchFolders(this IResourceResolver inner, IEnumerable<ContentLocation> folders)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(folders);
        return new SearchFolderResolver(inner, [.. folders]);
    }

    /// <summary>
    ///     Throws <see cref="OperationCanceledException"/> before each resolution once the token is canceled.
    /// </summary>
    /// <param name="inner">The resolver to guard. Must not be null.</param>
    /// <param name="token">The token to observe.</param>
    /// <returns>The guarding resolver.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> is null.</exception>
    public static IResourceResolver WithCancellation(this IResourceResolver inner, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return new CancellationResolver(inner, token);
    }
}
