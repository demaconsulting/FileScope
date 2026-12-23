using System.Diagnostics.CodeAnalysis;

namespace DemaConsulting.FileScope;

/// <summary>
///     Resolves a reference, as a document wrote it, to an opened <see cref="Resource"/>: the one abstraction through which
///     a library reads content that a document refers to, whether the content is a file, a string in memory, or anything a
///     host supplies.
/// </summary>
/// <remarks>
///     <para>
///         The reference is the text exactly as written ('img/a.png', '../data.csv', 'https://x/y'); the resolver, not the
///         caller, classifies it and refuses what is never a local resource. The referrer is the logical location of the
///         file that contains the reference (the root when there is none), and a relative reference resolves against its
///         folder.
///     </para>
///     <para>
///         A miss is <see cref="PathFault.NotFound"/>; every other fault is a refusal. A caller that searches several
///         candidates continues past a miss (<see cref="ResourceResolverExtensions.IsMissing"/>) and stops at a refusal.
///         An implementation never throws for a miss or a refusal; it may throw <see cref="ObjectDisposedException"/>,
///         <see cref="OperationCanceledException"/> (see <see cref="ResourceResolverExtensions.WithCancellation"/>), or
///         <see cref="IOException"/> for an operating-system error that is not a decision, as
///         <see cref="Scope.TryOpenRead"/> does. <see cref="Scope"/>, <see cref="MemoryResources"/>, and every
///         decorator of <see cref="ResourceResolverExtensions"/> are safe to use from several threads; an implementation
///         of a host states its own thread safety.
///     </para>
///     <para>
///         A host that wants more than the standard resolvers (a zip file, a database, an allow-listed HTTP source)
///         implements this one method, and reuses the classifier through <see cref="ContentLocation.TryResolve"/>. Members
///         may be added later as default interface methods, so implementers are not broken.
///     </para>
/// </remarks>
public interface IResourceResolver
{
    /// <summary>
    ///     Tries to open the resource that a reference names.
    /// </summary>
    /// <param name="reference">The reference text exactly as written in the document. Must not be null.</param>
    /// <param name="referrer">The logical location of the referring file; the root (the default value) when there is none.</param>
    /// <param name="resource">The opened resource when allowed; otherwise <see langword="null"/>. The caller disposes it.</param>
    /// <param name="decision">The decision: allowed, or the refusal (<see cref="PathFault.NotFound"/> for a miss).</param>
    /// <returns>True when the resource was opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reference"/> is null.</exception>
    bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision);
}
