using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     A scope of file-system access: a base folder, a link mode, and, in the contained modes, the allowed roots, through
///     which a tool or an agent host reads, lists, queries, writes, creates, and deletes files.
/// </summary>
/// <remarks>
///     <para>
///         Every operation resolves the caller's path against <see cref="BaseDirectory"/> (never the process working
///         directory), makes the lexical decision, and then works through the handle-based policy walk: in the within
///         and block modes it starts from a root handle held since the scope was created, opens one name at a time
///         relative to the folder already held without following links, and decides on the opened handle, so a link
///         created or swapped concurrently cannot redirect a read, a listing, a write, or a deletion outside the roots.
///         Changes are made relative to the verified folder handle: an output is written to a temporary file and renamed
///         over its name in one step, so the file is never written in place; a symbolic link or junction at the
///         destination follows the link mode (see <see cref="WriteFile"/>), and a hard-linked destination is refused in
///         the contained modes unless <see cref="ScopeOptions.AllowHardLinks"/> is set, and then only its name is replaced.
///     </para>
///     <para>
///         Each refusal is reported with a <see cref="PathFault"/>: the throwing forms raise <see cref="PathException"/>
///         (input faults), <see cref="PathAccessException"/> (access refusals), or <see cref="FileNotFoundException"/>
///         (a missing entry), and the <c>Try</c> forms return the same fault and message as a <see cref="PathDecision"/>,
///         except for a reduced operation that a throwing form refuses because its result cannot report it (below).
///         A <see cref="PathFault.LinkRefused"/> refusal names the refused symbolic link or junction as the caller wrote
///         it, in its message and in <see cref="PathDecision.LinkPath"/> (and <see cref="PathAccessException.LinkPath"/>),
///         where it is a component of the written path; it never reveals a link's target.
///         Operating-system errors that are not decisions (a sharing violation, a full disk, a denial by the operating
///         system) are thrown by both forms with their usual .NET types.
///     </para>
///     <para>
///         A root is a folder or a single regular file. A file root behaves exactly like a folder root that contains
///         only that file, under every setting (link mode, <see cref="ScopeOptions.AllowHardLinks"/>, reduced
///         guarantees): a sibling, a name that only starts with its name, its folder, and a path below it are outside the
///         roots, and the folder that holds it cannot be listed or globbed through it. A file root grants the file it was
///         created with, found by its file identity, never whatever has its name: a different file that has the name
///         later (the file replaced by another, or another file whose name differs only by case on a file system that tells
///         them apart) is outside the roots. A file root is read-only: every
///         write, creation, and deletion through it is refused with <see cref="PathFault.Denied"/>, <see cref="Check"/>
///         included.
///     </para>
///     <para>
///         A contained scope fails closed when it is created: on a platform without race-safe operations, or with a root
///         that is not on a known local file system, it is refused unless <see cref="ScopeOptions.AcceptReducedGuarantees"/>
///         is set. With that opt-in, no operation runs with reduced guarantees without a report. A scope that reports no
///         race safety (<see cref="HasRaceSafety"/> false) reports it for every operation. In a scope that reports race
///         safety, a file system mounted inside a local root is met only during an operation, so the operation reports it:
///         every <c>Try</c> form in its decision (<see cref="PathDecision.ReducedGuarantees"/>), and
///         <see cref="OpenRead"/>, <see cref="List"/>, <see cref="GetInfo"/>, and <see cref="Glob"/> in their result objects. The forms
///         whose result cannot carry the report (<see cref="ReadAllBytes"/>, <see cref="ReadAllText"/>,
///         <see cref="Exists"/>, <see cref="WriteFile"/>, <see cref="WriteAllText"/>, <see cref="CreateNew"/>,
///         <see cref="Delete"/>, <see cref="DeleteEmptyFolder"/>, <see cref="DeleteIf"/>, and
///         <see cref="DeleteStaleTemporaries"/>) refuse such an operation with <see cref="PathFault.NetworkRefused"/> instead, before
///         any change, and their message names the <c>Try</c> form.
///     </para>
///     <para>
///         A scope is immutable after creation and safe to use from several threads; <see cref="Dispose"/> closes the
///         held root handles and must not run concurrently with an operation.
///     </para>
/// </remarks>
public sealed class Scope : IDisposable, IResourceResolver
{
    /// <summary>The held roots, base folder, link mode, and primitives.</summary>
    private readonly RootSet _roots;

    /// <summary>The decision unit.</summary>
    private readonly AccessEvaluator _evaluator;

    /// <summary>The handle-based resolution walk.</summary>
    private readonly PathWalker _walker;

    /// <summary>The unit that performs changes relative to verified folders.</summary>
    private readonly OutputWriter _writer;

    /// <summary>The unit that deletes folder trees relative to verified folders.</summary>
    private readonly TreeDeleter _deleter;

    /// <summary>True once <see cref="Dispose"/> has run.</summary>
    private volatile bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Scope"/> class.
    /// </summary>
    /// <param name="roots">The open root set, owned by the scope.</param>
    /// <param name="evaluator">The decision unit over the root set.</param>
    /// <param name="walker">The walk over the root set.</param>
    /// <param name="durability">What an atomic write promises after a power loss.</param>
    private Scope(RootSet roots, AccessEvaluator evaluator, PathWalker walker, Durability durability)
    {
        _roots = roots;
        _evaluator = evaluator;
        _walker = walker;
        var parents = new ParentWalker(walker, durability);
        _writer = new OutputWriter(parents);
        _deleter = new TreeDeleter(parents);
        Roots = roots.Roots.Select(root => root.AllowedPath).ToList().AsReadOnly();
    }

    /// <summary>
    ///     Gets the normalized, fully qualified folder that relative paths are resolved against.
    /// </summary>
    public string BaseDirectory => _roots.BaseDirectory;

    /// <summary>
    ///     Gets how the scope treats symbolic links and junctions.
    /// </summary>
    public LinkMode LinkMode => _roots.Mode;

    /// <summary>
    ///     Gets what the scope's atomic writes promise after a power loss or an operating-system crash, as given by
    ///     <see cref="ScopeOptions.Durability"/>.
    /// </summary>
    public Durability Durability => _writer.Parents.Durability;

    /// <summary>
    ///     Gets a value indicating whether the scope enforces roots (the within and block modes).
    /// </summary>
    public bool IsContained => _roots.IsContained;

    /// <summary>
    ///     Gets a value indicating whether the scope allows only reading.
    /// </summary>
    public bool IsReadOnly => _evaluator.ReadOnly;

    /// <summary>
    ///     Gets a value indicating whether the platform provides every race-safe operation and every root is on a known
    ///     local file system, as determined when the scope was created.
    /// </summary>
    /// <remarks>
    ///     False only for a contained scope created with <see cref="ScopeOptions.AcceptReducedGuarantees"/> on the
    ///     name-based fallback or with a root that is not local; then this report covers every operation. A file system
    ///     mounted inside a local root later is not reflected here: each operation that crosses one reports
    ///     <see cref="PathDecision.ReducedGuarantees"/> in its decision or result object, and the forms whose result
    ///     cannot carry it refuse it with <see cref="PathFault.NetworkRefused"/>.
    /// </remarks>
    public bool HasRaceSafety => _roots.HasRaceSafety;

    /// <summary>
    ///     Gets the real paths of the roots captured when the scope was created (the real path of the file's folder plus
    ///     the file's name for a file root); empty in the follow mode.
    /// </summary>
    public IReadOnlyList<string> Roots { get; }

    /// <summary>
    ///     Gets the root set of the scope, for tests that check held handles.
    /// </summary>
    internal RootSet RootSet => _roots;

    /// <summary>
    ///     Gets a value indicating whether a form whose result cannot carry the reduced flag must refuse an operation
    ///     that ran with reduced guarantees.
    /// </summary>
    /// <remarks>
    ///     A form whose result cannot carry the reduced flag must not run reduced in a scope that reports race safety; in
    ///     a scope that reports none, the scope's report covers it.
    /// </remarks>
    private bool RefusesUnreported => _roots.HasRaceSafety;

    /// <summary>
    ///     Creates a trusted scope: links are followed and no roots are enforced, as a command-line tool works today.
    /// </summary>
    /// <param name="baseDirectory">The fully qualified base folder.</param>
    /// <returns>The scope; dispose it when done.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="baseDirectory"/> is null.</exception>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.Unsupported"/> for a base that is not fully qualified.</exception>
    public static Scope Trusted(string baseDirectory) => Create(new ScopeOptions { BaseDirectory = baseDirectory });

    /// <summary>
    ///     Creates a trusted scope whose base folder is the process working directory at the moment of the call.
    /// </summary>
    /// <remarks>
    ///     This is the one place a command-line tool reads the working directory: the scope then resolves every relative
    ///     path against the folder captured here, so later changes of the working directory do not move it. It is
    ///     <c>Trusted(Environment.CurrentDirectory)</c>. A trusted scope holds no operating-system handles, so disposing
    ///     it is optional: a tool may keep one for the whole run and let it go with the process (a <see langword="using"/>
    ///     declaration, which analyzers that flag an undisposed <see cref="IDisposable"/> ask for, costs nothing).
    /// </remarks>
    /// <returns>The scope.</returns>
    public static Scope Trusted() => Trusted(Environment.CurrentDirectory);

    /// <summary>
    ///     Creates a contained scope over allowed roots, in the block mode unless another link mode is given.
    /// </summary>
    /// <param name="baseDirectory">The fully qualified base folder.</param>
    /// <param name="roots">
    ///     The allowed roots, relative to the base or fully qualified; at least one. A root is a folder (everything below
    ///     it is allowed) or an existing regular file (exactly that file, read-only; see <see cref="ScopeOptions.Roots"/>).
    /// </param>
    /// <param name="linkMode">The link mode; <see cref="LinkMode.Block"/> by default.</param>
    /// <returns>The scope; dispose it to release the held root handles.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument or a root is null.</exception>
    /// <exception cref="PathException">See <see cref="Create(ScopeOptions)"/>.</exception>
    /// <exception cref="PathAccessException">See <see cref="Create(ScopeOptions)"/>.</exception>
    public static Scope Contained(string baseDirectory, IEnumerable<string> roots, LinkMode linkMode = LinkMode.Block)
    {
        ArgumentNullException.ThrowIfNull(roots);
        return Create(new ScopeOptions { BaseDirectory = baseDirectory, Roots = roots.ToList(), LinkMode = linkMode });
    }

    /// <summary>
    ///     Creates a scope from options, opening and capturing its roots and failing closed when a contained scope cannot
    ///     be given its guarantees.
    /// </summary>
    /// <param name="options">The scope's description.</param>
    /// <returns>The scope; dispose it to release the held root handles.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the options, their base, their roots, or a root is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.Unsupported"/> for a base that is not fully qualified, or for a contained scope
    ///     on a platform without race-safe operations unless reduced guarantees are accepted; with
    ///     <see cref="PathFault.InvalidOption"/> for an undefined link mode or durability, roots or deny patterns in the follow
    ///     mode, or no roots in a contained mode; with <see cref="PathFault.InvalidPattern"/> (or the path fault of a drive-relative,
    ///     root-relative, or device-namespace form) for a deny pattern that is empty, malformed, rooted, or leads with
    ///     '..'; and with <see cref="PathFault.NotFound"/> for a root that does not exist or is neither a regular
    ///     file nor a folder. Deny patterns are validated before any root is opened.
    /// </exception>
    /// <exception cref="PathAccessException">
    ///     Thrown with <see cref="PathFault.NetworkRefused"/> in a contained mode for a root that is not on a known local
    ///     file system unless reduced guarantees are accepted.
    /// </exception>
    public static Scope Create(ScopeOptions options) => Create(options, FileSystemPrimitives.ForCurrentPlatform());

    /// <summary>
    ///     Creates a scope on given primitives (the substitution point for tests).
    /// </summary>
    /// <remarks>
    ///     This is the single place where a contained scope fails closed: it requires every race-safe operation of the
    ///     primitives (or switches to the name-based managed primitives with the opt-in) and a root on a known local file
    ///     system (or keeps it with the opt-in), so a contained root set is never used without these decisions.
    /// </remarks>
    /// <param name="options">The scope's description.</param>
    /// <param name="primitives">The primitives to use.</param>
    /// <param name="useKernelFastPath">False to always walk component by component.</param>
    /// <returns>The scope.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument, the base, the roots, or a root is null.</exception>
    /// <exception cref="PathException">See <see cref="Create(ScopeOptions)"/>.</exception>
    /// <exception cref="PathAccessException">See <see cref="Create(ScopeOptions)"/>.</exception>
    internal static Scope Create(ScopeOptions options, IFileSystemPrimitives primitives, bool useKernelFastPath = true)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(primitives);
        ArgumentNullException.ThrowIfNull(options.BaseDirectory);
        ArgumentNullException.ThrowIfNull(options.Roots);
        if (!Enum.IsDefined(options.LinkMode))
        {
            throw new PathException(PathFault.InvalidOption, options.LinkMode.ToString(), "use follow, within, or block");
        }

        if (!Enum.IsDefined(options.Durability))
        {
            throw new PathException(PathFault.InvalidOption, options.Durability.ToString(), "use durable or relaxed");
        }

        // Fail closed: a contained scope needs every race-safe operation unless the caller explicitly accepts less
        var contained = options.LinkMode != LinkMode.Follow;
        if (contained && (primitives.Capabilities & PrimitiveCapabilities.RaceSafe) != PrimitiveCapabilities.RaceSafe)
        {
            if (!options.AcceptReducedGuarantees)
            {
                throw new PathException(
                    PathFault.Unsupported,
                    options.BaseDirectory,
                    "this platform lacks race-safe file operations; accept reduced guarantees explicitly to use name-based checks");
            }

            primitives = ManagedPrimitives.Instance;
        }

        // Deny patterns are anchored to roots, so a scope without a boundary has nothing to anchor them to; a null pattern
        // and a malformed one are refused here, before any root is opened, so no handle can leak
        ArgumentNullException.ThrowIfNull(options.DenyPatterns);
        foreach (var pattern in options.DenyPatterns)
        {
            ArgumentNullException.ThrowIfNull(pattern);
        }

        if (!contained && options.DenyPatterns.Count > 0)
        {
            throw new PathException(
                PathFault.InvalidOption,
                options.DenyPatterns[0],
                "deny patterns apply only to the within and block modes: they are anchored to the roots");
        }

        var deny = DenyRules.Create(options.DenyPatterns, primitives.Rules);

        // Open the roots; without the opt-in a root not on a known local file system is refused, closing every root
        var roots = RootSet.Open(primitives, options.BaseDirectory, options.Roots, options.LinkMode, options.AcceptReducedGuarantees);
        if (contained && !options.AcceptReducedGuarantees)
        {
            for (var index = 0; index < roots.Roots.Count; index++)
            {
                if (!roots.Roots[index].IsLocal)
                {
                    roots.Dispose();
                    throw PathDecision.Refuse(PathFault.NetworkRefused, options.Roots[index]).ToException();
                }
            }
        }

        var evaluator = new AccessEvaluator(roots, options.AllowHardLinks, options.ReadOnly, deny);
        return new Scope(roots, evaluator, new PathWalker(roots, evaluator, useKernelFastPath), options.Durability);
    }

    /// <summary>
    ///     Resolves a path against the base folder lexically, without accessing the file system.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The normalized, fully qualified path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for a path form that cannot be resolved (for example drive-relative).</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public string Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfDisposed();
        return FsPath.Resolve(_roots.BaseDirectory, path, _roots.Rules).Text;
    }

    /// <summary>
    ///     Makes the decisions that need no file-system access: the path form, the roots of a contained scope, and the
    ///     read-only rule for a write, including the rule that a file root is read-only.
    /// </summary>
    /// <remarks>
    ///     An allowed check is not a promise: the entry is decided again on its handle when it is used. Never marked
    ///     <see cref="PathDecision.ReducedGuarantees"/>, because nothing is opened. The check is lexical for a read and
    ///     for a write alike, so it cannot see what the file system holds at the name: a symbolic link or junction at the
    ///     name of a write is allowed here, and the write then follows the scope's link mode (refused at
    ///     <see cref="LinkMode.Block"/>, the target replaced at <see cref="LinkMode.Within"/> when it is under a folder
    ///     root, the name replaced at <see cref="LinkMode.Follow"/>), as is a hard-linked destination (refused unless
    ///     <see cref="ScopeOptions.AllowHardLinks"/> is set). A write that must not be attempted without knowing that is made
    ///     with the <c>Try</c> form, whose decision carries the refusal and changes nothing. The check does not decide the
    ///     scope's deny patterns either: a denied path is found on the real path of the opened entry, which a lexical
    ///     check cannot see, so an allowed check of a denied path is refused when the path is used.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="access">The access to decide on: <see cref="ScopeAccess.Read"/> or <see cref="ScopeAccess.Write"/>.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="access"/> is not a defined <see cref="ScopeAccess"/> value, so an invalid value is
    ///     never decided as a read and cannot bypass the read-only rule.
    /// </exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public PathDecision Check(string path, ScopeAccess access)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!Enum.IsDefined(access))
        {
            throw new ArgumentOutOfRangeException(nameof(access), access, "Use ScopeAccess.Read or ScopeAccess.Write.");
        }

        ThrowIfDisposed();
        var (resolved, decision) = _walker.CheckPath(path);
        return decision.IsAllowed && access == ScopeAccess.Write ? _evaluator.CheckChange(path, resolved) : decision;
    }

    /// <summary>
    ///     Opens a regular file for reading and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     The returned <see cref="ScopedFile"/> reports <see cref="ScopedFile.ReducedGuarantees"/>, so an open that ran
    ///     with reduced guarantees is allowed and reported, as by <see cref="TryOpenRead"/>.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <returns>The opened file; dispose it to close the handle.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal (for example a link, a hard link, or outside the roots).</exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public ScopedFile OpenRead(string path) =>
        TryOpenRead(path, out var file, out var decision) ? file : throw decision.ToException();

    /// <summary>
    ///     Opens a regular file for reading, returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <param name="file">The opened file when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the open was reduced.</param>
    /// <returns>True when the file was opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryOpenRead(string path, [NotNullWhen(true)] out ScopedFile? file, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfDisposed();
        var result = _walker.TryOpen(path, OpenIntent.ReadFile);
        decision = result.Decision;
        if (!decision.IsAllowed)
        {
            file = null;
            return false;
        }

        var finalPath = FinalPathOf(result, path);
        file = new ScopedFile(result.Handle!.OpenReadStream(), path, finalPath, result.Facts!.Length, decision.ReducedGuarantees);
        return true;
    }

    /// <summary>
    ///     Opens the file that a reference, as a document wrote it, names, resolved against the logical location of the
    ///     referring file: the scope as an <see cref="IResourceResolver"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The reference is classified first and what is never a local file is refused before any file-system access:
    ///         a remote URL (<see cref="PathFault.RemoteRefused"/>), a network path or a 'file:' URI with a host
    ///         (<see cref="PathFault.NetworkRefused"/>), a device path (<see cref="PathFault.DeviceNamespace"/>), an
    ///         alternate data stream (<see cref="PathFault.AlternateStream"/>), a drive-relative path
    ///         (<see cref="PathFault.DriveRelative"/>), text with a control character (<see cref="PathFault.InvalidName"/>),
    ///         and a 'data:' URI (<see cref="PathFault.Unsupported"/>).
    ///     </para>
    ///     <para>
    ///         A relative reference is resolved lexically against the folder of <paramref name="referrer"/> and the result
    ///         is read relative to <see cref="BaseDirectory"/>, as <see cref="TryOpenRead"/> reads a relative path: a
    ///         referrer <c>docs/doc.md</c> means <c>BaseDirectory/docs/doc.md</c>, whether or not that file exists. A
    ///         reference that leaves the base folder with '..' is allowed in the follow mode and refused with
    ///         <see cref="PathFault.OutsideRoots"/> in the within and block modes. A rooted reference ('/x', 'C:\x', a
    ///         local 'file:' URI) ignores the referrer: the follow mode allows it, a contained scope only under a root, and
    ///         one on another volume than the base folder is refused with <see cref="PathFault.Unsupported"/>, because it
    ///         has no location relative to it.
    ///     </para>
    ///     <para>
    ///         The file is then opened exactly as by <see cref="TryOpenRead"/>, so every decision (roots, link mode, hard
    ///         links, mounts, network and unknown file systems, regular file) is made on the opened handle. The
    ///         <see cref="Resource.Location"/> is the resolved location as written, never a link target; the
    ///         <see cref="Resource.Identity"/> is the real path (<see cref="ScopedFile.FinalPath"/>). Percent escapes and
    ///         fragments are not decoded: they belong to the consumer.
    ///     </para>
    /// </remarks>
    /// <param name="reference">The reference as written. Must not be null.</param>
    /// <param name="referrer">The logical location of the referring file; the root (the default value) when there is none.</param>
    /// <param name="resource">The opened resource when allowed; otherwise <see langword="null"/>. The caller disposes it.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the open was reduced.</param>
    /// <returns>True when the file was opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reference"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryOpen(string reference, ContentLocation referrer, [NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ThrowIfDisposed();
        return ScopeResolution.TryOpen(this, reference, referrer, out resource, out decision);
    }

    /// <summary>
    ///     Reads a whole regular file and throws when the scope refuses it.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The content.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including <see cref="PathFault.NetworkRefused"/> for a read that ran with reduced
    ///     guarantees in a scope that reports race safety (use <see cref="TryReadAllBytes"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public byte[] ReadAllBytes(string path) => ReadBytes(OpenForPlainResult(path));

    /// <summary>
    ///     Reads a whole regular file, returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     A read that ran with reduced guarantees is performed and marked here; <see cref="ReadAllBytes"/>, which cannot
    ///     report it, refuses it in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="content">The content when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the read was reduced.</param>
    /// <returns>True when the file was read.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryReadAllBytes(string path, [NotNullWhen(true)] out byte[]? content, out PathDecision decision)
    {
        if (!TryOpenRead(path, out var file, out decision))
        {
            content = null;
            return false;
        }

        content = ReadBytes(file);
        return true;
    }

    /// <summary>
    ///     Reads a whole regular file as text (UTF-8 unless a byte-order mark says otherwise) and throws when the scope
    ///     refuses it.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The text.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including <see cref="PathFault.NetworkRefused"/> for a read that ran with reduced
    ///     guarantees in a scope that reports race safety (use <see cref="TryReadAllText"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public string ReadAllText(string path) => ReadText(OpenForPlainResult(path));

    /// <summary>
    ///     Reads a whole regular file as text, returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     A read that ran with reduced guarantees is performed and marked here; <see cref="ReadAllText"/>, which cannot
    ///     report it, refuses it in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="text">The text when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the read was reduced.</param>
    /// <returns>True when the file was read.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryReadAllText(string path, [NotNullWhen(true)] out string? text, out PathDecision decision)
    {
        if (!TryOpenRead(path, out var file, out decision))
        {
            text = null;
            return false;
        }

        text = ReadText(file);
        return true;
    }

    /// <summary>
    ///     Lists the entries of a folder (not recursively) and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     The returned <see cref="ScopedListing"/> reports <see cref="ScopedListing.ReducedGuarantees"/>, so a listing
    ///     that ran with reduced guarantees is allowed and reported, as by <see cref="TryList"/>.
    /// </remarks>
    /// <param name="folder">The folder path as written.</param>
    /// <returns>The entries, sorted by name with ordinal comparison; links are reported as links, never resolved.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folder"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal.</exception>
    /// <exception cref="FileNotFoundException">Thrown when the folder does not exist or is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public ScopedListing List(string folder) =>
        TryList(folder, out var listing, out var decision) ? listing : throw decision.ToException();

    /// <summary>
    ///     Lists the entries of a folder (not recursively), returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     The folder is opened and decided on like a read, and its open handle is listed, so a folder swapped for a link
    ///     after the decision does not change what is listed. In the contained modes every listed name is under a root.
    ///     A folder that does not record the types of its entries makes the primitives classify each from the metadata
    ///     of its name without opening it; when that reaches another file system (a mount point), the listing is refused
    ///     with <see cref="PathFault.NetworkRefused"/> in the contained modes, or, with
    ///     <see cref="ScopeOptions.AcceptReducedGuarantees"/>, allowed and marked reduced. Each listed name is also decided
    ///     by the scope's deny patterns (<see cref="ScopeOptions.DenyPatterns"/>) on the folder's real path plus the name: a
    ///     denied entry is left out of the entries and reported in <see cref="ScopedListing.Diagnostics"/> as a
    ///     <see cref="PathDiagnosticKind.Refused"/> diagnostic with <see cref="PathFault.Denied"/>, never silently omitted.
    ///     A denied folder is refused as a whole with <see cref="PathFault.Denied"/>.
    /// </remarks>
    /// <param name="folder">The folder path as written.</param>
    /// <param name="listing">The listing when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the listing was reduced.</param>
    /// <returns>True when the folder was listed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folder"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryList(string folder, [NotNullWhen(true)] out ScopedListing? listing, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ThrowIfDisposed();
        var result = _walker.TryOpen(folder, OpenIntent.ReadFolder);
        decision = result.Decision;
        if (!decision.IsAllowed)
        {
            listing = null;
            return false;
        }

        // List the opened handle; each entry's full path continues the folder as the caller resolved it
        IReadOnlyList<DirectoryEntry> names;
        using (var handle = result.Handle!)
        {
            names = _roots.Primitives.ListNames(handle);
        }

        // An entry classified on another file system (a mount point the folder records without its type) was reached
        // without a locality decision: decide on it as on a file system not known to be local
        var listed = _evaluator.CheckListing(names.Any(entry => entry.OtherFileSystem), folder);
        if (!listed.IsAllowed)
        {
            listing = null;
            decision = listed;
            return false;
        }

        decision = decision.WithReducedGuarantees(listed.ReducedGuarantees);
        var resolved = FsPath.Resolve(_roots.BaseDirectory, folder, _roots.Rules);

        // The deny patterns decide each listed name on the folder's real path plus the name; a denied entry is reported,
        // not listed, and never silently omitted
        var deniedNames = _evaluator.DeniedListedNames(result.RealPath, names);
        var deniedSet = deniedNames.Select(denied => denied.Name).ToHashSet(StringComparer.Ordinal);
        var report = new WalkReport(_roots.BaseDirectory, _roots.Rules);
        foreach (var denied in deniedNames.OrderBy(denied => denied.Name, StringComparer.Ordinal))
        {
            var display = report.Display(new ResolvedPath(resolved.Root, [.. resolved.Segments, denied.Name], resolved.Rules));
            report.Refused(display, PathDecision.Refuse(PathFault.Denied, display, denied.Hint));
        }

        var entries = names
            .Where(entry => !deniedSet.Contains(entry.Name))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(entry => new ScopedEntry(
                new ResolvedPath(resolved.Root, [.. resolved.Segments, entry.Name], resolved.Rules).Text,
                entry.Name,
                entry.Kind))
            .ToList();
        listing = new ScopedListing(folder, result.RealPath ?? resolved.Text, decision.ReducedGuarantees, entries, report.Diagnostics.AsReadOnly());
        return true;
    }

    /// <summary>
    ///     Decides whether an entry exists, deciding on the opened handle in the contained modes.
    /// </summary>
    /// <remarks>
    ///     The answer cannot carry the reduced flag, so in a scope that reports race safety an existing entry reached with
    ///     reduced guarantees is refused with <see cref="PathFault.NetworkRefused"/>; <see cref="TryGetInfo"/> answers the
    ///     same question and reports the reduction. A missing entry is reported as false without the flag: the guarantees
    ///     lost on such file systems (the hard-link and removed-name refusals and the settled-name confirmation) concern an
    ///     opened entry, not an absent one. In the within and block modes a regular file with more than one hard link is
    ///     refused with <see cref="PathFault.HardLinkRefused"/> unless <see cref="ScopeOptions.AllowHardLinks"/> is set,
    ///     because its existence and metadata are those of a file that may lie outside every root.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <returns>True when the entry exists and the scope allows it; false when it does not exist.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal other than a missing entry, including <see cref="PathFault.HardLinkRefused"/> for a
    ///     hard-linked file in the contained modes and <see cref="PathFault.NetworkRefused"/> for an entry reached with
    ///     reduced guarantees in a scope that reports race safety.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool Exists(string path) => KindOfExisting(path) is not null;

    /// <summary>
    ///     Reports whether a regular file exists at a path, and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     True only when the entry exists and is a regular file (after following a link as the link mode allows); false
    ///     for a missing entry, a folder, and any other kind of entry, so it is the check for "is this an input file?"
    ///     that <see cref="Exists"/> (which is true for a folder too) is not. The refusals and the I/O cost are those of
    ///     <see cref="Exists"/>: one handle is opened and closed for the answer.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <returns>True when a regular file exists and the scope allows it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal other than a missing entry (see <see cref="Exists"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool FileExists(string path) => KindOfExisting(path) == EntryKind.File;

    /// <summary>
    ///     Reports whether a folder exists at a path, and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     True only when the entry exists and is a folder (after following a link as the link mode allows); false for a
    ///     missing entry, a file, and any other kind of entry. The refusals and the I/O cost are those of
    ///     <see cref="Exists"/>.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <returns>True when a folder exists and the scope allows it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal other than a missing entry (see <see cref="Exists"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool FolderExists(string path) => KindOfExisting(path) == EntryKind.Folder;

    /// <summary>
    ///     Reports whether an entry exists at a path, returning the decision instead of throwing for an input fault or a
    ///     refusal.
    /// </summary>
    /// <remarks>
    ///     The return value says whether the question was answered, so a missing entry is a successful answer
    ///     (<see langword="true"/> with <paramref name="exists"/> false) and is distinguishable from a refused path such as
    ///     an invalid name (for example <c>a.pdf:1-3</c> on Windows, <see cref="PathFault.AlternateStream"/>), a link in
    ///     the block mode, a hard-linked file in the contained modes, or a path outside the roots, which return
    ///     <see langword="false"/> with the refusal in <paramref name="decision"/>. A query that ran with reduced
    ///     guarantees is answered and marked in the decision. The I/O cost is that of <see cref="Exists"/>. Operating-system
    ///     errors still propagate, as for <see cref="TryGetInfo"/>.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="exists">True when the question was answered and the entry exists; otherwise false.</param>
    /// <param name="decision">The allowed decision when answered, marked reduced when the query was reduced; otherwise the refusal.</param>
    /// <returns>True when the question was answered; false when the path was refused.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryExists(string path, out bool exists, out PathDecision decision) =>
        TryExistsKind(path, kind => kind is not null, out exists, out decision);

    /// <summary>
    ///     Reports whether a regular file exists at a path, returning the decision instead of throwing for an input fault
    ///     or a refusal.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryExists"/>. <paramref name="exists"/> is true only for a regular file (after following a link
    ///     as the link mode allows); a folder or any other kind of entry answers false.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="exists">True when the question was answered and a regular file exists; otherwise false.</param>
    /// <param name="decision">The allowed decision when answered, marked reduced when the query was reduced; otherwise the refusal.</param>
    /// <returns>True when the question was answered; false when the path was refused.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryFileExists(string path, out bool exists, out PathDecision decision) =>
        TryExistsKind(path, kind => kind == EntryKind.File, out exists, out decision);

    /// <summary>
    ///     Reports whether a folder exists at a path, returning the decision instead of throwing for an input fault or a
    ///     refusal.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryExists"/>. <paramref name="exists"/> is true only for a folder (after following a link as the
    ///     link mode allows); a file or any other kind of entry answers false.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="exists">True when the question was answered and a folder exists; otherwise false.</param>
    /// <param name="decision">The allowed decision when answered, marked reduced when the query was reduced; otherwise the refusal.</param>
    /// <returns>True when the question was answered; false when the path was refused.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryFolderExists(string path, out bool exists, out PathDecision decision) =>
        TryExistsKind(path, kind => kind == EntryKind.Folder, out exists, out decision);

    /// <summary>
    ///     Reports the kind, length, last write time, and link count of an entry and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     The returned <see cref="ScopedEntryInfo"/> reports <see cref="ScopedEntryInfo.ReducedGuarantees"/>, so a query
    ///     that ran with reduced guarantees is allowed and reported, as by <see cref="TryGetInfo"/>.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <returns>The metadata of the entry.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal.</exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public ScopedEntryInfo GetInfo(string path) =>
        TryGetInfo(path, out var info, out var decision) ? info : throw decision.ToException();

    /// <summary>
    ///     Reports the kind, length, last write time, and link count of an entry, returning the decision instead of
    ///     throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     The entry is opened like a read but for its facts only, so any kind of entry is reported (a folder, a pipe, a
    ///     file); a final link is followed in the within mode only by walking its target, refused in the block mode, and
    ///     followed by the operating system in the follow mode. In the within and block modes a regular file with more
    ///     than one hard link is refused with <see cref="PathFault.HardLinkRefused"/> unless
    ///     <see cref="ScopeOptions.AllowHardLinks"/> is set, because its size, times, and link count are those of a file
    ///     that may lie outside every root; the link count reported for a file there is then always 1. A query that ran
    ///     with reduced guarantees is performed and marked here; <see cref="Exists"/>, which cannot report it, refuses it
    ///     in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="info">The metadata when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the query was reduced.</param>
    /// <returns>True when the metadata was read.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryGetInfo(string path, [NotNullWhen(true)] out ScopedEntryInfo? info, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfDisposed();
        var result = _walker.TryOpen(path, OpenIntent.Facts);
        decision = result.Decision;
        if (!decision.IsAllowed)
        {
            info = null;
            return false;
        }

        result.Handle!.Dispose();
        var facts = result.Facts!;
        info = new ScopedEntryInfo(path, FinalPathOf(result, path), facts.Kind, facts.Length, facts.LastWriteTimeUtc, facts.LinkCount)
        {
            FileId = facts.Identity.ToFileId(),
            ReducedGuarantees = decision.ReducedGuarantees,
        };
        return true;
    }

    /// <summary>
    ///     Resolves the real path of an entry, which may not exist yet, and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryGetRealPath"/>. A result that ran with reduced guarantees is refused with
    ///     <see cref="PathFault.NetworkRefused"/> in a scope that reports race safety, because a plain string cannot report
    ///     it.
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <returns>The real path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal.</exception>
    /// <exception cref="FileNotFoundException">Thrown when neither the entry nor any folder above it exists.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public string GetRealPath(string path)
    {
        if (!TryGetRealPath(path, out var realPath, out var decision))
        {
            throw decision.ToException();
        }

        return decision.ReducedGuarantees && RefusesUnreported
            ? throw PathDecision.RefuseUnreported(path).ToException()
            : realPath;
    }

    /// <summary>
    ///     Resolves the real path of an entry, which may not exist yet, returning the decision instead of throwing for a
    ///     refusal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         For an existing entry this is <see cref="ScopedEntryInfo.FinalPath"/>: links and junctions resolved and every
    ///         name in its on-disk case. For an entry that does not exist (an output about to be written) it is the real
    ///         path of the nearest existing folder above it followed by the missing names as written, so two names for one
    ///         future output, one through a link, compare equal. A link whose target is missing is treated as a missing
    ///         entry and reported by its own name, because there is no target to resolve. A path whose nearest existing
    ///         ancestor is not a folder is reported as <see cref="PathFault.NotFound"/>.
    ///     </para>
    ///     <para>
    ///         Use this to refuse "output is the input" before writing, and <see cref="TryIsSameFile"/> when hard links
    ///         must be detected too, because the real paths of two hard links of one file may be equal or different,
    ///         depending on the platform (macOS can report the same name for both).
    ///     </para>
    /// </remarks>
    /// <param name="path">The path as written.</param>
    /// <param name="realPath">The real path when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when a query was reduced.</param>
    /// <returns>True when a real path was determined.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryGetRealPath(string path, [NotNullWhen(true)] out string? realPath, out PathDecision decision)
    {
        if (TryGetInfo(path, out var info, out decision))
        {
            realPath = info.FinalPath;
            decision = decision.WithReducedGuarantees(info.ReducedGuarantees);
            return true;
        }

        realPath = null;
        if (decision.Fault != PathFault.NotFound)
        {
            return false;
        }

        // A missing entry: the real path of the nearest existing folder above it, then the missing names
        var resolved = FsPath.Resolve(_roots.BaseDirectory, path, _roots.Rules);
        var segments = resolved.Segments;
        for (var keep = segments.Count - 1; keep >= 0; keep--)
        {
            var ancestor = PathNormalizer.Compose(resolved.Root, segments.Take(keep).ToList(), resolved.Rules);
            if (TryGetInfo(ancestor, out var found, out var ancestorDecision))
            {
                if (found.Kind != EntryKind.Folder)
                {
                    return false;
                }

                realPath = FsPath.Join(found.FinalPath, segments.Skip(keep).ToArray());
                decision = PathDecision.Allow(path).WithReducedGuarantees(found.ReducedGuarantees);
                return true;
            }

            if (ancestorDecision.Fault != PathFault.NotFound)
            {
                decision = PathDecision.Refuse(ancestorDecision.Fault, path);
                return false;
            }
        }

        return false;
    }

    /// <summary>
    ///     Decides whether two paths name the same file or folder, and throws when the scope refuses either.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryIsSameFile"/>. Both paths must exist.
    /// </remarks>
    /// <param name="first">The first path as written.</param>
    /// <param name="second">The second path as written.</param>
    /// <returns>True when both entries have the same <see cref="FileId"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a path is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including <see cref="PathFault.HardLinkRefused"/> for a hard-linked file in the
    ///     contained modes.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when either entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool IsSameFile(string first, string second)
    {
        if (!TryIsSameFile(first, second, out var same, out var decision))
        {
            throw decision.ToException();
        }

        return decision.ReducedGuarantees && RefusesUnreported
            ? throw PathDecision.RefuseUnreported(first).ToException()
            : same;
    }

    /// <summary>
    ///     Decides whether two existing paths name the same file or folder by comparing their file identities, returning
    ///     the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     Unlike a comparison of <see cref="ScopedEntryInfo.FinalPath"/> values this also recognizes two hard links of one
    ///     file (the same volume and file index under different names). In the within and block modes a file with more
    ///     than one hard link is refused with <see cref="PathFault.HardLinkRefused"/> unless
    ///     <see cref="ScopeOptions.AllowHardLinks"/> is set, as for every metadata query, so a contained scope cannot be
    ///     used to probe hard links. With the name-based fallback of a scope that accepted reduced guarantees the identity
    ///     is derived from the path, so hard links are not recognized there.
    /// </remarks>
    /// <param name="first">The first path as written.</param>
    /// <param name="second">The second path as written.</param>
    /// <param name="same">True when both entries have the same identity; false otherwise and when refused.</param>
    /// <param name="decision">The refusal of the first path that was refused, or an allowed decision (marked reduced when a query was).</param>
    /// <returns>True when both paths were queried and the answer is in <paramref name="same"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a path is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryIsSameFile(string first, string second, out bool same, out PathDecision decision)
    {
        same = false;
        if (!TryGetInfo(first, out var a, out decision) || !TryGetInfo(second, out var b, out decision))
        {
            return false;
        }

        same = a.FileId == b.FileId;
        decision = PathDecision.Allow(first).WithReducedGuarantees(a.ReducedGuarantees || b.ReducedGuarantees);
        return true;
    }

    /// <summary>
    ///     Writes an output file atomically, creating missing folders, and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     The content is written to a temporary file in the destination folder (named by the stable pattern of
    ///     <see cref="IsTemporaryName"/>), flushed to storage, and renamed over the
    ///     destination name in one step, so the file is never written in place and a killed run never leaves a partial
    ///     file. What a symbolic link or junction at the destination name means is the scope's link mode: it is replaced
    ///     as a name at <see cref="LinkMode.Follow"/>, refused with <see cref="PathFault.LinkRefused"/> at
    ///     <see cref="LinkMode.Block"/>, and at <see cref="LinkMode.Within"/> its target is replaced (the link stays)
    ///     when the target is under a folder root of a scope that allows writing, in the target's own folder, which
    ///     needs write access, and refused otherwise (<see cref="PathFault.OutsideRoots"/>, or
    ///     <see cref="PathFault.Denied"/> for the file of a file root). In the contained modes a hard-linked destination
    ///     is refused with <see cref="PathFault.HardLinkRefused"/> unless <see cref="ScopeOptions.AllowHardLinks"/>, and
    ///     then only its name is replaced, so the other names keep the old content. On Linux and macOS the folder is
    ///     flushed after the rename too, so
    ///     the new content survives a power loss; with <see cref="ScopeOptions.Durability"/> set to
    ///     <see cref="Durability.Relaxed"/> nothing is flushed (faster, still atomic, but after a power loss the
    ///     destination may be empty, partial, or the old file). On Linux and macOS the permissions of a replaced file (the
    ///     target's, for a link) are kept,
    ///     except the setuid, setgid, and sticky bits, which are cleared.
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <param name="content">The complete content.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal (read-only scope, link, outside the roots), including
    ///     <see cref="PathFault.NetworkRefused"/>, before any change, for a write whose folder was reached with reduced
    ///     guarantees in a scope that reports race safety (use <see cref="TryWriteFile"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when a folder on the way exists but is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors, for example a full disk.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public void WriteFile(string path, ReadOnlySpan<byte> content)
    {
        if (!TryWrite(path, content, RefusesUnreported, out var decision))
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Writes an output file atomically, creating missing folders, returning the decision instead of throwing for a
    ///     refusal.
    /// </summary>
    /// <remarks>
    ///     A write that ran with reduced guarantees is performed and marked here; <see cref="WriteFile"/>, which cannot
    ///     report it, refuses it before any change in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <param name="content">The complete content.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the write was reduced.</param>
    /// <returns>True when the file was written.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryWriteFile(string path, ReadOnlySpan<byte> content, out PathDecision decision) =>
        TryWrite(path, content, refuseReduced: false, out decision);

    /// <summary>
    ///     Writes text as an output file atomically (UTF-8 without a byte-order mark), and throws when the scope refuses it.
    /// </summary>
    /// <param name="path">The destination as written.</param>
    /// <param name="text">The complete text.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="text"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including <see cref="PathFault.NetworkRefused"/>, before any change, for a write
    ///     whose folder was reached with reduced guarantees in a scope that reports race safety (use
    ///     <see cref="TryWriteAllText"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when a folder on the way exists but is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public void WriteAllText(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!TryWrite(path, Encoding.UTF8.GetBytes(text), RefusesUnreported, out var decision))
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Writes text as an output file atomically (UTF-8 without a byte-order mark), returning the decision instead of
    ///     throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     A write that ran with reduced guarantees is performed and marked here; <see cref="WriteAllText"/>, which cannot
    ///     report it, refuses it before any change in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <param name="text">The complete text.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the write was reduced.</param>
    /// <returns>True when the file was written.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="text"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryWriteAllText(string path, string text, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryWrite(path, Encoding.UTF8.GetBytes(text), refuseReduced: false, out decision);
    }

    /// <summary>
    ///     Opens a streaming atomic write of an output file, creating missing folders, and throws when the scope refuses
    ///     it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The returned stream writes a temporary file in the destination's folder (named by the stable pattern of
    ///         <see cref="IsTemporaryName"/>); <see cref="AtomicWriteStream.Commit"/>
    ///         flushes it and replaces the destination in one step, with the guarantees of <see cref="WriteFile"/> (the
    ///         destination is never written in place; a link at it follows the scope's link mode and a hard-linked
    ///         destination is refused unless allowed, as there; permissions are kept on Linux and macOS)
    ///         but without holding the whole content in memory. The target of a link is pinned when the stream is
    ///         opened and the commit goes there even if the link is retargeted during a long write. Disposing the stream without committing leaves the
    ///         destination as it was, so an overwrite that fails midway never loses the previous content. Use it for large
    ///         outputs. The stream is write-only and not seekable (<see cref="Stream.CanSeek"/> is false; see
    ///         <see cref="AtomicWriteStream"/>): a writer that needs to seek builds the content in a
    ///         <see cref="MemoryStream"/> and uses <see cref="WriteFile"/>.
    ///     </para>
    ///     <para>
    ///         There is no stream that truncates the destination in place: such a stream would write through a symbolic
    ///         link or a hard link into whatever file it names. For a log written entry by entry that must be in the
    ///         destination as it is written, use <see cref="CreateOrReplace"/>, which replaces the destination when it
    ///         is opened.
    ///     </para>
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <returns>The write stream; commit it, then dispose it. Its <see cref="AtomicWriteStream.ReducedGuarantees"/> reports a reduced open.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal (read-only scope, link, outside the roots).</exception>
    /// <exception cref="FileNotFoundException">Thrown when a folder on the way exists but is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors, for example a full disk.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public AtomicWriteStream OpenWriteAtomic(string path) =>
        TryOpenWriteAtomic(path, out var stream, out var decision) ? stream : throw decision.ToException();

    /// <summary>
    ///     Opens a streaming atomic write of an output file, creating missing folders, returning the decision instead of
    ///     throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     See <see cref="OpenWriteAtomic"/>. An open that ran with reduced guarantees is performed and marked in the
    ///     decision and in <see cref="AtomicWriteStream.ReducedGuarantees"/>.
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <param name="stream">The write stream when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the open was reduced.</param>
    /// <returns>True when the stream was opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryOpenWriteAtomic(string path, [NotNullWhen(true)] out AtomicWriteStream? stream, out PathDecision decision) =>
        TryOpenAtomic(path, refuseReduced: false, out stream, out decision);

    /// <summary>
    ///     Writes an output file atomically from a callback that writes to a stream, creating missing folders, and throws
    ///     when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     The callback receives an <see cref="AtomicWriteStream"/>; the destination is replaced when the callback
    ///     returns, and left as it was when the callback throws (the callback's exception propagates). The callback must
    ///     not commit or dispose the stream. The stream is write-only and not seekable (<see cref="Stream.CanSeek"/> is
    ///     false); a writer that needs to seek builds the content in a <see cref="MemoryStream"/> and uses
    ///     <see cref="WriteFile"/>. A write whose folder was reached with reduced guarantees in a scope that
    ///     reports race safety is refused with <see cref="PathFault.NetworkRefused"/> before the callback runs (use
    ///     <see cref="TryWrite(string, Action{Stream}, out PathDecision)"/>, which reports it).
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <param name="write">The callback that writes the content. Must not be null.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="write"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal.</exception>
    /// <exception cref="FileNotFoundException">Thrown when a folder on the way exists but is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors, for example a full disk.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public void Write(string path, Action<Stream> write)
    {
        if (!TryWriteStream(path, write, RefusesUnreported, out var decision))
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Writes an output file atomically from a callback that writes to a stream, creating missing folders, returning
    ///     the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     See <see cref="Write"/>. A write that ran with reduced guarantees is performed and marked here. The callback's
    ///     stream is write-only and not seekable, as for <see cref="Write"/>.
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <param name="write">The callback that writes the content. Must not be null.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the write was reduced.</param>
    /// <returns>True when the file was written.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="write"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryWrite(string path, Action<Stream> write, out PathDecision decision) =>
        TryWriteStream(path, write, refuseReduced: false, out decision);

    /// <summary>
    ///     Creates a new file exclusively, creating missing folders, and throws when the scope refuses it or the name
    ///     exists.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryCreateNew"/>. When durable, a folder flush that fails on Linux and macOS throws
    ///     <see cref="IOException"/> after the file was created; the new, empty file stays.
    /// </remarks>
    /// <param name="path">The new file as written.</param>
    /// <returns>A write stream that owns the new file's handle; dispose it to close the file.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault, including <see cref="PathFault.Exists"/> for an existing name.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including <see cref="PathFault.NetworkRefused"/>, before any change, for a
    ///     creation whose folder was reached with reduced guarantees in a scope that reports race safety (use
    ///     <see cref="TryCreateNew"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when a folder on the way exists but is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public Stream CreateNew(string path) =>
        TryCreate(path, RefusesUnreported, out var stream, out var decision) ? stream : throw decision.ToException();

    /// <summary>
    ///     Creates a new file exclusively, creating missing folders, returning the decision instead of throwing for a
    ///     refusal.
    /// </summary>
    /// <remarks>
    ///     The creation is one operation without a separate existence check: any entry that has the name, including a
    ///     symbolic link or junction (even a dangling one), is refused with <see cref="PathFault.Exists"/>. A creation
    ///     that ran with reduced guarantees is performed and marked here; <see cref="CreateNew"/>, whose bare stream cannot
    ///     report it, refuses it before any change in a scope that reports race safety. With the default
    ///     <see cref="Durability.Durable"/>, the folder is flushed after the creation (on Linux and macOS), so the new
    ///     name survives a power loss or an operating-system crash; to keep the written content too, flush the stream to
    ///     storage (<see cref="FileStream.Flush(bool)"/> with true). With <see cref="Durability.Relaxed"/> nothing is
    ///     flushed. When durable, a folder flush that fails on Linux and macOS throws <see cref="IOException"/> after the
    ///     file was created; the new, empty file stays.
    /// </remarks>
    /// <param name="path">The new file as written.</param>
    /// <param name="stream">The write stream when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the creation was reduced.</param>
    /// <returns>True when the file was created.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryCreateNew(string path, [NotNullWhen(true)] out Stream? stream, out PathDecision decision) =>
        TryCreate(path, refuseReduced: false, out stream, out decision);

    /// <summary>
    ///     Replaces a file with a new, empty one when it is opened, creating missing folders, and returns a stream that
    ///     writes it; throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         For a log or another output written entry by entry that must survive a crash: the destination is replaced
    ///         at open time by a new file, created as a temporary file next to it (named by the stable pattern of
    ///         <see cref="IsTemporaryName"/>) and renamed over the destination at
    ///         once, with the destination handling of <see cref="WriteFile"/>. The previous file is kept when opening
    ///         fails before the replacement (a refusal, a folder that cannot be created, a temporary file that cannot be
    ///         created). The replacement is confirmed afterwards, and a <see cref="PathFault.Changed"/> refusal then
    ///         means the previous file has already been replaced, so it is not kept in that case. What is written is
    ///         in the destination from the first flushed byte, so it survives a program crash or a missed dispose. With the
    ///         default <see cref="Durability.Durable"/>, the destination's folder is flushed after the replacement at
    ///         open (on Linux and macOS), so the replaced name survives a power loss or an operating-system crash; to keep
    ///         the written content too, flush the stream to storage (<see cref="FileStream.Flush(bool)"/> with true). With
    ///         <see cref="Durability.Relaxed"/> nothing is flushed at open. When durable, a folder flush that fails on
    ///         Linux and macOS throws <see cref="IOException"/> after the previous file was replaced; the new, empty file
    ///         stays. Nothing is committed later. A symbolic link or junction at the destination follows the link mode as
    ///         for <see cref="WriteFile"/> (refused at Block; at Within its target under a folder root is replaced at open
    ///         and the link stays; replaced as a name at Follow), and a hard link is refused in the contained modes unless
    ///         <see cref="ScopeOptions.AllowHardLinks"/> is set, and then has only its name replaced: the other names of a
    ///         hard-linked file keep their content. An existing regular file keeps its permissions on Linux and macOS
    ///         (less the setuid, setgid, and sticky bits).
    ///     </para>
    ///     <para>
    ///         The stream is a write-only, seekable <see cref="FileStream"/> with the default buffer: flush it (for
    ///         example a <see cref="StreamWriter"/> with <see cref="StreamWriter.AutoFlush"/> set) for each entry to
    ///         reach the operating system. On Windows the handle holds delete access (it was renamed into place), so the
    ///         file cannot be replaced or deleted while the stream is open, and another process can open it for reading
    ///         only when its share mode includes <see cref="FileShare.Delete"/> as well as read and write (a reader that
    ///         does not share deletion, including this scope's own reads, gets a sharing violation, error 32, until the
    ///         stream is disposed); on Linux and macOS there is no such restriction.
    ///     </para>
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <returns>A write stream that owns the new file's handle; dispose it to close the file.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal (read-only scope, link, outside the roots, a folder at the destination),
    ///     including <see cref="PathFault.NetworkRefused"/>, before any change, for a replacement whose folder was reached
    ///     with reduced guarantees in a scope that reports race safety (use <see cref="TryCreateOrReplace"/>, which
    ///     reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when a folder on the way exists but is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public Stream CreateOrReplace(string path) =>
        TryReplace(path, RefusesUnreported, out var stream, out var decision) ? stream : throw decision.ToException();

    /// <summary>
    ///     Replaces a file with a new, empty one when it is opened, creating missing folders, returning the decision
    ///     instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     See <see cref="CreateOrReplace"/>. A replacement that ran with reduced guarantees is performed and marked here;
    ///     <see cref="CreateOrReplace"/>, whose bare stream cannot report it, refuses it before any change in a scope that
    ///     reports race safety. When durable, a folder flush that fails on Linux and macOS throws
    ///     <see cref="IOException"/> after the previous file was replaced; the new, empty file stays.
    /// </remarks>
    /// <param name="path">The destination as written.</param>
    /// <param name="stream">The write stream when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the replacement was reduced.</param>
    /// <returns>True when the file was replaced and opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryCreateOrReplace(string path, [NotNullWhen(true)] out Stream? stream, out PathDecision decision) =>
        TryReplace(path, refuseReduced: false, out stream, out decision);

    /// <summary>
    ///     Creates a folder, creating its missing parent folders, and throws when the scope refuses it; a folder that is
    ///     already there is a success.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryCreateFolder"/>. A creation whose folder was reached with reduced guarantees is refused with
    ///     <see cref="PathFault.NetworkRefused"/>, before anything is created, in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The folder as written.</param>
    /// <returns>True when the folder was created; false when a folder was already there and nothing was created.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown for an input fault, including <see cref="PathFault.Exists"/> for a name that holds a file or another
    ///     entry that is not a folder, or a link that does not lead to a folder.
    /// </exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including <see cref="PathFault.LinkRefused"/> for a link at the name in the block
    ///     mode, <see cref="PathFault.OutsideRoots"/> for a link whose target is outside the roots,
    ///     <see cref="PathFault.Denied"/> in a read-only scope or under a file root, and
    ///     <see cref="PathFault.NetworkRefused"/>, before anything is created, for a creation whose folder was reached
    ///     with reduced guarantees in a scope that reports race safety (use <see cref="TryCreateFolder"/>, which
    ///     reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when a folder on the way exists but is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool CreateFolder(string path) =>
        TryMakeFolder(path, RefusesUnreported, out var created, out var decision) ? created : throw decision.ToException();

    /// <summary>
    ///     Creates a folder, creating its missing parent folders, returning the decision instead of throwing for a
    ///     refusal; a folder that is already there is a success.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Every folder is created relative to the held, verified handle of its parent (never by full path), so a
    ///         folder on the way swapped for a link after it was checked redirects nothing, and the new folder is opened
    ///         from its parent as a walk opens it, so a link swapped in after the creation is never entered. A folder
    ///         that exists, whether a real folder or a link to a folder the scope allows, is a success that creates
    ///         nothing (<paramref name="created"/> is false), as for <see cref="Directory.CreateDirectory(string)"/>; a root
    ///         spelled directly is such a folder. With the default <see cref="Durability.Durable"/> the parent of every
    ///         folder created is flushed (on Linux and macOS), so the new names survive a power loss or an
    ///         operating-system crash; with <see cref="Durability.Relaxed"/> nothing is flushed.
    ///     </para>
    ///     <para>
    ///         A link at the name is decided by the link mode as a write decides it: refused with
    ///         <see cref="PathFault.LinkRefused"/> at Block, naming the link; at Within a link to a folder under a folder
    ///         root is a folder that exists and a link whose target is outside the roots is
    ///         <see cref="PathFault.OutsideRoots"/>; at Follow a link to a folder is a folder that exists. Nothing is
    ///         created through a link and no folder is created from a link's text: a link to a file, or a dangling link, is
    ///         <see cref="PathFault.Exists"/>. A file or any other entry at the name is <see cref="PathFault.Exists"/>.
    ///         A creation that ran with reduced guarantees is performed and marked here; <see cref="CreateFolder"/>, which
    ///         cannot report it, refuses it before any change in a scope that reports race safety.
    ///     </para>
    /// </remarks>
    /// <param name="path">The folder as written.</param>
    /// <param name="created">True when the folder was created; false when a folder was already there or the scope refused it.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the creation was reduced.</param>
    /// <returns>True when the folder exists after the call (created or already there); false when the scope refused it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryCreateFolder(string path, out bool created, out PathDecision decision) =>
        TryMakeFolder(path, refuseReduced: false, out created, out decision);

    /// <summary>
    ///     Moves or renames a file, a folder, or a link within the scope, and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryMove"/> for what is moved, replaced, and refused. A move whose folders were reached with
    ///     reduced guarantees is refused with <see cref="PathFault.NetworkRefused"/>, before anything is created or moved,
    ///     in a scope that reports race safety.
    /// </remarks>
    /// <param name="source">The entry to move as written.</param>
    /// <param name="destination">The new name as written.</param>
    /// <param name="overwrite">True to replace an existing file or link at the destination as a name; false (the default) to refuse an existing destination.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> or <paramref name="destination"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown for an input fault, including <see cref="PathFault.Exists"/> for a destination that exists and is not to
    ///     be replaced (see <see cref="TryMove"/>), <see cref="PathFault.Unsupported"/> for a folder moved into its own
    ///     subtree, and <see cref="PathFault.NotRegularFile"/> for a root or a folder that holds one.
    /// </exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including <see cref="PathFault.LinkRefused"/> for a link at the source or the
    ///     destination in the block mode, <see cref="PathFault.HardLinkRefused"/> for a hard-linked source, or one that
    ///     would be replaced, that the scope does not allow, <see cref="PathFault.MountCrossing"/> for a move between
    ///     mounted file systems, <see cref="PathFault.Denied"/> in a read-only scope or for an entry under a file root, and
    ///     <see cref="PathFault.NetworkRefused"/>, before anything is created or moved, for a move whose folders were reached
    ///     with reduced guarantees in a scope that reports race safety (use <see cref="TryMove"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the source does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">
    ///     Thrown for other operating-system errors, such as a file system without an exclusive rename or, on Windows, a
    ///     folder with handles open in its tree (a sharing violation).
    /// </exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public void Move(string source, string destination, bool overwrite = false)
    {
        if (!TryRelocate(source, destination, overwrite, RefusesUnreported, out var decision))
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Moves or renames a file, a folder, or a link within the scope, returning the decision instead of throwing for a
    ///     refusal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A move is an operation on names (decision C15): it never follows a link, at the source or at the
    ///         destination, and nothing is copied. A symbolic link or junction at the source is moved as the link and its
    ///         target is untouched, and a link at the destination is replaced as a name (never followed), when
    ///         <paramref name="overwrite"/> is set; the within and follow modes do not re-check a moved link's target at
    ///         move time (a link that stops resolving inside the roots is refused when it is next read). The block mode
    ///         never touches a link: a link at the source or the destination is refused with
    ///         <see cref="PathFault.LinkRefused"/>, naming it, and nothing is moved. The folders on the way are decided by
    ///         the link mode as for every walk; missing folders of the destination are created, but only once the move is
    ///         decided, so a move refused by a decision creates none (a failure of the rename itself can leave the folders
    ///         it created, as a write can).
    ///     </para>
    ///     <para>
    ///         An existing destination is replaced only when <paramref name="overwrite"/> is set and it is a file, or a
    ///         link name: it is then replaced as a name in one step, never written in place. Otherwise it is
    ///         <see cref="PathFault.Exists"/>, and so is a destination that is the source (the same entry, also under
    ///         another case, or a hard link of it). A folder never replaces an existing entry and nothing replaces a folder,
    ///         even with <paramref name="overwrite"/>; a link to a folder is a link name and is replaced as one. A hard-linked file, as
    ///         the source or as the destination to replace, is refused with <see cref="PathFault.HardLinkRefused"/> in the
    ///         contained modes unless <see cref="ScopeOptions.AllowHardLinks"/> is set, and then only that name is moved or
    ///         replaced (the other names keep their content). A move between mounted file systems is refused with
    ///         <see cref="PathFault.MountCrossing"/> and never copied. A root, a folder that holds a root, and a folder
    ///         moved into itself are refused (<see cref="PathFault.NotRegularFile"/>, <see cref="PathFault.Unsupported"/>),
    ///         decided by identity and never by path text; a read-only scope refuses every move
    ///         (<see cref="PathFault.Denied"/>), as does an entry under a file root.
    ///     </para>
    ///     <para>
    ///         The name is moved with one operation relative to the held, verified folders of both ends (a rename that
    ///         does not replace where it is not meant to: <c>renameat2</c> with <c>RENAME_NOREPLACE</c> on Linux,
    ///         <c>renameatx_np</c> with <c>RENAME_EXCL</c> on macOS, <c>FileRenameInformationEx</c> on Windows), so a
    ///         folder swapped for a link after it was checked redirects nothing and a destination created in between is
    ///         never overwritten; where the operating system cannot do that the move fails and nothing is moved. With the
    ///         default <see cref="Durability.Durable"/> both folders are flushed (on Linux and macOS). A move that ran with
    ///         reduced guarantees is performed and marked here; <see cref="Move"/>, which cannot report it, refuses it
    ///         before anything is created or moved in a scope that reports race safety.
    ///     </para>
    /// </remarks>
    /// <param name="source">The entry to move as written.</param>
    /// <param name="destination">The new name as written.</param>
    /// <param name="overwrite">True to replace an existing file or link at the destination as a name.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the move was reduced.</param>
    /// <returns>True when the entry was moved.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> or <paramref name="destination"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryMove(string source, string destination, bool overwrite, out PathDecision decision) =>
        TryRelocate(source, destination, overwrite, refuseReduced: false, out decision);

    /// <summary>
    ///     Deletes one file or link and throws when the scope refuses it.
    /// </summary>
    /// <remarks>See <see cref="TryDelete"/> for what is removed and refused at each link mode.</remarks>
    /// <param name="path">The entry as written.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal, including a folder (<see cref="PathFault.NotRegularFile"/>), a link at the name
    ///     in the block mode (<see cref="PathFault.LinkRefused"/>), a hard-linked file the scope does not allow
    ///     (<see cref="PathFault.HardLinkRefused"/>), and
    ///     <see cref="PathFault.NetworkRefused"/>, before anything is removed, for a deletion whose folder was reached with
    ///     reduced guarantees in a scope that reports race safety (use <see cref="TryDelete"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors, such as a sharing violation.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public void Delete(string path)
    {
        if (!TryRemove(path, RefusesUnreported, out var decision))
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Deletes one file or link, returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     The name is removed relative to its verified folder without following it, and the name is decided first (the
    ///     owner rules of decision C14): a link is removed as the link and its target is kept in the within and follow
    ///     modes, and refused with <see cref="PathFault.LinkRefused"/>, kept, in the block mode, which never touches a
    ///     link; a hard-linked file is refused with <see cref="PathFault.HardLinkRefused"/> in the contained modes unless
    ///     <see cref="ScopeOptions.AllowHardLinks"/> is set, and then only that name is removed (the other names keep the
    ///     content). A folder is refused (use
    ///     <see cref="DeleteEmptyFolder"/> for an empty folder and <see cref="DeleteTree"/> for a tree), and so is the
    ///     file of a file root, however it is reached (a folder root that holds it, or a hard-link name), with
    ///     <see cref="PathFault.Denied"/>: no operation of a scope deletes a root's file (decision C16). A deletion that ran with
    ///     reduced guarantees is performed and marked here; <see cref="Delete"/>, which cannot report it, refuses it before
    ///     anything is removed in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The entry as written.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the deletion was reduced.</param>
    /// <returns>True when the entry was deleted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryDelete(string path, out PathDecision decision) => TryRemove(path, refuseReduced: false, out decision);

    /// <summary>
    ///     Deletes one empty folder, never a link and never a folder with entries, and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryDeleteEmptyFolder"/>. A deletion whose folder was reached with reduced guarantees is refused
    ///     with <see cref="PathFault.NetworkRefused"/>, before anything is removed, in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The folder as written.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal: <see cref="PathFault.NotEmpty"/> for a folder that has entries,
    ///     <see cref="PathFault.LinkRefused"/> for a symbolic link or junction at the name (in every mode; the link is
    ///     kept), <see cref="PathFault.NotRegularFile"/> for a root, <see cref="PathFault.Denied"/> in a read-only scope,
    ///     <see cref="PathFault.OutsideRoots"/>, a link refused on the way, and <see cref="PathFault.NetworkRefused"/>,
    ///     before anything is removed, for a deletion whose folder was reached with reduced guarantees in a scope that
    ///     reports race safety (use <see cref="TryDeleteEmptyFolder"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the folder does not exist or the name is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors, such as a sharing violation.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public void DeleteEmptyFolder(string path)
    {
        if (!TryRemoveEmptyFolder(path, RefusesUnreported, out var decision))
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Deletes one empty folder, never a link and never a folder with entries, returning the decision instead of
    ///     throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The safe non-recursive deletion of a folder, alongside <see cref="Delete"/> (one file or link) and
    ///         <see cref="DeleteTree"/> (a folder with everything in it). The folder that holds the name is reached through
    ///         the held, verified parent handle, never by full path, and the name is removed relative to it only if it is a
    ///         real folder (not a symbolic link, junction, or other name-surrogate reparse point) with no entries at the
    ///         moment of removal, decided by the operating system on the entry itself (<c>unlinkat</c> with
    ///         <c>AT_REMOVEDIR</c> on Linux and macOS; the deletion disposition of a handle opened on the entry without
    ///         following it on Windows), so a folder that gains an entry or is swapped for a link concurrently is never
    ///         removed.
    ///     </para>
    ///     <para>
    ///         A link at the name is refused with <see cref="PathFault.LinkRefused"/> in every link mode, and is never
    ///         followed or removed (use <see cref="Delete"/>, in the within or follow mode, to remove the link itself). A folder with entries is refused
    ///         with <see cref="PathFault.NotEmpty"/>; a missing name or a name that is not a folder with
    ///         <see cref="PathFault.NotFound"/>; a root with <see cref="PathFault.NotRegularFile"/>. Otherwise the
    ///         refusals are those of <see cref="TryDelete"/>: a read-only scope, the lexical rules, the roots, and the link
    ///         mode for the folders on the way. A deletion that ran with reduced guarantees (the name-based fallback, or a
    ///         folder not on a known local file system) is performed and marked here; <see cref="DeleteEmptyFolder"/>,
    ///         which cannot report it, refuses it before anything is removed in a scope that reports race safety.
    ///     </para>
    /// </remarks>
    /// <param name="path">The folder as written.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the deletion was reduced.</param>
    /// <returns>True when the folder was deleted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">
    ///     Thrown for operating-system errors that are not decisions, such as a sharing violation (on Windows, a folder
    ///     another process holds open without sharing deletion) or a mount point on Linux and macOS.
    /// </exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryDeleteEmptyFolder(string path, out PathDecision decision) =>
        TryRemoveEmptyFolder(path, refuseReduced: false, out decision);

    /// <summary>
    ///     Deletes one regular file only when an inspection of the opened file accepts it, deleting that same file, and
    ///     throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryDeleteIf"/>. An operation that ran with reduced guarantees is refused with
    ///     <see cref="PathFault.NetworkRefused"/> before the predicate runs, in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The file as written.</param>
    /// <param name="predicate">
    ///     The inspection: it receives a read-only, seekable stream over the opened file, positioned at the start and valid
    ///     only during the call, and returns true to delete the file or false to keep it. Must not be null.
    /// </param>
    /// <returns>True when the file was deleted; false when the predicate declined it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="predicate"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal: <see cref="PathFault.Changed"/> for a file changed or replaced during the
    ///     inspection (nothing deleted), <see cref="PathFault.LinkRefused"/> for a symbolic link or junction at the name
    ///     (in every mode), <see cref="PathFault.NotRegularFile"/> for a folder or special file,
    ///     <see cref="PathFault.HardLinkRefused"/>, <see cref="PathFault.Denied"/> in a read-only scope,
    ///     <see cref="PathFault.OutsideRoots"/>, and <see cref="PathFault.NetworkRefused"/>, before the predicate runs,
    ///     for an operation that ran with reduced guarantees in a scope that reports race safety (use
    ///     <see cref="TryDeleteIf"/>, which reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies opening or deleting the file.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors, such as a sharing violation.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool DeleteIf(string path, Func<Stream, bool> predicate) =>
        TryRemoveIf(path, predicate, RefusesUnreported, out var deleted, out var decision) ? deleted : throw decision.ToException();

    /// <summary>
    ///     Deletes one regular file only when an inspection of the opened file accepts it, deleting that same file,
    ///     returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         An inspect-then-delete callback bound to the inspected file, for a tool that must delete a file only when
    ///         its content is what the tool expects (for example a generated file whose hash it recorded). The folder that
    ///         holds the name is reached through the held, verified parent handle, never by full path; the name is opened
    ///         relative to it without following a link and decided on the opened handle as a read is: it must be a regular
    ///         file, not a symbolic link or junction (refused with <see cref="PathFault.LinkRefused"/> in every mode,
    ///         never followed or removed), and in the contained modes a file with more than one hard link is refused with
    ///         <see cref="PathFault.HardLinkRefused"/> unless <see cref="ScopeOptions.AllowHardLinks"/> is set (then, and in
    ///         the follow mode, only the name is removed and the other links keep the file).
    ///     </para>
    ///     <para>
    ///         <paramref name="predicate"/> receives a read-only, seekable <see cref="Stream"/> over the opened file,
    ///         positioned at the start. It is valid only during the call: it is disposed when the predicate returns, and
    ///         any later use throws <see cref="ObjectDisposedException"/> (disposing it in the predicate is harmless).
    ///         Writing throws <see cref="NotSupportedException"/>. When the predicate returns true the file it inspected
    ///         is deleted; when it returns false nothing is changed; when it throws, the exception propagates and nothing
    ///         is deleted.
    ///     </para>
    ///     <para>
    ///         On Windows the file is held, from the open to the deletion, with read and delete access sharing reading
    ///         only: nobody can write, rename, or delete it while the predicate runs, and the deletion is set on that same
    ///         handle, so there is no window. A file another process already holds open for writing, or without sharing
    ///         deletion, fails with a sharing violation (an <see cref="IOException"/>, error 32), and while it is held
    ///         another process can read it only when its share mode includes <see cref="FileShare.Delete"/>. On Linux and
    ///         macOS a file changed during the predicate (size, modification or change time, link count) is refused with
    ///         <see cref="PathFault.Changed"/>, and so is a name that no longer holds the inspected file, unchanged,
    ///         immediately before it is removed; nothing is deleted then. The remaining window between that last check and
    ///         the removal is a correctness residual, not a security one (threat model R23): a concurrent writer that
    ///         replaces the file at that instant can lose its new file. A process that already has the file open can keep
    ///         writing to it after it is deleted.
    ///     </para>
    ///     <para>
    ///         Otherwise the refusals are those of <see cref="TryDelete"/>: a read-only scope, the lexical rules, the
    ///         roots, and the link mode for the folders on the way. An operation that ran with reduced guarantees (the
    ///         name-based fallback, which checks and deletes by name, or a folder not on a known local file system) is
    ///         performed and marked here; <see cref="DeleteIf"/>, which cannot report it, refuses it before the predicate
    ///         runs in a scope that reports race safety.
    ///     </para>
    /// </remarks>
    /// <param name="path">The file as written.</param>
    /// <param name="predicate">The inspection: true to delete the file, false to keep it. Must not be null.</param>
    /// <param name="deleted">True when the file was deleted; false when the predicate declined it or the operation was refused.</param>
    /// <param name="decision">
    ///     The allowed decision when the file was inspected (marked <see cref="PathDecision.ReducedGuarantees"/> when the
    ///     operation was reduced), or the refusal.
    /// </param>
    /// <returns>True when the file was inspected and <paramref name="deleted"/> holds the outcome; false when refused.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="predicate"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies opening or deleting the file.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions, such as a sharing violation.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryDeleteIf(string path, Func<Stream, bool> predicate, out bool deleted, out PathDecision decision) =>
        TryRemoveIf(path, predicate, refuseReduced: false, out deleted, out decision);

    /// <summary>
    ///     Deletes a file, a link, or a folder with everything in it, without following links, and throws when the scope
    ///     refuses it.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryDeleteTree"/>. A deletion that ran with reduced guarantees is refused with
    ///     <see cref="PathFault.NetworkRefused"/>, before anything is removed, in a scope that reports race safety.
    /// </remarks>
    /// <param name="path">The entry as written.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal (read-only scope, outside the roots, another mounted file system, a root or a
    ///     folder that holds one as <see cref="PathFault.NotRegularFile"/>, the file of a file root as
    ///     <see cref="PathFault.Denied"/>, and, at <see cref="LinkMode.Block"/>, a link at the path or anywhere inside the
    ///     tree as <see cref="PathFault.LinkRefused"/>).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a deletion.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors, such as a sharing violation.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public void DeleteTree(string path)
    {
        if (!TryRemoveTree(path, RefusesUnreported, out var decision))
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Deletes a file, a link, or a folder with everything in it, without following links, returning the decision
    ///     instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The tree is deleted depth-first relative to open folder handles. At <see cref="LinkMode.Within"/> and
    ///         <see cref="LinkMode.Follow"/> a symbolic link or junction inside the tree (or at its root) is removed as the
    ///         link: its target is never listed, entered, or deleted, which <see cref="Directory.Delete(string, bool)"/>
    ///         cannot promise on Windows. At <see cref="LinkMode.Block"/>, which never touches a link, a tree that holds a
    ///         link anywhere inside it, at any depth, and a path that is itself a link are refused with
    ///         <see cref="PathFault.LinkRefused"/> (decision C18), before anything is removed, so nothing is deleted and no
    ///         target is touched; the link is named in the message and the fix is to remove it by other means or to use a
    ///         scope at a lower level. A read-only file is removed too on
    ///         Windows. A folder on another mounted file system than its parent is never entered and is refused with
    ///         <see cref="PathFault.MountCrossing"/>. A missing entry inside the tree is not an error, so two concurrent
    ///         deletions do not fail each other; a missing path itself is <see cref="PathFault.NotFound"/>.
    ///     </para>
    ///     <para>
    ///         A refusal or an operating-system error part way leaves the entries already removed removed. In the
    ///         contained modes the path must be below a root (a root itself is refused), and a read-only scope refuses it.
    ///         <see cref="Delete"/> removes one file or link and refuses a folder.
    ///     </para>
    ///     <para>
    ///         No operation of a scope destroys a root (decision C16): a root, a folder that holds a root (a nested
    ///         folder root anywhere below it, or the folder that holds the file of a file root), and the file of a file
    ///         root are never deleted, decided by file identity and never by path text, and before anything is removed. A
    ///         root or a folder that holds one is refused with <see cref="PathFault.NotRegularFile"/>, the file of a file
    ///         root with <see cref="PathFault.Denied"/>, the faults <see cref="Move"/> uses for the same entries, and
    ///         nothing is deleted first. The follow mode holds no roots, so it is unchanged.
    ///     </para>
    /// </remarks>
    /// <param name="path">The entry as written.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the deletion was reduced.</param>
    /// <returns>True when the entry is gone.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryDeleteTree(string path, out PathDecision decision) => TryRemoveTree(path, refuseReduced: false, out decision);

    /// <summary>
    ///     Decides whether a single name is exactly a temporary name that FileScope's atomic writes create.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Every write that replaces a destination (<see cref="WriteFile"/>, <see cref="WriteAllText"/>,
    ///         <see cref="Write"/>, <see cref="OpenWriteAtomic"/>, <see cref="CreateOrReplace"/>, and their <c>Try</c>
    ///         forms) first creates a temporary file in the destination's folder named <c>.fs-</c>, then exactly 12
    ///         lowercase hexadecimal digits (<c>0-9</c>, <c>a-f</c>), then <c>.tmp</c>, for example
    ///         <c>.fs-0123456789ab.tmp</c>. A run killed before the replacement can leave such a file behind. This pattern
    ///         is a stable contract from 0.2.0: it is never changed in a minor or patch version, so a tool may filter its
    ///         own listings (for example to keep the leftovers out of a glob or an archive) with this predicate and remove
    ///         them with <see cref="DeleteStaleTemporaries"/>.
    ///     </para>
    ///     <para>
    ///         The comparison is ordinal and case-sensitive on the whole name: a name with another case, length, or
    ///         character, or a path with a separator, is false. Static, pure, and thread-safe; it needs no scope.
    ///     </para>
    /// </remarks>
    /// <param name="name">A single name, not a path. Must not be null.</param>
    /// <returns>True when the name matches the temporary-name pattern exactly.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null.</exception>
    public static bool IsTemporaryName(string name) => OutputWriter.IsTemporaryName(name);

    /// <summary>
    ///     Removes the temporary files that atomic writes left behind in one folder, when they are at least a minimum age,
    ///     and throws when the scope refuses it.
    /// </summary>
    /// <remarks>
    ///     See <see cref="TryDeleteStaleTemporaries"/>. A cleanup that would run with reduced guarantees is refused with
    ///     <see cref="PathFault.NetworkRefused"/>, before anything is removed, in a scope that reports race safety.
    /// </remarks>
    /// <param name="folder">The folder as written; only its direct entries are considered.</param>
    /// <param name="minimumAge">
    ///     How long ago a temporary file must have been written last to be removed; zero or more. Zero considers every
    ///     temporary file not dated in the future, including one a concurrent write is still filling (see
    ///     <see cref="TryDeleteStaleTemporaries"/> for what happens to it on each platform).
    /// </param>
    /// <returns>The number of temporary files removed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folder"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="minimumAge"/> is negative, before any I/O.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">
    ///     Thrown for an access refusal: <see cref="PathFault.Denied"/> in a read-only scope,
    ///     <see cref="PathFault.OutsideRoots"/>, <see cref="PathFault.LinkRefused"/> for a link the link mode refuses on
    ///     the way, and <see cref="PathFault.NetworkRefused"/>, before anything is removed, for a cleanup that would run
    ///     with reduced guarantees in a scope that reports race safety (use <see cref="TryDeleteStaleTemporaries"/>, which
    ///     reports it).
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the folder does not exist or is not a folder.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies reaching or listing the folder.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public int DeleteStaleTemporaries(string folder, TimeSpan minimumAge) =>
        TryRemoveStale(folder, minimumAge, RefusesUnreported, out var deleted, out var decision) ? deleted : throw decision.ToException();

    /// <summary>
    ///     Removes the temporary files that atomic writes left behind in one folder, when they are at least a minimum age,
    ///     returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The cleanup for the leftovers of a write killed before its commit (see <see cref="IsTemporaryName"/>). The
    ///         folder is reached through the held, verified handles of the scope exactly as any other operation reaches a
    ///         path, never by full path, so the roots, the link mode, and the read-only rule apply to it as to
    ///         <see cref="Delete"/>. Only its direct entries are considered (never a subfolder), and an entry is removed
    ///         only when its name matches the temporary-name pattern exactly, it is a regular file (never a symbolic link,
    ///         junction, or folder, which are never followed), it is decided on its opened handle as a metadata query is
    ///         (in the contained modes a file with more than one hard link is skipped unless
    ///         <see cref="ScopeOptions.AllowHardLinks"/> is set, and an entry on another mount or a file system that is not
    ///         local without the opt-in is skipped), and its last write time is at least <paramref name="minimumAge"/>
    ///         ago (a time in the future is never old enough). Each one is removed relative to the folder handle, only
    ///         while its name still holds the regular file that was decided on; any other entry is left as it is.
    ///     </para>
    ///     <para>
    ///         Choose an age longer than any write may take: a zero or small age reaches the in-flight temporary file of a
    ///         concurrent writer. On Windows the writer holds it open without delete sharing, so it is kept and the
    ///         writer's commit succeeds. On Linux and macOS it is removed, and the writer's commit then fails with an
    ///         <see cref="IOException"/> while its destination is kept. The age is the file's own last write time, which
    ///         anyone who may write the file can set; such a person may already delete it, so a forged age gains nothing
    ///         (threat model R24). Entries removed before an operating-system error stay removed.
    ///     </para>
    ///     <para>
    ///         A refusal that concerns a single entry skips that entry and the cleanup continues: a file the operating
    ///         system does not let the process open, read the metadata of, or remove (for example a file another user
    ///         owns in a sticky folder, or a file the process may not read on Linux and macOS), a file another handle
    ///         holds open without delete sharing on Windows, and an entry that vanished meanwhile. The count includes
    ///         only the files actually removed. A refusal of the folder itself, reaching or listing it, still refuses or
    ///         throws. Because each refused entry is skipped, a folder whose entries the process may not delete (for
    ///         example one without write or search permission on Linux and macOS, or with an ACL denying deletion on
    ///         Windows) leaves them all in place and the cleanup succeeds with 0 removed rather than failing.
    ///     </para>
    ///     <para>
    ///         A cleanup that ran with reduced guarantees (the name-based fallback, or a folder or file not on a known
    ///         local file system) is performed and marked here; <see cref="DeleteStaleTemporaries"/>, which cannot report
    ///         it, refuses it before anything is removed in a scope that reports race safety.
    ///     </para>
    /// </remarks>
    /// <param name="folder">The folder as written; only its direct entries are considered.</param>
    /// <param name="minimumAge">How long ago a temporary file must have been written last to be removed; zero or more.</param>
    /// <param name="deleted">The number of temporary files removed; zero when refused.</param>
    /// <param name="decision">The decision, marked <see cref="PathDecision.ReducedGuarantees"/> when the cleanup was reduced.</param>
    /// <returns>True when the folder was cleaned up (even when nothing was old enough); false when refused.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folder"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="minimumAge"/> is negative, before any I/O.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies reaching or listing the folder.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public bool TryDeleteStaleTemporaries(string folder, TimeSpan minimumAge, out int deleted, out PathDecision decision) =>
        TryRemoveStale(folder, minimumAge, refuseReduced: false, out deleted, out decision);

    /// <summary>
    ///     Selects the files a pattern list matches, walking the folder tree through the scope, and reports everything it
    ///     could not do instead of throwing.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Every pattern is resolved against <see cref="BaseDirectory"/>. A wildcard-free pattern names one path, which
    ///         is opened through the scope; a missing one is listed in <see cref="GlobResult.MissingLiterals"/>. A wildcard
    ///         pattern is walked from its literal base, which is entered even when it is a link, subject to the link mode.
    ///         Below the base the walk lists each folder through its held handle and opens each name relative to it without
    ///         following, so a folder swapped for a link during the walk is never entered as a folder; links found while
    ///         walking are entered only with <see cref="GlobOptions.FollowLinks"/> or when a pattern spells their name, and
    ///         only as the link mode allows (followed, under a root in the within mode, refused in the block mode). No
    ///         folder is entered twice, and folders that no pattern can match below, or that an exclusion removes whole,
    ///         are never listed.
    ///     </para>
    ///     <para>
    ///         In the within and block modes every selected file is opened and decided on its handle like a read: a file
    ///         with more than one hard link is refused with <see cref="PathFault.HardLinkRefused"/> unless
    ///         <see cref="ScopeOptions.AllowHardLinks"/> is set, and an entry not on a known local file system with
    ///         <see cref="PathFault.NetworkRefused"/> unless reduced guarantees were accepted, in which case
    ///         <see cref="GlobResult.ReducedGuarantees"/> is set. Every refusal, unreadable folder, link not entered, folder
    ///         already visited or beyond <see cref="GlobOptions.MaxDepth"/>, and pattern without a match is a
    ///         <see cref="PathDiagnostic"/>, so the call never throws for a refusal and never returns silently fewer files.
    ///     </para>
    /// </remarks>
    /// <param name="patterns">The ordered patterns ('!' excludes) and ignore patterns. Must not be null.</param>
    /// <param name="options">The options, or <see langword="null"/> for <see cref="GlobOptions.Default"/>.</param>
    /// <returns>The matches in ordinal order of their path relative to the base folder, with counts and diagnostics.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="patterns"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidPattern"/> when <see cref="GlobOptions.Braces"/> makes a pattern invalid
    ///     (too many alternatives, or alternatives that change its root).
    /// </exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    public GlobResult Glob(PatternList patterns, GlobOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ThrowIfDisposed();
        return GlobEnumerator.Run(patterns, options ?? GlobOptions.Default, _walker);
    }

    /// <summary>
    ///     Closes the held root handles. Operations after disposal throw <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _roots.Dispose();
        }
    }

    /// <summary>
    ///     Opens a regular file for a form whose result cannot carry the reduced flag, refusing a reduced open in a scope
    ///     that reports race safety.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The opened file, not reduced unless the scope reports no race safety; the caller disposes it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal, including an unreported reduced open.</exception>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private ScopedFile OpenForPlainResult(string path)
    {
        if (!TryOpenRead(path, out var file, out var decision))
        {
            throw decision.ToException();
        }

        // Close the file before any content is read: the plain result could not tell the caller about the reduction
        if (file.ReducedGuarantees && RefusesUnreported)
        {
            file.Dispose();
            throw PathDecision.RefuseUnreported(path).ToException();
        }

        return file;
    }

    /// <summary>
    ///     Reads an opened file to its end and closes it.
    /// </summary>
    /// <param name="file">The opened file, disposed by this method.</param>
    /// <returns>The content.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors while reading.</exception>
    private static byte[] ReadBytes(ScopedFile file)
    {
        // Read to the end of the opened handle: the length may have changed since the open
        using (file)
        using (var buffer = new MemoryStream())
        {
            file.Stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    /// <summary>
    ///     Reads an opened file to its end as text and closes it.
    /// </summary>
    /// <param name="file">The opened file, disposed by this method.</param>
    /// <returns>The text.</returns>
    /// <exception cref="IOException">Thrown for operating-system errors while reading.</exception>
    private static string ReadText(ScopedFile file)
    {
        // The same decoding as File.ReadAllText: UTF-8, or the encoding a byte-order mark names
        using (file)
        using (var reader = new StreamReader(file.Stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            return reader.ReadToEnd();
        }
    }

    /// <summary>
    ///     Writes an output file atomically, returning the decision.
    /// </summary>
    /// <param name="path">The destination as written.</param>
    /// <param name="content">The complete content.</param>
    /// <param name="refuseReduced">True to refuse, before any change, a write whose folder was reached with reduced guarantees.</param>
    /// <param name="decision">The decision, marked reduced when the write was reduced.</param>
    /// <returns>True when the file was written.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryWrite(string path, ReadOnlySpan<byte> content, bool refuseReduced, out PathDecision decision)
    {
        decision = CheckChange(path);
        if (decision.IsAllowed)
        {
            decision = _writer.WriteFile(path, content, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Creates a new file exclusively, returning the decision.
    /// </summary>
    /// <param name="path">The new file as written.</param>
    /// <param name="refuseReduced">True to refuse, before any change, a creation whose folder was reached with reduced guarantees.</param>
    /// <param name="stream">The write stream when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked reduced when the creation was reduced.</param>
    /// <returns>True when the file was created.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryCreate(string path, bool refuseReduced, [NotNullWhen(true)] out Stream? stream, out PathDecision decision)
    {
        decision = CheckChange(path);
        stream = null;
        if (decision.IsAllowed)
        {
            (stream, decision) = _writer.CreateNew(path, refuseReduced);
        }

        return decision.IsAllowed && stream is not null;
    }

    /// <summary>
    ///     Replaces a file with a new, empty one at open time, returning the decision.
    /// </summary>
    /// <param name="path">The destination as written.</param>
    /// <param name="refuseReduced">True to refuse, before any change, a replacement whose folder was reached with reduced guarantees.</param>
    /// <param name="stream">The write stream when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked reduced when the replacement was reduced.</param>
    /// <returns>True when the file was replaced and opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryReplace(string path, bool refuseReduced, [NotNullWhen(true)] out Stream? stream, out PathDecision decision)
    {
        decision = CheckChange(path);
        stream = null;
        if (decision.IsAllowed)
        {
            (stream, decision) = _writer.OpenReplace(path, refuseReduced);
        }

        return decision.IsAllowed && stream is not null;
    }

    /// <summary>
    ///     Creates a folder, returning the decision.
    /// </summary>
    /// <param name="path">The folder as written.</param>
    /// <param name="refuseReduced">True to refuse, before any change, a creation whose folder was reached with reduced guarantees.</param>
    /// <param name="created">True when the folder was created.</param>
    /// <param name="decision">The decision, marked reduced when the creation was reduced.</param>
    /// <returns>True when the folder exists after the call.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryMakeFolder(string path, bool refuseReduced, out bool created, out PathDecision decision)
    {
        created = false;
        decision = CheckChange(path);
        if (decision.IsAllowed)
        {
            (created, decision) = _writer.CreateFolder(path, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Moves an entry, returning the decision.
    /// </summary>
    /// <param name="source">The entry to move as written.</param>
    /// <param name="destination">The new name as written.</param>
    /// <param name="overwrite">True to replace an existing file or link at the destination as a name.</param>
    /// <param name="refuseReduced">True to refuse, before anything is created or moved, a move whose folders were reached with reduced guarantees.</param>
    /// <param name="decision">The decision, marked reduced when the move was reduced.</param>
    /// <returns>True when the entry was moved.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> or <paramref name="destination"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryRelocate(string source, string destination, bool overwrite, bool refuseReduced, out PathDecision decision)
    {
        // Both paths are checked before either is walked: the arguments and the read-only scope, source first
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        decision = CheckChange(source);
        if (decision.IsAllowed)
        {
            decision = CheckChange(destination);
        }

        if (decision.IsAllowed)
        {
            decision = _writer.Move(source, destination, overwrite, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Deletes one file or link, returning the decision.
    /// </summary>
    /// <param name="path">The entry as written.</param>
    /// <param name="refuseReduced">True to refuse, before anything is removed, a deletion whose folder was reached with reduced guarantees.</param>
    /// <param name="decision">The decision, marked reduced when the deletion was reduced.</param>
    /// <returns>True when the entry was deleted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryRemove(string path, bool refuseReduced, out PathDecision decision)
    {
        decision = CheckChange(path);
        if (decision.IsAllowed)
        {
            decision = _writer.Delete(path, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Deletes one empty folder, returning the decision.
    /// </summary>
    /// <param name="path">The folder as written.</param>
    /// <param name="refuseReduced">True to refuse, before anything is removed, a deletion whose folder was reached with reduced guarantees.</param>
    /// <param name="decision">The decision, marked reduced when the deletion was reduced.</param>
    /// <returns>True when the folder was deleted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryRemoveEmptyFolder(string path, bool refuseReduced, out PathDecision decision)
    {
        decision = CheckChange(path);
        if (decision.IsAllowed)
        {
            decision = _writer.DeleteEmptyFolder(path, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Deletes one regular file when the inspection of the opened file accepts it, returning the decision.
    /// </summary>
    /// <param name="path">The file as written.</param>
    /// <param name="predicate">The inspection.</param>
    /// <param name="refuseReduced">True to refuse, before the predicate runs, an operation that ran with reduced guarantees.</param>
    /// <param name="deleted">True when the file was deleted.</param>
    /// <param name="decision">The decision, marked reduced when the operation was reduced.</param>
    /// <returns>True when the file was inspected.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="predicate"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies opening or deleting the file.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryRemoveIf(string path, Func<Stream, bool> predicate, bool refuseReduced, out bool deleted, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        deleted = false;
        decision = CheckChange(path);
        if (decision.IsAllowed)
        {
            (deleted, decision) = _writer.DeleteIf(path, predicate, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Removes stale temporary files from one folder, returning the decision.
    /// </summary>
    /// <param name="folder">The folder as written.</param>
    /// <param name="minimumAge">The age a temporary file must have reached; zero or more.</param>
    /// <param name="refuseReduced">True to refuse, before anything is removed, a cleanup that would run with reduced guarantees.</param>
    /// <param name="deleted">The number of files removed.</param>
    /// <param name="decision">The decision, marked reduced when the cleanup was reduced.</param>
    /// <returns>True when the folder was cleaned up.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folder"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="minimumAge"/> is negative.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryRemoveStale(string folder, TimeSpan minimumAge, bool refuseReduced, out int deleted, out PathDecision decision)
    {
        // A negative age is a caller error, refused before any I/O and before the scope's own decisions
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumAge, TimeSpan.Zero);
        deleted = 0;
        decision = CheckChange(folder);
        if (decision.IsAllowed)
        {
            (deleted, decision) = _writer.DeleteStaleTemporaries(folder, minimumAge, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Answers an existence question from the metadata query, returning the decision for a refusal.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <param name="matches">Decides from the kind of an existing entry whether the question's answer is true.</param>
    /// <param name="exists">The answer; false when the question was not answered.</param>
    /// <param name="decision">The allowed decision (marked reduced when the query was reduced) or the refusal.</param>
    /// <returns>True when the question was answered; false when the path was refused.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryExistsKind(string path, Func<EntryKind?, bool> matches, out bool exists, out PathDecision decision)
    {
        if (TryGetInfo(path, out var info, out decision))
        {
            exists = matches(info.Kind);
            return true;
        }

        // A missing entry is an answer, not a refusal; it keeps the reduced marker of the folder where it is missing
        if (decision.Fault == PathFault.NotFound)
        {
            var reduced = TryGetRealPath(path, out _, out var located) && located.ReducedGuarantees;
            exists = false;
            decision = PathDecision.Allow(path).WithReducedGuarantees(reduced);
            return true;
        }

        exists = false;
        return false;
    }

    /// <summary>
    ///     Finds the kind of the entry at a path, or nothing when it does not exist, for the existence checks.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The kind of the entry; <see langword="null"/> when it does not exist.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an input fault.</exception>
    /// <exception cref="PathAccessException">Thrown for an access refusal other than a missing entry.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private EntryKind? KindOfExisting(string path)
    {
        if (TryGetInfo(path, out var info, out var decision))
        {
            // An answer that would hide a reduced guarantee is refused, as by every form that cannot report it
            if (info.ReducedGuarantees && RefusesUnreported)
            {
                throw PathDecision.RefuseUnreported(path).ToException();
            }

            return info.Kind;
        }

        return decision.Fault == PathFault.NotFound ? null : throw decision.ToException();
    }

    /// <summary>
    ///     Opens a streaming atomic write, returning the decision.
    /// </summary>
    /// <param name="path">The destination as written.</param>
    /// <param name="refuseReduced">True to refuse, before any change, a write whose folder was reached with reduced guarantees.</param>
    /// <param name="stream">The write stream when allowed; otherwise <see langword="null"/>.</param>
    /// <param name="decision">The decision, marked reduced when the open was reduced.</param>
    /// <returns>True when the stream was opened.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryOpenAtomic(string path, bool refuseReduced, [NotNullWhen(true)] out AtomicWriteStream? stream, out PathDecision decision)
    {
        decision = CheckChange(path);
        stream = null;
        if (decision.IsAllowed)
        {
            (stream, decision) = _writer.OpenWriteAtomic(path, refuseReduced);
        }

        return decision.IsAllowed && stream is not null;
    }

    /// <summary>
    ///     Writes an output file atomically through a callback, returning the decision.
    /// </summary>
    /// <param name="path">The destination as written.</param>
    /// <param name="write">The callback that writes the content.</param>
    /// <param name="refuseReduced">True to refuse, before any change, a write whose folder was reached with reduced guarantees.</param>
    /// <param name="decision">The decision, marked reduced when the write was reduced.</param>
    /// <returns>True when the file was written.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="write"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a step.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryWriteStream(string path, Action<Stream> write, bool refuseReduced, out PathDecision decision)
    {
        ArgumentNullException.ThrowIfNull(write);
        if (!TryOpenAtomic(path, refuseReduced, out var stream, out decision))
        {
            return false;
        }

        // A callback that throws leaves the stream uncommitted, so disposing it discards the temporary file
        using (stream)
        {
            write(stream);
            var published = stream.TryCommit();
            if (!published.IsAllowed)
            {
                decision = published;
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Deletes a tree, returning the decision.
    /// </summary>
    /// <param name="path">The entry as written.</param>
    /// <param name="refuseReduced">True to refuse, before anything is removed, a deletion whose folder was reached with reduced guarantees.</param>
    /// <param name="decision">The decision, marked reduced when the deletion was reduced.</param>
    /// <returns>True when the entry is gone.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies a deletion.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors that are not decisions.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private bool TryRemoveTree(string path, bool refuseReduced, out PathDecision decision)
    {
        decision = CheckChange(path);
        if (decision.IsAllowed)
        {
            decision = _deleter.DeleteTree(path, refuseReduced);
        }

        return decision.IsAllowed;
    }

    /// <summary>
    ///     Makes the lexical and access-rule decision for a change, before any I/O.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>Refused for a read-only scope (after the lexical decision); allowed otherwise.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private PathDecision CheckChange(string path) =>
        IsReadOnly ? Check(path, ScopeAccess.Write) : CheckOpen(path);

    /// <summary>
    ///     Validates the arguments of an operation that makes its lexical decision itself.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>An allowed decision.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private PathDecision CheckOpen(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfDisposed();
        return PathDecision.Allow(path);
    }

    /// <summary>
    ///     Returns the final path of an opened entry: its real path, or in the follow mode the resolved path when the
    ///     platform reports none.
    /// </summary>
    /// <param name="result">The allowed walk result.</param>
    /// <param name="path">The path as written.</param>
    /// <returns>The final path.</returns>
    private string FinalPathOf(WalkResult result, string path) =>
        result.RealPath ?? FsPath.Resolve(_roots.BaseDirectory, path, _roots.Rules).Text;

    /// <summary>
    ///     Throws when the scope was disposed, because its root handles are closed.
    /// </summary>
    /// <exception cref="ObjectDisposedException">Thrown when the scope was disposed.</exception>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
