namespace DemaConsulting.FileScope;

/// <summary>
///     Normalizes parsed paths lexically: one separator, no '.' segments, and '..' collapsed, without touching the
///     file system or the process working directory.
/// </summary>
/// <remarks>
///     Glob matching, containment checks, and path-list deduplication all need one lexical form that exists for
///     paths that do not exist yet. Normalization keeps every '..' that would rise above the start of a relative path,
///     so that escapes stay visible to containment checks, and never trims trailing dots or spaces, so that the name
///     the caller wrote is the name that is checked (unlike <c>Path.GetFullPath</c>). Stateless and thread-safe.
/// </remarks>
internal static class PathNormalizer
{
    /// <summary>
    ///     Normalizes a parsed path.
    /// </summary>
    /// <remarks>
    ///     Extended-length paths are returned in their ordinary form, so '\\?\C:\root\..\outside' becomes
    ///     'C:\outside'. A relative path that collapses to nothing becomes '.'.
    /// </remarks>
    /// <param name="path">The parsed path.</param>
    /// <returns>The normalized path text.</returns>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.DeviceNamespace"/>, <see cref="PathFault.DriveRelative"/>, or
    ///     <see cref="PathFault.RootRelative"/> for forms that have no lexical normal form.
    /// </exception>
    public static string Normalize(ParsedPath path)
    {
        ThrowIfUnresolvable(path);
        return Compose(path.Root, CollapseSegments(path.Segments, rooted: path.IsFullyQualified), path.Rules);
    }

    /// <summary>
    ///     Collapses '.' and '..' segments.
    /// </summary>
    /// <param name="segments">The segments as written.</param>
    /// <param name="rooted">
    ///     True when the segments follow a root: a '..' at the root is dropped. False for a relative path: a leading
    ///     '..' is kept so escapes stay visible.
    /// </param>
    /// <returns>The collapsed segments.</returns>
    public static List<string> CollapseSegments(IEnumerable<string> segments, bool rooted)
    {
        var result = new List<string>();
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment != "..")
            {
                result.Add(segment);
            }
            else if (result.Count > 0 && result[^1] != "..")
            {
                // A '..' removes the previous real segment
                result.RemoveAt(result.Count - 1);
            }
            else if (!rooted)
            {
                // A '..' above the start of a relative path is kept for containment checks
                result.Add(segment);
            }
        }

        return result;
    }

    /// <summary>
    ///     Builds path text from a root and collapsed segments with the separator of the rules.
    /// </summary>
    /// <param name="root">The root in ordinary form, or empty for a relative path.</param>
    /// <param name="segments">The collapsed segments.</param>
    /// <param name="rules">The rules that define the separator.</param>
    /// <returns>The path text; '.' for an empty relative path.</returns>
    public static string Compose(string root, IReadOnlyList<string> segments, PathRules rules)
    {
        var separator = rules.Separator;
        var body = string.Join(separator, segments);
        if (root.Length == 0)
        {
            return body.Length == 0 ? "." : body;
        }

        var normalizedRoot = rules.IsWindows ? root.Replace('/', '\\') : root;
        return normalizedRoot + body;
    }

    /// <summary>
    ///     Refuses the forms that have no lexical normal form.
    /// </summary>
    /// <param name="path">The parsed path.</param>
    /// <exception cref="PathException">Thrown for device-namespace, drive-relative, and root-relative paths.</exception>
    public static void ThrowIfUnresolvable(ParsedPath path)
    {
        var fault = FaultOf(path.Form);
        if (fault != PathFault.None)
        {
            throw new PathException(fault, path.Text);
        }
    }

    /// <summary>
    ///     Returns the fault that refuses a form wherever a resolvable path is required.
    /// </summary>
    /// <param name="form">The form.</param>
    /// <returns>The fault, or <see cref="PathFault.None"/> for relative and rooted forms.</returns>
    public static PathFault FaultOf(PathForm form) => form switch
    {
        PathForm.DeviceNamespace => PathFault.DeviceNamespace,
        PathForm.DriveRelative => PathFault.DriveRelative,
        PathForm.RootRelative => PathFault.RootRelative,
        _ => PathFault.None,
    };
}
