using System.Diagnostics.CodeAnalysis;

namespace DemaConsulting.FileScope;

/// <summary>
///     Static path operations that never read the process working directory: join, normalize, classify, resolve
///     against an explicit base, lexical containment, on-disk case, and display form.
/// </summary>
/// <remarks>
///     These operations replace <c>Path.Combine</c>, which silently drops earlier segments when a later one is rooted,
///     and <c>Path.GetFullPath</c>, which resolves against hidden process state and trims trailing dots and spaces.
///     Every operation except <see cref="GetOnDiskCase(string)"/> is lexical and performs no I/O. Stateless and thread-safe.
/// </remarks>
public static class FsPath
{
    /// <summary>
    ///     Joins a base path and further segments without ever dropping an earlier segment.
    /// </summary>
    /// <remarks>
    ///     Segments are concatenated with single separators and the text is not normalized (the semantics of
    ///     <c>Path.Join</c>), but a segment after the first that is fully qualified, drive-relative, or root-relative
    ///     is refused instead of replacing what came before. Empty segments are skipped.
    /// </remarks>
    /// <param name="basePath">The first segment; may be empty or rooted. Must not be null.</param>
    /// <param name="segments">The further segments, each relative. Must not be null or contain null.</param>
    /// <returns>The joined path text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument or a segment is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.Rooted"/>, <see cref="PathFault.DriveRelative"/>,
    ///     <see cref="PathFault.RootRelative"/>, or <see cref="PathFault.DeviceNamespace"/> for a later segment that
    ///     is not relative.
    /// </exception>
    public static string Join(string basePath, params string[] segments) =>
        Join(basePath, segments, PathRules.Current);

    /// <summary>
    ///     Normalizes a path lexically: one separator, '.' segments removed, '..' segments collapsed, duplicate
    ///     separators removed.
    /// </summary>
    /// <remarks>
    ///     A '..' that would rise above the start of a relative path is kept, so escapes stay visible; a '..' at a
    ///     root is dropped. Extended-length paths are returned in their ordinary form. Trailing dots and spaces are
    ///     kept. The file system and the working directory are not used.
    /// </remarks>
    /// <param name="path">The path. Must not be null.</param>
    /// <returns>The normalized path; '.' for a relative path that collapses to nothing.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidName"/> for empty text or NUL, and with
    ///     <see cref="PathFault.DeviceNamespace"/>, <see cref="PathFault.DriveRelative"/>, or
    ///     <see cref="PathFault.RootRelative"/> for forms that have no lexical normal form.
    /// </exception>
    public static string Normalize(string path) => PathNormalizer.Normalize(PathSyntax.Parse(path, PathRules.Current));

    /// <summary>
    ///     Classifies the form of a path as written.
    /// </summary>
    /// <param name="path">The path. Must not be null.</param>
    /// <returns>The form of the path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.InvalidName"/> for empty text or NUL.</exception>
    public static PathForm Classify(string path) => PathSyntax.Parse(path, PathRules.Current).Form;

    /// <summary>
    ///     Resolves a path against a base folder supplied by the caller.
    /// </summary>
    /// <remarks>
    ///     A fully qualified, extended-length, or network path is returned normalized and the base is not used; a
    ///     relative path is joined to the base and normalized. The process working directory is never read: a caller
    ///     that wants it passes it as the base.
    /// </remarks>
    /// <param name="baseDirectory">The base folder; must be fully qualified when the path is relative.</param>
    /// <param name="path">The path to resolve. Must not be null.</param>
    /// <returns>The resolved, normalized, fully qualified path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with the form's fault for device-namespace, drive-relative, and root-relative paths or bases, with
    ///     <see cref="PathFault.Unsupported"/> for a relative path with a base that is not fully qualified, and with
    ///     <see cref="PathFault.InvalidName"/> for empty text or NUL.
    /// </exception>
    public static string Resolve(string baseDirectory, string path) =>
        Resolve(baseDirectory, path, PathRules.Current).Text;

    /// <summary>
    ///     Decides lexically whether a path is a root folder or lies below it.
    /// </summary>
    /// <remarks>
    ///     Both paths are normalized and compared with <see cref="PathIdentity"/>: the path is under the root when it
    ///     equals the root or continues it after a separator, so a sibling such as 'root-other' is not under 'root'.
    ///     A root that ends with a separator (a volume root such as 'C:\' or '/') gets no second separator. Links are
    ///     not resolved.
    /// </remarks>
    /// <param name="root">The root folder. Must not be null.</param>
    /// <param name="path">The path to test. Must not be null.</param>
    /// <returns>True when the path is the root or below it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">Thrown when either path cannot be normalized (see <see cref="Normalize"/>).</exception>
    public static bool IsUnder(string root, string path) =>
        IsUnderNormalized(Normalize(root), Normalize(path), PathRules.Current, IdentityRules.Current);

    /// <summary>
    ///     Resolves an untrusted relative path, such as a zip entry name, under a root folder or refuses it.
    /// </summary>
    /// <remarks>
    ///     Non-relative input is refused, each segment must be a valid name (reserved device names are refused except
    ///     on Linux), and the normalized result must stay under the root. Names that merely contain '..', such as
    ///     'a..b.txt' or '..data', are ordinary names.
    /// </remarks>
    /// <param name="root">The fully qualified root folder. Must not be null.</param>
    /// <param name="untrustedRelative">The relative path to resolve. Must not be null.</param>
    /// <returns>The normalized, fully qualified path under the root.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.Rooted"/>, <see cref="PathFault.DriveRelative"/>,
    ///     <see cref="PathFault.RootRelative"/>, or <see cref="PathFault.DeviceNamespace"/> for non-relative input; with
    ///     <see cref="PathFault.InvalidName"/>, <see cref="PathFault.ReservedName"/>, or <see cref="PathFault.TooLong"/>
    ///     for an invalid segment; with <see cref="PathFault.Escapes"/> when the result leaves the root; and with
    ///     <see cref="PathFault.Unsupported"/> when the root is not fully qualified.
    /// </exception>
    public static string ResolveUnder(string root, string untrustedRelative) =>
        ResolveUnder(root, untrustedRelative, PathRules.Current, checkReserved: !OperatingSystem.IsLinux());

    /// <summary>
    ///     Resolves an untrusted relative path under a root folder, reporting a refusal as a decision instead of an
    ///     exception.
    /// </summary>
    /// <param name="root">The fully qualified root folder. Must not be null.</param>
    /// <param name="untrustedRelative">The relative path to resolve. Must not be null.</param>
    /// <param name="path">The resolved path when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">
    ///     The decision, with the same fault and message as the exception of <see cref="ResolveUnder(string, string)"/>.
    /// </param>
    /// <returns>True when the path was resolved under the root.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static bool TryResolveUnder(
        string root,
        string untrustedRelative,
        [NotNullWhen(true)] out string? path,
        out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(untrustedRelative);
        try
        {
            path = ResolveUnder(root, untrustedRelative);
            decision = PathDecision.Allow(untrustedRelative);
            return true;
        }
        catch (PathException ex)
        {
            path = null;
            decision = ex.ToDecision();
            return false;
        }
    }

    /// <summary>
    ///     Returns the on-disk spelling of an existing path.
    /// </summary>
    /// <remarks>
    ///     Each parent folder is listed and the entry whose name equals the segment exactly, or else the single entry
    ///     equal to it ignoring case, is chosen. Generated links and reports need the real spelling to work on
    ///     case-sensitive systems. This is a trusted operation: links in the path are followed.
    /// </remarks>
    /// <param name="path">A fully qualified path to an existing entry. Must not be null.</param>
    /// <returns>The path with each segment in its on-disk spelling.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.Ambiguous"/> when a segment matches more than one entry ignoring case, and
    ///     with <see cref="PathFault.Unsupported"/> for a path that is not fully qualified.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when a segment matches no entry.</exception>
    public static string GetOnDiskCase(string path) =>
        GetOnDiskCase(path, FileSystemPrimitives.ForCurrentPlatform(), PathRules.Current);

    /// <summary>
    ///     Converts a path to forward slashes for display and reports.
    /// </summary>
    /// <remarks>
    ///     On Windows every '\' becomes '/'. On Linux and macOS '\' is an ordinary name character, so the path is
    ///     returned unchanged.
    /// </remarks>
    /// <param name="path">The path. Must not be null.</param>
    /// <returns>The path with forward slashes.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    public static string ToForwardSlashes(string path) => ToForwardSlashes(path, PathRules.Current);

    /// <summary>
    ///     Joins segments under explicit rules (see <see cref="Join(string, string[])"/>).
    /// </summary>
    /// <param name="basePath">The first segment. Must not be null.</param>
    /// <param name="segments">The further segments. Must not be null.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The joined path text.</returns>
    internal static string Join(string basePath, IReadOnlyList<string> segments, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(basePath);
        ArgumentNullException.ThrowIfNull(segments);

        var result = new System.Text.StringBuilder(basePath);
        foreach (var segment in segments)
        {
            if (segment is null)
            {
                throw new ArgumentNullException(nameof(segments), "A segment is null.");
            }

            if (segment.Length == 0)
            {
                continue;
            }

            // A later segment must be relative: anything else would silently replace the base
            var form = PathSyntax.Parse(segment, rules).Form;
            if (form != PathForm.Relative)
            {
                var fault = PathNormalizer.FaultOf(form);
                throw new PathException(fault == PathFault.None ? PathFault.Rooted : fault, segment);
            }

            // Concatenate with exactly one separator between the parts
            if (result.Length > 0 && !rules.IsSeparator(result[^1]))
            {
                result.Append(rules.Separator);
            }

            result.Append(segment);
        }

        return result.ToString();
    }

    /// <summary>
    ///     Resolves a path against a base under explicit rules (see <see cref="Resolve(string, string)"/>).
    /// </summary>
    /// <param name="baseDirectory">The base folder. Must not be null.</param>
    /// <param name="path">The path. Must not be null.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The resolved path as a root and collapsed segments.</returns>
    internal static ResolvedPath Resolve(string baseDirectory, string path, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(baseDirectory);
        ArgumentNullException.ThrowIfNull(path);

        // A rooted path ignores the base; forms without a lexical meaning are refused
        var parsed = PathSyntax.Parse(path, rules);
        PathNormalizer.ThrowIfUnresolvable(parsed);
        if (parsed.IsFullyQualified)
        {
            return new ResolvedPath(parsed.Root, PathNormalizer.CollapseSegments(parsed.Segments, rooted: true), rules);
        }

        // A relative path is resolved against the caller's base, which must itself be fully qualified
        var parsedBase = PathSyntax.Parse(baseDirectory, rules);
        PathNormalizer.ThrowIfUnresolvable(parsedBase);
        if (!parsedBase.IsFullyQualified)
        {
            throw new PathException(PathFault.Unsupported, baseDirectory, "pass a fully qualified base folder");
        }

        var segments = PathNormalizer.CollapseSegments(parsedBase.Segments.Concat(parsed.Segments), rooted: true);
        return new ResolvedPath(parsedBase.Root, segments, rules);
    }

    /// <summary>
    ///     Decides whether a normalized path is a normalized root or below it under an identity rule.
    /// </summary>
    /// <param name="root">The normalized root.</param>
    /// <param name="path">The normalized path.</param>
    /// <param name="rules">The lexical rules that define the separator.</param>
    /// <param name="rule">The identity rule for comparison.</param>
    /// <returns>True when the path equals the root or continues it after a separator.</returns>
    internal static bool IsUnderNormalized(string root, string path, PathRules rules, IdentityRule rule)
    {
        var preparedRoot = PathIdentity.Prepare(root, rule);
        var preparedPath = PathIdentity.Prepare(path, rule);
        var comparison = PathIdentity.ComparisonFor(rule);
        if (string.Equals(preparedRoot, preparedPath, comparison))
        {
            return true;
        }

        // A volume root already ends with a separator; any other root needs one before the continuation
        var prefix = rules.IsSeparator(preparedRoot[^1]) ? preparedRoot : preparedRoot + rules.Separator;
        return preparedPath.StartsWith(prefix, comparison);
    }

    /// <summary>
    ///     Resolves an untrusted relative path under a root, checking each name by the platform's own naming rules
    ///     instead of the portable rules of <see cref="ResolveUnder(string, string)"/>.
    /// </summary>
    /// <remarks>
    ///     The same relative-form and escape refusals as <see cref="ResolveUnder(string, string)"/>. On Linux and macOS
    ///     every name that is not empty or NUL is accepted (<c>a.pdf:2</c>, <c>a*b</c>, <c>a?</c>). On Windows a colon in a
    ///     name is refused with <see cref="PathFault.AlternateStream"/>, as the scope refuses it, and the other Windows
    ///     rules apply: a trailing dot or space and the forbidden characters (<see cref="PathFault.InvalidName"/>) and
    ///     reserved device names (<see cref="PathFault.ReservedName"/>).
    /// </remarks>
    /// <param name="root">The fully qualified root folder. Must not be null.</param>
    /// <param name="untrustedRelative">The relative path to resolve. Must not be null.</param>
    /// <returns>The normalized, fully qualified path under the root.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">Thrown as <see cref="ResolveUnder(string, string)"/> does, with the native name faults above.</exception>
    internal static string ResolveUnderNative(string root, string untrustedRelative) =>
        ResolveUnder(root, untrustedRelative, PathRules.Current, checkReserved: true, native: true);

    /// <summary>
    ///     Resolves an untrusted relative path under a root under explicit rules (see <see cref="ResolveUnder(string, string)"/>).
    /// </summary>
    /// <param name="root">The fully qualified root folder. Must not be null.</param>
    /// <param name="untrustedRelative">The relative path. Must not be null.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <param name="checkReserved">True to refuse reserved device names.</param>
    /// <param name="native">
    ///     True to check each name by the platform's own rules (see <see cref="ResolveUnderNative"/>) instead of the
    ///     portable rules.
    /// </param>
    /// <returns>The normalized, fully qualified path under the root.</returns>
    internal static string ResolveUnder(string root, string untrustedRelative, PathRules rules, bool checkReserved, bool native = false)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(untrustedRelative);

        // Only a relative path can be placed under a root
        var relative = PathSyntax.Parse(untrustedRelative, rules);
        if (relative.Form != PathForm.Relative)
        {
            var fault = PathNormalizer.FaultOf(relative.Form);
            throw new PathException(fault == PathFault.None ? PathFault.Rooted : fault, untrustedRelative);
        }

        // Every name must be valid; '.' and '..' are decided by the escape check below
        if (native && !rules.IsWindows)
        {
            // Linux and macOS accept every name that is not empty or NUL, which the parse above already refused
        }
        else
        {
            // Under the native Windows rules a colon is an alternate data stream, the fault the scope reports for it
            if (native && (relative.Hazards & PathHazards.AlternateStream) != 0)
            {
                throw new PathException(PathFault.AlternateStream, untrustedRelative);
            }

            foreach (var segment in relative.Segments)
            {
                if (segment is not ("." or "..") && !PortableName.IsValid(segment, checkReserved, out var fault))
                {
                    throw new PathException(fault, untrustedRelative);
                }
            }
        }

        // The collapsed relative path must not rise above the root
        var collapsed = PathNormalizer.CollapseSegments(relative.Segments, rooted: false);
        if (collapsed.Count > 0 && collapsed[0] == "..")
        {
            throw new PathException(PathFault.Escapes, untrustedRelative);
        }

        // Place the relative segments under the normalized root
        var parsedRoot = PathSyntax.Parse(root, rules);
        PathNormalizer.ThrowIfUnresolvable(parsedRoot);
        if (!parsedRoot.IsFullyQualified)
        {
            throw new PathException(PathFault.Unsupported, root, "pass a fully qualified root folder");
        }

        var segments = PathNormalizer.CollapseSegments(parsedRoot.Segments, rooted: true);
        segments.AddRange(collapsed);
        return PathNormalizer.Compose(parsedRoot.Root, segments, rules);
    }

    /// <summary>
    ///     Returns the on-disk spelling of a path through explicit primitives (see <see cref="GetOnDiskCase(string)"/>).
    /// </summary>
    /// <param name="path">A fully qualified path. Must not be null.</param>
    /// <param name="primitives">The primitives that open and list folders.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The path in its on-disk spelling.</returns>
    internal static string GetOnDiskCase(string path, IFileSystemPrimitives primitives, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(primitives);

        // Only a fully qualified path names one entry on disk
        var parsed = PathSyntax.Parse(path, rules);
        PathNormalizer.ThrowIfUnresolvable(parsed);
        if (!parsed.IsFullyQualified)
        {
            throw new PathException(PathFault.Unsupported, path, "pass a fully qualified path");
        }

        // Choose each segment's spelling from the listing of the folder found so far
        var spelled = new List<string>();
        foreach (var segment in PathNormalizer.CollapseSegments(parsed.Segments, rooted: true))
        {
            var folderPath = PathNormalizer.Compose(parsed.Root, spelled, rules);
            spelled.Add(ChooseSpelling(path, folderPath, segment, primitives));
        }

        return PathNormalizer.Compose(parsed.Root, spelled, rules);
    }

    /// <summary>
    ///     Converts a path to forward slashes under explicit rules.
    /// </summary>
    /// <param name="path">The path. Must not be null.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The path with forward slashes under the Windows rules, else unchanged.</returns>
    internal static string ToForwardSlashes(string path, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(path);
        return rules.IsWindows ? path.Replace('\\', '/') : path;
    }

    /// <summary>
    ///     Chooses the on-disk spelling of one segment from the listing of its folder.
    /// </summary>
    /// <param name="input">The whole path as written, for error reporting.</param>
    /// <param name="folderPath">The folder to list, in on-disk spelling.</param>
    /// <param name="segment">The segment as written.</param>
    /// <param name="primitives">The primitives that open and list folders.</param>
    /// <returns>The on-disk spelling of the segment.</returns>
    /// <exception cref="FileNotFoundException">Thrown when the segment matches no entry or the folder cannot be listed.</exception>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.Ambiguous"/> when the segment matches several entries.</exception>
    private static string ChooseSpelling(string input, string folderPath, string segment, IFileSystemPrimitives primitives)
    {
        IReadOnlyList<DirectoryEntry> entries;
        try
        {
            using var folder = primitives.OpenRoot(folderPath);
            entries = primitives.ListNames(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw NotFound(input, ex);
        }

        // An exact match wins; otherwise exactly one match ignoring case is required
        if (entries.Any(e => string.Equals(e.Name, segment, StringComparison.Ordinal)))
        {
            return segment;
        }

        var prepared = PathIdentity.Prepare(segment, IdentityRule.IgnoreCaseNormalized);
        var matches = entries
            .Where(e => string.Equals(
                PathIdentity.Prepare(e.Name, IdentityRule.IgnoreCaseNormalized),
                prepared,
                StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count switch
        {
            1 => matches[0].Name,
            0 => throw NotFound(input, null),
            _ => throw new PathException(PathFault.Ambiguous, input),
        };
    }

    /// <summary>
    ///     Creates the exception for a missing entry, with the catalog message.
    /// </summary>
    /// <param name="input">The whole path as written.</param>
    /// <param name="innerException">The operating-system error, or <see langword="null"/>.</param>
    /// <returns>The exception to throw.</returns>
    private static FileNotFoundException NotFound(string input, Exception? innerException) =>
        new(PathDecision.Refuse(PathFault.NotFound, input).Message, input, innerException);
}

/// <summary>
///     A resolved path: a root in ordinary form and its collapsed segments.
/// </summary>
/// <param name="Root">The root, such as 'C:\', '\\server\share\', or '/'.</param>
/// <param name="Segments">The collapsed segments below the root.</param>
/// <param name="Rules">The lexical rules the path was resolved with.</param>
internal sealed record ResolvedPath(string Root, IReadOnlyList<string> Segments, PathRules Rules)
{
    /// <summary>
    ///     Gets the normalized path text.
    /// </summary>
    public string Text => PathNormalizer.Compose(Root, Segments, Rules);
}
