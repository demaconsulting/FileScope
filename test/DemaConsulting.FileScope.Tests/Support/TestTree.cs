namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     A temporary base folder holding a root (the allowed tree) and an outside folder whose files hold a secret the
///     root must never reach.
/// </summary>
/// <remarks>
///     Every path the tree hands out uses the real (handle-reported) spelling of the base folder, so short names in
///     the temporary folder (Windows CI) and '/var' versus '/private/var' (macOS) do not affect the tests. Folders are
///     kept small: an indexed ext4 folder exchanged with a link triggered a kernel bug on WSL2 in the TOCTOU spike.
///     Dispose the scopes opened on a tree before disposing the tree, because held root handles pin the folders on
///     Windows.
/// </remarks>
internal sealed class TestTree : IDisposable
{
    /// <summary>The content of every outside file.</summary>
    public const string Secret = "SECRET";

    /// <summary>The content of inside files.</summary>
    public const string Inside = "INSIDE";

    /// <summary>The scratch folder that holds the tree.</summary>
    private readonly ScratchDirectory _scratch;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TestTree"/> class with 'root' and 'outside' folders.
    /// </summary>
    public TestTree()
    {
        _scratch = ScratchDirectory.Create("fs-");
        Base = RealPathOf(_scratch.Path);
        Root = Path.Join(Base, "root");
        Outside = Path.Join(Base, "outside");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Outside);
        File.WriteAllText(Path.Join(Outside, "f.txt"), Secret);
        File.WriteAllText(Path.Join(Outside, "secret.txt"), Secret);
    }

    /// <summary>
    ///     Gets the scratch folder that holds the tree, which probes the kinds of link the machine can create.
    /// </summary>
    public ScratchDirectory Scratch => _scratch;

    /// <summary>
    ///     Gets the base folder in its real spelling.
    /// </summary>
    public string Base { get; }

    /// <summary>
    ///     Gets the root folder in its real spelling.
    /// </summary>
    public string Root { get; }

    /// <summary>
    ///     Gets the outside folder in its real spelling.
    /// </summary>
    public string Outside { get; }

    /// <summary>
    ///     Returns the real path of an existing entry as reported by the platform primitives.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The real path.</returns>
    public static string RealPathOf(string path)
    {
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        var full = Path.GetFullPath(path);
        using var handle = primitives.OpenRoot(full);
        return primitives.GetRealPath(handle) ?? full;
    }

    /// <summary>
    ///     Tells whether this tree's folder ignores case, by probing it: a lowercase probe file is created and looked up
    ///     under its upper-case spelling. The operating system does not decide it (a macOS volume or a Windows folder can
    ///     be case-sensitive).
    /// </summary>
    /// <returns>True when the upper-case spelling of an existing file resolves to it.</returns>
    public bool IgnoresCase()
    {
        var probe = R("case-probe.tmp");
        File.WriteAllText(probe, string.Empty);
        try
        {
            return File.Exists(R("CASE-PROBE.TMP"));
        }
        finally
        {
            File.Delete(probe);
        }
    }

    /// <summary>
    ///     Creates a root-relative folder whose names are told apart by case, when the machine can: a folder on a file
    ///     system that is case-sensitive already (Linux), or a Windows folder that is made case-sensitive with
    ///     <c>fsutil file setCaseSensitiveInfo</c> (it needs the permission to set the attribute, which an elevated or
    ///     developer session has). The folder is probed, never assumed: a lowercase and an upper-case file must both exist.
    /// </summary>
    /// <param name="relative">The folder, root-relative.</param>
    /// <returns>True when the folder tells names apart by case; false when this machine cannot make one.</returns>
    public bool MakeCaseSensitive(string relative)
    {
        var folder = R(relative);
        Directory.CreateDirectory(folder);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("fsutil.exe")
                {
                    ArgumentList = { "file", "setCaseSensitiveInfo", folder, "enable" },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                process?.WaitForExit();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return false;
            }
        }

        var lower = Path.Join(folder, "case-probe");
        var upper = Path.Join(folder, "CASE-PROBE");
        try
        {
            File.WriteAllText(lower, "a");
            File.WriteAllText(upper, "b");
            return File.ReadAllText(lower) == "a" && File.ReadAllText(upper) == "b";
        }
        finally
        {
            File.Delete(lower);
            File.Delete(upper);
        }
    }

    /// <summary>
    ///     Makes a root-relative folder one that the process may search but not read, as another user's folder with mode
    ///     711 is: mode 311, so that for its owner (this process) the owner permissions are <c>-wx</c> and reading is
    ///     denied while looking names up in it is allowed. Linux and macOS only (Windows has no permission bits).
    /// </summary>
    /// <param name="relative">The folder, root-relative.</param>
    /// <returns>A guard that restores the permissions when disposed, before the tree is removed.</returns>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public IDisposable MakeSearchOnly(string relative)
    {
        var folder = R(relative);
        File.SetUnixFileMode(folder, UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        return new RestoreMode(folder);
    }

    /// <summary>
    ///     Makes a root-relative folder one that the process cannot list: on Linux and macOS its mode becomes 000, and on
    ///     Windows an access control entry denies the current user listing it. A test that needs the folder to be
    ///     unreadable skips itself when <see cref="CanList"/> still lists it (running as root, or a file system that
    ///     enforces neither).
    /// </summary>
    /// <param name="relative">The folder, root-relative.</param>
    /// <returns>A guard that restores access when disposed, before the tree is removed.</returns>
    public IDisposable MakeUnreadable(string relative)
    {
        var folder = R(relative);
        if (OperatingSystem.IsWindows())
        {
            return DenyListing(folder);
        }

        File.SetUnixFileMode(folder, UnixFileMode.None);
        return new RestoreMode(folder);
    }

    /// <summary>
    ///     Adds an access control entry that denies the current user listing a folder.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <returns>A guard that removes the entry when disposed.</returns>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static RestoreAcl DenyListing(string folder)
    {
        var info = new DirectoryInfo(folder);
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var rule = new System.Security.AccessControl.FileSystemAccessRule(
            user,
            System.Security.AccessControl.FileSystemRights.ListDirectory,
            System.Security.AccessControl.AccessControlType.Deny);
        var security = info.GetAccessControl();
        security.AddAccessRule(rule);
        info.SetAccessControl(security);
        return new RestoreAcl(info, rule);
    }

    /// <summary>
    ///     Removes the access control entry that <see cref="MakeUnreadable"/> added to a folder.
    /// </summary>
    /// <param name="info">The folder.</param>
    /// <param name="rule">The entry that denies listing.</param>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private sealed class RestoreAcl(DirectoryInfo info, System.Security.AccessControl.FileSystemAccessRule rule) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose()
        {
            var security = info.GetAccessControl();
            security.RemoveAccessRule(rule);
            info.SetAccessControl(security);
        }
    }

    /// <summary>
    ///     Tells whether the process can list a folder, which it can when it ignores permission bits (running as root).
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <returns>True when the entries of the folder can be listed.</returns>
    public static bool CanList(string folder)
    {
        try
        {
            _ = Directory.GetFileSystemEntries(folder);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Restores the usual permissions of a folder that <see cref="MakeSearchOnly"/> restricted.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private sealed class RestoreMode(string folder) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() =>
            File.SetUnixFileMode(
                folder,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead |
                UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    /// <summary>
    ///     Gets the full path of a root-relative path written with forward slashes.
    /// </summary>
    /// <param name="relative">The relative path.</param>
    /// <returns>The full path.</returns>
    public string R(string relative) => Path.Join(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    ///     Gets the full path of an outside-relative path written with forward slashes.
    /// </summary>
    /// <param name="relative">The relative path.</param>
    /// <returns>The full path.</returns>
    public string O(string relative) => Path.Join(Outside, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    ///     Writes a root-relative file, creating its folders.
    /// </summary>
    /// <param name="relative">The relative path.</param>
    /// <param name="text">The content.</param>
    public void Write(string relative, string text = Inside)
    {
        var path = R(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>
    ///     Creates a root-relative folder and its parents.
    /// </summary>
    /// <param name="relative">The relative path.</param>
    public void Folder(string relative) => Directory.CreateDirectory(R(relative));

    /// <summary>
    ///     Sets the hidden attribute of a root-relative entry on Windows; elsewhere hidden means a leading dot and nothing
    ///     is changed.
    /// </summary>
    /// <param name="relative">The relative path.</param>
    public void Hidden(string relative)
    {
        if (OperatingSystem.IsWindows())
        {
            var path = R(relative);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        }
    }

    /// <summary>
    ///     Creates a link to a folder inside the root: a junction on Windows and a symbolic link elsewhere.
    /// </summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="target">The absolute target folder.</param>
    public void FolderLink(string relativeLink, string target) => CreateFolderLink(R(relativeLink), target);

    /// <summary>
    ///     Creates a link to a folder at a full path, creating its folders: a junction on Windows (no privilege needed)
    ///     and a symbolic link elsewhere. It does not check that the link stays inside a scratch folder.
    /// </summary>
    /// <param name="link">The full link path.</param>
    /// <param name="target">The absolute target folder.</param>
    public static void CreateFolderLink(string link, string target) =>
        CreateLink(
            OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder,
            link,
            target,
            relativeTarget: false);

    /// <summary>
    ///     Creates a link to a folder at a full path that stores its target as given, even when the target is itself a
    ///     link: a junction on Windows (whose creator otherwise stores the real path of the target) and a symbolic link
    ///     elsewhere. It names a link by a link, which a junction to a real path does not.
    /// </summary>
    /// <param name="link">The full link path.</param>
    /// <param name="target">The absolute target, which may be a link.</param>
    public static void CreateFolderLinkToLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            CreateFolderLink(link, target);
            return;
        }

        Directory.CreateDirectory(link);
        Assert.True(LinkCreator.TrySetJunction(link, target, out var reason), reason);
    }

    /// <summary>
    ///     Creates a junction inside the root (Windows; no privilege needed).
    /// </summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="target">The absolute target folder.</param>
    public void Junction(string relativeLink, string target) =>
        Create(LinkKind.Junction, relativeLink, target, relativeTarget: false);

    /// <summary>
    ///     Creates a symbolic link inside the root, requiring the capability (skipped locally, failed when the run
    ///     requires links).
    /// </summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="target">The target, absolute or relative.</param>
    /// <param name="folder">True for a link to a folder.</param>
    public void SymbolicLink(string relativeLink, string target, bool folder = false)
    {
        var kind = folder ? LinkKind.SymbolicLinkFolder : LinkKind.SymbolicLinkFile;
        Capability.RequireLink(_scratch, kind);
        var rooted = Path.IsPathRooted(target);
        var full = rooted ? target : Path.GetFullPath(Path.Join(Path.GetDirectoryName(R(relativeLink)), target));
        Create(kind, relativeLink, full, relativeTarget: !rooted);
    }

    /// <summary>
    ///     Creates a hard link inside the root to an existing file.
    /// </summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="existing">The existing file.</param>
    public void HardLink(string relativeLink, string existing) =>
        Create(LinkKind.HardLink, relativeLink, existing, relativeTarget: false);

    /// <summary>
    ///     Creates a link with the library's link creator on full paths, creating the folders of the link.
    /// </summary>
    /// <param name="kind">The kind of link.</param>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="target">The full target.</param>
    /// <param name="relativeTarget">True for a symbolic link to store a relative target.</param>
    private void Create(LinkKind kind, string relativeLink, string target, bool relativeTarget) =>
        CreateLink(kind, R(relativeLink), target, relativeTarget);

    /// <summary>
    ///     Creates a link with the library's link creator on full paths, creating the folders of the link.
    /// </summary>
    /// <param name="kind">The kind of link.</param>
    /// <param name="link">The full link path.</param>
    /// <param name="target">The full target.</param>
    /// <param name="relativeTarget">True for a symbolic link to store a relative target.</param>
    private static void CreateLink(LinkKind kind, string link, string target, bool relativeTarget)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Assert.True(LinkCreator.TryCreate(kind, link, target, relativeTarget, out var reason), reason);
    }

    /// <summary>
    ///     Opens a scope's read core (roots, evaluator, walker) over this tree's root.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="primitives">The primitives, or <see langword="null"/> for the platform primitives.</param>
    /// <param name="useKernelFastPath">False to force the component walk.</param>
    /// <param name="allowHardLinks">True to allow hard-linked files.</param>
    /// <param name="acceptReducedGuarantees">
    ///     True to accept reduced guarantees (always accepted for the managed primitives, which have none).
    /// </param>
    /// <param name="durability">What the writers over the core promise after a power loss.</param>
    /// <param name="denyPatterns">The deny patterns of the scope, or <see langword="null"/> for none.</param>
    /// <returns>The opened scope core.</returns>
    public TestScope Open(
        LinkMode mode,
        IFileSystemPrimitives? primitives = null,
        bool useKernelFastPath = true,
        bool allowHardLinks = false,
        bool acceptReducedGuarantees = false,
        Durability durability = Durability.Durable,
        IReadOnlyList<string>? denyPatterns = null)
    {
        primitives ??= FileSystemPrimitives.ForCurrentPlatform();
        var roots = mode == LinkMode.Follow ? Array.Empty<string>() : new[] { Root };
        var rootSet = RootSet.Open(primitives, Root, roots, mode, acceptReducedGuarantees || primitives is ManagedPrimitives);
        var evaluator = new AccessEvaluator(rootSet, allowHardLinks, deny: DenyRules.Create(denyPatterns ?? [], rootSet.Rules));
        return new TestScope(rootSet, new PathWalker(rootSet, evaluator, useKernelFastPath)) { Durability = durability };
    }

    /// <summary>
    ///     Opens a public scope over this tree's root (or a trusted scope with the root as base in the follow mode).
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="primitives">The primitives, or <see langword="null"/> for the platform primitives.</param>
    /// <param name="useKernelFastPath">False to force the component walk.</param>
    /// <param name="allowHardLinks">True to allow hard-linked files.</param>
    /// <param name="acceptReducedGuarantees">
    ///     True to accept reduced guarantees (always accepted for the managed primitives, which have none).
    /// </param>
    /// <param name="readOnly">True for a read-only scope.</param>
    /// <param name="durability">What the scope's atomic writes promise after a power loss.</param>
    /// <param name="denyPatterns">The deny patterns of the scope, or <see langword="null"/> for none.</param>
    /// <returns>The scope; dispose it before the tree.</returns>
    public Scope OpenScope(
        LinkMode mode,
        IFileSystemPrimitives? primitives = null,
        bool useKernelFastPath = true,
        bool allowHardLinks = false,
        bool acceptReducedGuarantees = false,
        bool readOnly = false,
        Durability durability = Durability.Durable,
        IReadOnlyList<string>? denyPatterns = null)
    {
        primitives ??= FileSystemPrimitives.ForCurrentPlatform();
        var options = new ScopeOptions
        {
            BaseDirectory = Root,
            LinkMode = mode,
            Roots = mode == LinkMode.Follow ? [] : [Root],
            AllowHardLinks = allowHardLinks,
            AcceptReducedGuarantees = acceptReducedGuarantees || primitives is ManagedPrimitives,
            ReadOnly = readOnly,
            Durability = durability,
            DenyPatterns = denyPatterns ?? [],
        };
        return Scope.Create(options, primitives, useKernelFastPath);
    }

    /// <summary>
    ///     Opens a scope's read core (roots, evaluator, walker) over given roots, with this tree's root as the base folder;
    ///     a root may be a folder or a file.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="roots">The roots, relative to the base or fully qualified.</param>
    /// <param name="primitives">The primitives, or <see langword="null"/> for the platform primitives.</param>
    /// <param name="useKernelFastPath">False to force the component walk.</param>
    /// <param name="allowHardLinks">True to allow hard-linked files.</param>
    /// <param name="acceptReducedGuarantees">
    ///     True to accept reduced guarantees (always accepted for the managed primitives, which have none).
    /// </param>
    /// <param name="denyPatterns">The deny patterns of the scope, or <see langword="null"/> for none.</param>
    /// <returns>The opened scope core.</returns>
    public TestScope OpenRoots(
        LinkMode mode,
        IReadOnlyList<string> roots,
        IFileSystemPrimitives? primitives = null,
        bool useKernelFastPath = true,
        bool allowHardLinks = false,
        bool acceptReducedGuarantees = false,
        IReadOnlyList<string>? denyPatterns = null)
    {
        primitives ??= FileSystemPrimitives.ForCurrentPlatform();
        var rootSet = RootSet.Open(primitives, Root, roots, mode, acceptReducedGuarantees || primitives is ManagedPrimitives);
        var evaluator = new AccessEvaluator(rootSet, allowHardLinks, deny: DenyRules.Create(denyPatterns ?? [], rootSet.Rules));
        return new TestScope(rootSet, new PathWalker(rootSet, evaluator, useKernelFastPath));
    }

    /// <summary>
    ///     Opens a public scope over given roots (files or folders), with this tree's root as the base folder.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="roots">The roots, relative to the base or fully qualified.</param>
    /// <param name="primitives">The primitives, or <see langword="null"/> for the platform primitives.</param>
    /// <param name="useKernelFastPath">False to force the component walk.</param>
    /// <param name="allowHardLinks">True to allow hard-linked files.</param>
    /// <param name="readOnly">True for a read-only scope.</param>
    /// <param name="denyPatterns">The deny patterns of the scope, or <see langword="null"/> for none.</param>
    /// <returns>The scope; dispose it before the tree.</returns>
    public Scope OpenScopeRoots(
        LinkMode mode,
        IReadOnlyList<string> roots,
        IFileSystemPrimitives? primitives = null,
        bool useKernelFastPath = true,
        bool allowHardLinks = false,
        bool readOnly = false,
        IReadOnlyList<string>? denyPatterns = null)
    {
        primitives ??= FileSystemPrimitives.ForCurrentPlatform();
        var options = new ScopeOptions
        {
            BaseDirectory = Root,
            LinkMode = mode,
            Roots = roots,
            AllowHardLinks = allowHardLinks,
            AcceptReducedGuarantees = primitives is ManagedPrimitives,
            ReadOnly = readOnly,
            DenyPatterns = denyPatterns ?? [],
        };
        return Scope.Create(options, primitives, useKernelFastPath);
    }

    /// <summary>
    ///     Lists every outside file with its content, to prove the outside folder was not changed.
    /// </summary>
    /// <returns>The snapshot.</returns>
    public string OutsideSnapshot() => string.Join(
        ";",
        Directory.GetFiles(Outside).OrderBy(f => f, StringComparer.Ordinal).Select(f => Path.GetFileName(f) + "=" + File.ReadAllText(f)));

    /// <summary>
    ///     Describes every entry of the root without following a link (a link is named with its target, never entered), so
    ///     a test can prove that a refused operation changed nothing anywhere in the tree.
    /// </summary>
    /// <returns>The entries by root-relative path, one per line, in ordinal order.</returns>
    public string TreeSnapshot()
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        AddSnapshot(Root, string.Empty, lines);
        return string.Join("\n", lines);
    }

    /// <summary>
    ///     Adds the entries of a folder to a snapshot, without entering a link.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="prefix">The root-relative prefix of its entries.</param>
    /// <param name="lines">Receives one line per entry.</param>
    private static void AddSnapshot(string folder, string prefix, SortedSet<string> lines)
    {
        foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            var key = prefix + info.Name;
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                lines.Add($"{key} -> {info.LinkTarget}");
            }
            else if (info is DirectoryInfo)
            {
                lines.Add(key + "/");
                AddSnapshot(info.FullName, key + "/", lines);
            }
            else
            {
                lines.Add($"{key} = {File.ReadAllText(info.FullName)}");
            }
        }
    }

    /// <summary>
    ///     Removes the tree without following links.
    /// </summary>
    public void Dispose()
    {
        try
        {
            // An explicit delete ignores DEMA_KEEP_TEMP, which a developer or the KeepTempEnvironment tests may set
            _scratch.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PathException or PathAccessException)
        {
            // Best-effort cleanup of a temporary folder
        }
    }
}

/// <summary>
///     The read core of a scope opened over a test tree: roots, evaluator, and walker.
/// </summary>
/// <param name="Roots">The open root set.</param>
/// <param name="Walker">The walker over the roots.</param>
internal sealed record TestScope(RootSet Roots, PathWalker Walker) : IDisposable
{
    /// <summary>
    ///     Gets what the writers over the core promise after a power loss; durable by default.
    /// </summary>
    public Durability Durability { get; init; } = Durability.Durable;

    /// <summary>
    ///     Gets a parent walker over the walker.
    /// </summary>
    public ParentWalker Parents => new(Walker, Durability);

    /// <summary>
    ///     Gets an output writer over the walker.
    /// </summary>
    public OutputWriter Writer => new(Parents);

    /// <summary>
    ///     Gets a tree deleter over the walker.
    /// </summary>
    public TreeDeleter Deleter => new(Parents);

    /// <summary>
    ///     Reads a file through the walker, returning its text, or the refusal fault.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>"read:{text}" when allowed, otherwise "refused:{fault}".</returns>
    public string Outcome(string path)
    {
        var result = Walker.TryOpen(path, OpenIntent.ReadFile);
        if (!result.Decision.IsAllowed)
        {
            return "refused:" + result.Decision.Fault;
        }

        using var stream = result.Handle!.OpenReadStream();
        using var reader = new StreamReader(stream);
        return "read:" + reader.ReadToEnd();
    }

    /// <summary>
    ///     Reads a file through the walker, throwing when refused.
    /// </summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The file's text.</returns>
    public string ReadText(string path)
    {
        using var stream = Walker.Open(path, OpenIntent.ReadFile).OpenReadStream();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    ///     Closes the held root handles.
    /// </summary>
    public void Dispose() => Roots.Dispose();
}
