namespace DemaConsulting.FileScope;

/// <summary>
///     The limits that <see cref="ResourceResolverExtensions.WithLimits"/> applies to every resource a resolver opens, so
///     that memory, file, and host resolvers share them.
/// </summary>
/// <param name="MaxBytes">The largest resource in bytes; a longer one is refused with <see cref="PathFault.TooLarge"/>. Must not be negative. The default is 16 MiB.</param>
/// <param name="MaxCount">
///     The largest number of distinct resources (by <see cref="Resource.Identity"/>); the next one is refused with
///     <see cref="PathFault.TooMany"/>. <see langword="null"/> (the default) means no limit; must not be negative.
/// </param>
public sealed record ResourceLimits(long MaxBytes = 16L * 1024 * 1024, int? MaxCount = null);

/// <summary>
///     What a host predicate sees about a resource that a resolver has opened (see
///     <see cref="ResourceResolverExtensions.Filter"/>).
/// </summary>
/// <param name="Reference">The reference as written.</param>
/// <param name="Referrer">The logical location of the referring file.</param>
/// <param name="Location">Where the resource was found.</param>
/// <param name="Identity">The identity of the resource (see <see cref="Resource.Identity"/>).</param>
/// <param name="Length">The length in bytes when known.</param>
public sealed record ResourceInfo(string Reference, ContentLocation Referrer, ContentLocation Location, string Identity, long? Length);

/// <summary>
///     One resolution that <see cref="RecordingResources"/> recorded, for audit and dependency lists.
/// </summary>
/// <param name="Reference">The reference as written.</param>
/// <param name="Referrer">The logical location of the referring file.</param>
/// <param name="Location">Where the resource was found, or <see langword="null"/> when it was not opened.</param>
/// <param name="Identity">The identity of the resource, or <see langword="null"/> when it was not opened.</param>
/// <param name="Decision">The decision: allowed, or the refusal.</param>
public sealed record ResourceAccess(string Reference, ContentLocation Referrer, ContentLocation? Location, string? Identity, PathDecision Decision);
