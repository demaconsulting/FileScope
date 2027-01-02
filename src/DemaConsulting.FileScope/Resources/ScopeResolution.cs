using System.Diagnostics.CodeAnalysis;

namespace DemaConsulting.FileScope;

/// <summary>
///     Resolves a reference against a <see cref="Scope"/>: classifies it, maps it to the path the scope understands, and
///     opens it through the scope's own handle-based decision.
/// </summary>
/// <remarks>
///     Holds no state and no policy of its own: every decision about roots, links, hard links, mounts, and file systems is
///     the scope's, made on the opened handle, so the resolver is exactly as safe as <see cref="Scope.TryOpenRead"/>.
///     Thread-safe.
/// </remarks>
internal static class ScopeResolution
{
    /// <summary>
    ///     Opens the resource that a reference names through a scope.
    /// </summary>
    /// <param name="scope">The scope that decides.</param>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="referrer">The logical location of the referring file.</param>
    /// <param name="resource">The opened resource when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision.</param>
    /// <returns>True when the resource was opened.</returns>
    public static bool TryOpen(Scope scope, string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        resource = null;

        // Refuse what is never local before any file-system access
        if (!ReferenceSyntax.TryClassify(reference, out var kind, out var text, out decision))
        {
            return false;
        }

        // Windows cannot name a file with these characters, and the operating system reports the attempt as an I/O error
        // rather than a decision; a reference with one is a refusal, like a control character
        if (OperatingSystem.IsWindows() && text.AsSpan().IndexOfAny("<>\"|?*") >= 0)
        {
            decision = PathDecision.Refuse(PathFault.InvalidName, reference);
            return false;
        }

        string scopePath;
        ContentLocation location;
        if (kind == ReferenceKind.Relative)
        {
            // A relative reference resolves lexically against the referrer's folder and is handed to the scope relative
            // to its base folder, exactly as a relative path of TryOpenRead; no process working directory is read. A
            // referrer that is anchored (a file on another volume) gives a drive path, which the scope reads as it reads
            // any rooted path
            if (!referrer.TryResolve(reference, out location, out decision))
            {
                return false;
            }

            scopePath = location.IsRoot ? "." : location.Path;
        }
        else if (!TryLocateRooted(scope, reference, text, out scopePath, out location, out decision))
        {
            return false;
        }

        // The scope decides on the opened handle: roots, links, hard links, mounts, file system, regular file
        if (!scope.TryOpenRead(scopePath, out var file, out decision))
        {
            return false;
        }

        resource = new Resource(file.Stream, location, file.FinalPath, file.Length, file.ReducedGuarantees, owner: file);
        return true;
    }

    /// <summary>
    ///     Maps a rooted reference to the scope path and to its location: relative to the scope's base folder, or anchored
    ///     at its drive when the file is on another volume.
    /// </summary>
    /// <remarks>
    ///     The location is the referrer of the references that the file makes, so it must name where the file was found in a
    ///     way that a relative reference can be resolved against (<see cref="ContentLocation.TryResolve"/>) and that a
    ///     consumer can show and use as a key. A path on the same volume as the base folder is relative to it, as the
    ///     relative paths of the scope are. A path on another volume has no relative form, but the scope reads it exactly
    ///     as it reads the same path from <see cref="Scope.TryOpenRead"/> (the roots, links, and mounts decide, by
    ///     identity), so the only thing missing is a location: it is the resolved path itself, anchored at its drive (see
    ///     <see cref="ContentLocation"/>). No decision is made here.
    /// </remarks>
    /// <param name="scope">The scope that decides.</param>
    /// <param name="reference">The reference as written.</param>
    /// <param name="text">The rooted local path from the classifier.</param>
    /// <param name="scopePath">The path to hand to the scope.</param>
    /// <param name="location">The location relative to the scope's base folder, or the anchored location.</param>
    /// <param name="decision">The refusal when the reference cannot be mapped.</param>
    /// <returns>True when the reference could be mapped.</returns>
    private static bool TryLocateRooted(Scope scope, string reference, string text, out string scopePath, out ContentLocation location, out PathDecision decision)
    {
        // A rooted reference ignores the referrer; the scope's roots decide whether it is allowed at all
        scopePath = text;
        location = ContentLocation.Root;
        string full;
        string relative;
        try
        {
            full = scope.Resolve(text);
            relative = System.IO.Path.GetRelativePath(scope.BaseDirectory, full);
        }
        catch (PathException ex)
        {
            decision = PathDecision.Refuse(ex.Fault, reference, ex.Hint);
            return false;
        }

        // Another volume than the base folder has no relative form: the location is the resolved path, anchored at its
        // drive, and the scope decides on the file as for any other path
        if (System.IO.Path.IsPathRooted(relative))
        {
            if (!ContentLocation.TryAnchor(full, out location))
            {
                decision = PathDecision.Refuse(PathFault.Unsupported, reference, "use a scope whose base folder is on the same volume as the file");
                return false;
            }

            decision = PathDecision.Allow(reference);
            return true;
        }

        if (!ContentLocation.TryParse(relative, out location, out decision))
        {
            decision = PathDecision.Refuse(decision.Fault, reference, decision.Hint);
            return false;
        }

        decision = PathDecision.Allow(reference);
        return true;
    }
}
