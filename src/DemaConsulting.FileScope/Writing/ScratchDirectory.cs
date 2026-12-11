namespace DemaConsulting.FileScope;

/// <summary>
///     A unique folder under the system temporary folder that is deleted, without following links, when it is disposed.
/// </summary>
/// <remarks>
///     <para>
///         The folder is created by <see cref="Directory.CreateTempSubdirectory(string?)"/>, so its name is unique, it is
///         never in the working directory, and on Linux and macOS it is readable only by its owner. Disposal removes the
///         folder with <see cref="Scope.DeleteTree"/>, so a symbolic link or junction inside it is removed as the link and
///         its target is left alone, and it never throws, so a cleanup problem cannot hide the failure of the code that
///         used the folder; call <see cref="Delete"/> to learn whether the folder was removed. Setting the environment
///         variable <c>DEMA_KEEP_TEMP</c> to <c>1</c> keeps the folder on disposal, for inspecting what a failed run left.
///     </para>
///     <para>
///         The class does not change the working directory. It is safe to use from several threads; instances are
///         independent.
///     </para>
/// </remarks>
public sealed class ScratchDirectory : IDisposable
{
    /// <summary>The environment variable that keeps scratch folders on disposal when it is set to <c>1</c>.</summary>
    internal const string KeepVariable = "DEMA_KEEP_TEMP";

    /// <summary>True once the folder was removed or disposal has run.</summary>
    private volatile bool _done;

    /// <summary>Guards the lazily created scope.</summary>
    private readonly object _gate = new();

    /// <summary>The lazily created scope over the folder.</summary>
    private Scope? _scope;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScratchDirectory"/> class for an existing folder.
    /// </summary>
    /// <param name="path">The fully qualified path of the new folder.</param>
    private ScratchDirectory(string path)
    {
        Path = path;
    }

    /// <summary>
    ///     Gets the fully qualified path of the folder.
    /// </summary>
    public string Path { get; }

    /// <summary>
    ///     Gets a trusted scope whose base folder is the scratch folder, so a tool or a test writes, reads, and lists the
    ///     workspace with the scope's operations and relative paths.
    /// </summary>
    /// <remarks>
    ///     The scope is created on first use and belongs to this object: do not dispose it. It follows links (a trusted
    ///     scope); create a contained scope over <see cref="Path"/> with <see cref="Scope.Contained"/> to confine code
    ///     under test to the workspace.
    /// </remarks>
    public Scope Scope
    {
        get
        {
            lock (_gate)
            {
                return _scope ??= Scope.Trusted(Path);
            }
        }
    }

    /// <summary>
    ///     Resolves a relative path below the scratch folder, refusing a path that would leave it.
    /// </summary>
    /// <param name="relativePath">The path below the folder, with <c>/</c> or the native separator. Must not be null.</param>
    /// <returns>The fully qualified path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> is null.</exception>
    /// <exception cref="PathException">Thrown when the path is rooted or escapes the folder.</exception>
    public string PathOf(string relativePath) => FsPath.ResolveUnder(Path, relativePath);

    /// <summary>
    ///     Creates a new unique folder under the system temporary folder.
    /// </summary>
    /// <param name="prefix">
    ///     A prefix for the folder name that makes it recognizable, or <see langword="null"/> for none. It must be a name,
    ///     not a path.
    /// </param>
    /// <returns>The scratch folder; dispose it to delete the folder.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="prefix"/> contains a directory separator.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the system temporary folder cannot be written.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    public static ScratchDirectory Create(string? prefix = null)
    {
        if (prefix is not null && prefix.AsSpan().IndexOfAny('/', '\\') >= 0)
        {
            throw new ArgumentException("The prefix must be a name, not a path.", nameof(prefix));
        }

        return new ScratchDirectory(Directory.CreateTempSubdirectory(prefix).FullName);
    }

    /// <summary>
    ///     Deletes the folder and everything in it without following links, and reports a failure.
    /// </summary>
    /// <remarks>
    ///     Deleting a folder that is already gone succeeds. Unlike <see cref="Dispose"/> this ignores
    ///     <c>DEMA_KEEP_TEMP</c>, because it is an explicit request.
    /// </remarks>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a deletion.</exception>
    /// <exception cref="IOException">Thrown when an entry cannot be removed, for example while another process holds it.</exception>
    /// <exception cref="PathException">Thrown when the tree changes while it is deleted.</exception>
    public void Delete()
    {
        var parent = System.IO.Path.GetDirectoryName(Path)!;
        var name = System.IO.Path.GetFileName(Path);
        lock (_gate)
        {
            _scope?.Dispose();
            _scope = null;
        }

        using var scope = Scope.Trusted(parent);
        if (!scope.TryDeleteTree(name, out var decision) && decision.Fault != PathFault.NotFound)
        {
            throw decision.ToException();
        }

        _done = true;
    }

    /// <summary>
    ///     Deletes the folder as <see cref="Delete"/> does, unless <c>DEMA_KEEP_TEMP</c> is <c>1</c>, and never throws.
    /// </summary>
    public void Dispose()
    {
        if (_done)
        {
            return;
        }

        _done = true;
        if (Environment.GetEnvironmentVariable(KeepVariable) == "1")
        {
            return;
        }

        try
        {
            Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PathException or PathAccessException or FileNotFoundException)
        {
            // Cleanup is best effort: a leftover temporary folder must not hide the failure of the code that used it
        }
    }
}
