using System.Collections.Concurrent;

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
///     <para>
///         <see cref="Write"/>, <see cref="WriteText"/>, and <see cref="CreateFolder"/> create fixtures and return the
///         full path. <see cref="PathOf"/> resolves names by the portable rules; <see cref="NativePathOf"/>, which the
///         helpers use, resolves them by the platform's own rules.
///     </para>
///     <para>
///         <see cref="TryCreateLink(LinkKind, string, string, out string, out string)"/> creates hard links, junctions,
///         and symbolic links inside the folder for tests of link handling, with operating-system calls and no process;
///         <see cref="CanCreateLink"/> tells whether the machine can create a kind, and <see cref="IsLinkRequired(LinkKind)"/>
///         tells a test run whether to fail instead of skip when it cannot.
///     </para>
/// </remarks>
public sealed class ScratchDirectory : IDisposable
{
    /// <summary>The environment variable that keeps scratch folders on disposal when it is set to <c>1</c>.</summary>
    internal const string KeepVariable = "DEMA_KEEP_TEMP";

    /// <summary>The environment variable that makes a missing kind of link a failure instead of a skip when it is <c>1</c>.</summary>
    internal const string RequireLinksVariable = "FILESCOPE_REQUIRE_LINKS";

    /// <summary>The remembered probe answers, per kind of link, for the process.</summary>
    private static readonly ConcurrentDictionary<LinkKind, (bool Created, string Reason)> ProbeCache = new();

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
    ///     Resolves a relative path below the scratch folder under the platform's own naming rules, refusing a path that
    ///     would leave it.
    /// </summary>
    /// <remarks>
    ///     <see cref="PathOf"/> applies the portable rules, which refuse on every system the names Windows refuses, so a
    ///     name such as <c>a.pdf:2</c> is refused even on Linux and macOS. This method applies the rules of the system the
    ///     process runs on, the same rules <see cref="Scope.WriteFile"/> applies: on Linux and macOS every name that is not
    ///     empty or NUL is accepted (<c>a.pdf:2</c>, <c>a*b</c>, <c>a?</c>); on Windows a colon (an alternate data stream,
    ///     <see cref="PathFault.AlternateStream"/>), a trailing dot or space, a reserved device name, and the other names
    ///     Windows forbids are refused. The rooted and escaping refusals are those of <see cref="PathOf"/>.
    /// </remarks>
    /// <param name="relativePath">The path below the folder, with <c>/</c> or the native separator. Must not be null.</param>
    /// <returns>The fully qualified path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> is null.</exception>
    /// <exception cref="PathException">Thrown when the path is rooted, escapes the folder, or has a name the platform refuses.</exception>
    public string NativePathOf(string relativePath) => FsPath.ResolveUnderNative(Path, relativePath);

    /// <summary>
    ///     Writes a file below the scratch folder atomically, creating its missing folders, and returns its full path.
    /// </summary>
    /// <remarks>
    ///     The path is resolved first with <see cref="NativePathOf"/>, so a path that escapes the folder, is rooted, or has
    ///     a name the platform refuses throws before anything is written; the file is then written with
    ///     <see cref="Scope.WriteFile"/>, replacing an existing file.
    /// </remarks>
    /// <param name="relativePath">The file below the folder. Must not be null.</param>
    /// <param name="content">The complete content.</param>
    /// <returns>The fully qualified path of the file.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> is null.</exception>
    /// <exception cref="PathException">Thrown when the path is rooted, escapes the folder, or has a name the platform refuses.</exception>
    /// <exception cref="PathAccessException">Thrown when the scope refuses the write, for example a folder at the name.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    public string Write(string relativePath, ReadOnlySpan<byte> content)
    {
        var full = NativePathOf(relativePath);
        Scope.WriteFile(full, content);
        return full;
    }

    /// <summary>
    ///     Writes a text file below the scratch folder atomically as UTF-8 without a byte-order mark, creating its missing
    ///     folders, and returns its full path.
    /// </summary>
    /// <remarks>
    ///     The path is resolved first with <see cref="NativePathOf"/>; the file is written with
    ///     <see cref="Scope.WriteAllText"/>, replacing an existing file.
    /// </remarks>
    /// <param name="relativePath">The file below the folder. Must not be null.</param>
    /// <param name="text">The text. Must not be null.</param>
    /// <returns>The fully qualified path of the file.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> or <paramref name="text"/> is null.</exception>
    /// <exception cref="PathException">Thrown when the path is rooted, escapes the folder, or has a name the platform refuses.</exception>
    /// <exception cref="PathAccessException">Thrown when the scope refuses the write, for example a folder at the name.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    public string WriteText(string relativePath, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var full = NativePathOf(relativePath);
        Scope.WriteAllText(full, text);
        return full;
    }

    /// <summary>
    ///     Creates a folder below the scratch folder with its missing parents and returns its full path.
    /// </summary>
    /// <remarks>
    ///     The path is resolved first with <see cref="NativePathOf"/>. Creating a folder that already exists succeeds.
    /// </remarks>
    /// <param name="relativePath">The folder below the folder. Must not be null.</param>
    /// <returns>The fully qualified path of the folder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> is null.</exception>
    /// <exception cref="PathException">Thrown when the path is rooted, escapes the folder, or has a name the platform refuses.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the creation.</exception>
    /// <exception cref="IOException">Thrown when a file occupies the name, and for other operating-system errors.</exception>
    public string CreateFolder(string relativePath)
    {
        var full = NativePathOf(relativePath);
        Directory.CreateDirectory(full);
        return full;
    }

    /// <summary>
    ///     Tells whether this machine can create a kind of link in this scratch folder, and why not when it cannot.
    /// </summary>
    /// <remarks>
    ///     The answer comes from a real attempt: a private folder below the scratch folder receives a target and a link of
    ///     the kind, and is removed again whatever the outcome. A kind the system never offers (a junction off Windows) is
    ///     answered without an attempt. The answer for each kind is remembered for the rest of the process, on the
    ///     assumption that all scratch folders are below the system temporary folder on one volume;
    ///     <see cref="TryCreateLink(LinkKind, string, string, out string, out string)"/> always attempts the creation
    ///     and reports the real reason. A test that needs a link calls this first and skips, or fails when
    ///     <see cref="IsLinkRequired(LinkKind)"/> says the machine must provide it.
    /// </remarks>
    /// <param name="kind">The kind of link.</param>
    /// <param name="reason">Why the kind cannot be created; empty when it can.</param>
    /// <returns>True when the kind can be created.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind"/> is not a defined value.</exception>
    public bool CanCreateLink(LinkKind kind, out string reason)
    {
        ValidateKind(kind);
        if (!LinkCreator.IsSupported(kind, out reason))
        {
            return false;
        }

        if (ProbeCache.TryGetValue(kind, out var cached))
        {
            reason = cached.Reason;
            return cached.Created;
        }

        var result = Probe(kind);
        ProbeCache[kind] = result;
        reason = result.Reason;
        return result.Created;
    }

    /// <summary>
    ///     Creates a link below the scratch folder, reporting a refusal as a reason instead of an exception.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Both paths are resolved with <see cref="PathOf"/>, so a rooted path or a path that leaves the folder throws
    ///         before anything is created. The folders that hold the link are created. The link name must not exist, a
    ///         dangling link included. A hard link needs an existing file as its target; a junction and a symbolic link
    ///         may point to a target that does not exist. A symbolic link stores the absolute path of its target.
    ///     </para>
    ///     <para>
    ///         As a guard against a mistaken fixture, the call refuses when a folder between the scratch folder and the
    ///         link, or between the scratch folder and the target, is itself a link (for every kind, a symbolic link
    ///         included), because the link would then leave the scratch folder. The guard is not a security boundary; the
    ///         scratch folder belongs to the test, and the tree can change between the check and the creation.
    ///     </para>
    ///     <para>
    ///         No process is started: the link is created with operating-system calls. A symbolic link on Windows needs
    ///         Developer Mode or an administrator; the reason says so when it is missing.
    ///     </para>
    /// </remarks>
    /// <param name="kind">The kind of link.</param>
    /// <param name="linkRelative">The link below the folder. Must not be null.</param>
    /// <param name="targetRelative">The target below the folder. Must not be null.</param>
    /// <param name="fullLinkPath">The full path of the link when it was created; empty otherwise.</param>
    /// <param name="reason">Why the link was not created; empty when it was.</param>
    /// <returns>True when the link was created; false when it was not, and no link is left (folders made to hold it may remain).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="linkRelative"/> or <paramref name="targetRelative"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind"/> is not a defined value.</exception>
    /// <exception cref="PathException">Thrown when a path is rooted or escapes the folder.</exception>
    public bool TryCreateLink(LinkKind kind, string linkRelative, string targetRelative, out string fullLinkPath, out string reason) =>
        TryCreateLink(kind, linkRelative, targetRelative, relativeTarget: false, out fullLinkPath, out reason);

    /// <summary>
    ///     Creates a link below the scratch folder, choosing how a symbolic link stores its target, and reports a refusal
    ///     as a reason instead of an exception.
    /// </summary>
    /// <remarks>
    ///     This is
    ///     <see cref="TryCreateLink(LinkKind, string, string, out string, out string)"/>
    ///     with the choice of the stored target. <paramref name="relativeTarget"/> applies to a symbolic link only: false
    ///     stores the absolute path of the target, true stores the path relative to the folder that holds the link, so
    ///     the tree keeps working when it is moved. It is ignored for a hard link, which has no stored target, and for a
    ///     junction, which always stores an absolute target.
    /// </remarks>
    /// <param name="kind">The kind of link.</param>
    /// <param name="linkRelative">The link below the folder. Must not be null.</param>
    /// <param name="targetRelative">The target below the folder. Must not be null.</param>
    /// <param name="relativeTarget">True for a symbolic link to store its target relative to the link's folder.</param>
    /// <param name="fullLinkPath">The full path of the link when it was created; empty otherwise.</param>
    /// <param name="reason">Why the link was not created; empty when it was.</param>
    /// <returns>True when the link was created; false when it was not, and no link is left (folders made to hold it may remain).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="linkRelative"/> or <paramref name="targetRelative"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind"/> is not a defined value.</exception>
    /// <exception cref="PathException">Thrown when a path is rooted or escapes the folder.</exception>
    public bool TryCreateLink(
        LinkKind kind,
        string linkRelative,
        string targetRelative,
        bool relativeTarget,
        out string fullLinkPath,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(linkRelative);
        ArgumentNullException.ThrowIfNull(targetRelative);
        ValidateKind(kind);
        var link = PathOf(linkRelative);
        var target = PathOf(targetRelative);
        fullLinkPath = string.Empty;

        if (!LinkCreator.IsSupported(kind, out reason))
        {
            return false;
        }

        var ancestor = LinkCreator.FindLinkAncestor(Path, link) ?? LinkCreator.FindLinkAncestor(Path, target);

        if (ancestor is not null)
        {
            reason = $"The folder '{ancestor}' on the path is a link; a link would leave the scratch folder.";
            return false;
        }

        if (LinkCreator.EntryExists(link))
        {
            reason = $"'{link}' already exists.";
            return false;
        }

        if (kind == LinkKind.HardLink && !File.Exists(target))
        {
            reason = $"A hard link needs an existing file, and '{target}' is not one.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(link)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reason = ex.Message;
            return false;
        }

        if (!LinkCreator.TryCreate(kind, link, target, relativeTarget, out reason))
        {
            return false;
        }

        fullLinkPath = link;
        return true;
    }

    /// <summary>
    ///     Tells whether a test run must provide a kind of link instead of skipping the tests that need it.
    /// </summary>
    /// <remarks>
    ///     The answer is true when the environment variable <c>FILESCOPE_REQUIRE_LINKS</c> is <c>1</c> and this
    ///     operating system can ever create the kind: a junction is never required off Windows. The variable is read on
    ///     every call. Set it in the continuous-integration step that runs the tests, so a test that cannot create a link
    ///     there fails and a developer machine without the privilege skips it. <see cref="RequireLink(LinkKind)"/> applies
    ///     this rule in one call.
    /// </remarks>
    /// <param name="kind">The kind of link.</param>
    /// <returns>True when a missing kind of link is a failure.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind"/> is not a defined value.</exception>
    public static bool IsLinkRequired(LinkKind kind)
    {
        ValidateKind(kind);
        return IsLinkRequired(kind, Environment.GetEnvironmentVariable(RequireLinksVariable));
    }

    /// <summary>
    ///     Decides whether a kind of link is required from the value of the variable.
    /// </summary>
    /// <param name="kind">The kind of link.</param>
    /// <param name="variableValue">The value of <see cref="RequireLinksVariable"/>, or <see langword="null"/> when unset.</param>
    /// <returns>True when the value is <c>1</c> and this operating system can create the kind.</returns>
    internal static bool IsLinkRequired(LinkKind kind, string? variableValue) =>
        variableValue == "1" && LinkCreator.IsSupported(kind, out _);

    /// <summary>
    ///     Requires a kind of link for a test: returns when this machine can create it, and otherwise fails or reports
    ///     the kind as unavailable, depending on whether the run requires it.
    /// </summary>
    /// <remarks>
    ///     This is the whole skip-locally, fail-in-CI gate in one call, without a dependency on a test framework. A
    ///     test calls it before it needs the link. When the kind can be created it returns, whatever the variable says.
    ///     When the kind cannot be created and
    ///     <see cref="IsLinkRequired(LinkKind)"/> is true (<c>FILESCOPE_REQUIRE_LINKS=1</c>), it throws an
    ///     <see cref="InvalidOperationException"/>, which every test framework reports as a failure. When the kind cannot
    ///     be created and is not required, it throws <see cref="LinkUnavailableException"/>, which a one-line adapter
    ///     maps to the framework's skip: <c>try { scratch.RequireLink(kind); } catch (LinkUnavailableException ex) { Assert.Skip(ex.Message); }</c>.
    /// </remarks>
    /// <param name="kind">The kind of link.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind"/> is not a defined value.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the kind cannot be created and the run requires it.</exception>
    /// <exception cref="LinkUnavailableException">Thrown when the kind cannot be created and the run does not require it.</exception>
    public void RequireLink(LinkKind kind)
    {
        var available = CanCreateLink(kind, out var reason);
        RequireLink(kind, available, reason, Environment.GetEnvironmentVariable(RequireLinksVariable));
    }

    /// <summary>
    ///     Decides the outcome of <see cref="RequireLink(LinkKind)"/> from the probe answer and the value of the variable.
    /// </summary>
    /// <param name="kind">The kind of link.</param>
    /// <param name="available">True when the kind can be created.</param>
    /// <param name="reason">Why the kind cannot be created.</param>
    /// <param name="variableValue">The value of <see cref="RequireLinksVariable"/>, or <see langword="null"/> when unset.</param>
    /// <exception cref="InvalidOperationException">Thrown when the kind is unavailable and required.</exception>
    /// <exception cref="LinkUnavailableException">Thrown when the kind is unavailable and not required.</exception>
    internal static void RequireLink(LinkKind kind, bool available, string reason, string? variableValue)
    {
        // A usable kind needs no further decision
        if (available)
        {
            return;
        }

        // CI promises the capability, so a missing one is a defect that must fail the test
        if (IsLinkRequired(kind, variableValue))
        {
            throw new InvalidOperationException(
                $"A required kind of link ({kind}) cannot be created ({RequireLinksVariable} is 1): {reason}");
        }

        // Otherwise the machine simply lacks the capability; the adapter turns this into a skip
        throw new LinkUnavailableException(kind, reason);
    }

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

    /// <summary>
    ///     Refuses a value that is not a defined kind of link.
    /// </summary>
    /// <param name="kind">The kind.</param>
    private static void ValidateKind(LinkKind kind)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "The kind of link is not defined.");
        }
    }

    /// <summary>
    ///     Probes a kind of link by creating one in a private folder below the scratch folder, and removes the folder.
    /// </summary>
    /// <param name="kind">The kind, supported by this system.</param>
    /// <returns>Whether the link was created and, when not, why.</returns>
    private (bool Created, string Reason) Probe(LinkKind kind)
    {
        var name = ".fs-link-probe-" + Guid.NewGuid().ToString("N");
        var folder = System.IO.Path.Join(Path, name);
        try
        {
            Directory.CreateDirectory(folder);
            var target = System.IO.Path.Join(folder, "target");
            if (kind is LinkKind.HardLink or LinkKind.SymbolicLinkFile)
            {
                File.WriteAllText(target, "probe");
            }
            else
            {
                Directory.CreateDirectory(target);
            }

            var link = System.IO.Path.Join(folder, "link");
            if (!LinkCreator.TryCreate(kind, link, target, relativeTarget: false, out var reason))
            {
                return (false, reason);
            }

            return LinkCreator.EntryExists(link)
                ? (true, string.Empty)
                : (false, "The link was reported as created but does not exist.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, ex.Message);
        }
        finally
        {
            try
            {
                _ = Scope.TryDeleteTree(name, out _);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PathException or PathAccessException)
            {
                // The probe folder is private and empty of anything but the probe; a failed removal is not an answer
            }
        }
    }
}
