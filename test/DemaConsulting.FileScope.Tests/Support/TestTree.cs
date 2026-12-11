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

    /// <summary>
    ///     Initializes a new instance of the <see cref="TestTree"/> class with 'root' and 'outside' folders.
    /// </summary>
    public TestTree()
    {
        var created = Path.Join(Path.GetTempPath(), "fs-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(created);
        Base = RealPathOf(created);
        Root = Path.Join(Base, "root");
        Outside = Path.Join(Base, "outside");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Outside);
        File.WriteAllText(Path.Join(Outside, "f.txt"), Secret);
        File.WriteAllText(Path.Join(Outside, "secret.txt"), Secret);
    }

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
    public void FolderLink(string relativeLink, string target)
    {
        var link = R(relativeLink);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        LinkFactory.CreateFolderLink(link, target);
    }

    /// <summary>
    ///     Creates a symbolic link inside the root, requiring the capability (skipped locally, failed in CI).
    /// </summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="target">The target, absolute or relative.</param>
    /// <param name="folder">True for a link to a folder.</param>
    public void SymbolicLink(string relativeLink, string target, bool folder = false)
    {
        Capability.RequireSymbolicLinks();
        var link = R(relativeLink);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Assert.True(LinkFactory.TryCreateSymbolicLink(link, target, folder), "symbolic link creation failed");
    }

    /// <summary>
    ///     Creates a hard link inside the root to an existing file.
    /// </summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="existing">The existing file.</param>
    public void HardLink(string relativeLink, string existing)
    {
        var link = R(relativeLink);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        LinkFactory.CreateHardLink(link, existing);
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
    /// <returns>The opened scope core.</returns>
    public TestScope Open(
        LinkMode mode,
        IFileSystemPrimitives? primitives = null,
        bool useKernelFastPath = true,
        bool allowHardLinks = false,
        bool acceptReducedGuarantees = false)
    {
        primitives ??= FileSystemPrimitives.ForCurrentPlatform();
        var roots = mode == LinkMode.Follow ? Array.Empty<string>() : new[] { Root };
        var rootSet = RootSet.Open(primitives, Root, roots, mode, acceptReducedGuarantees || primitives is ManagedPrimitives);
        var evaluator = new AccessEvaluator(rootSet, allowHardLinks);
        return new TestScope(rootSet, new PathWalker(rootSet, evaluator, useKernelFastPath));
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
    /// <returns>The scope; dispose it before the tree.</returns>
    public Scope OpenScope(
        LinkMode mode,
        IFileSystemPrimitives? primitives = null,
        bool useKernelFastPath = true,
        bool allowHardLinks = false,
        bool acceptReducedGuarantees = false,
        bool readOnly = false)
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
    ///     Removes the tree without following links.
    /// </summary>
    public void Dispose() => SafeDelete(Base);

    /// <summary>
    ///     Deletes a folder tree, removing links themselves and never descending into their targets.
    /// </summary>
    /// <param name="path">The folder.</param>
    private static void SafeDelete(string path)
    {
        try
        {
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget is not null)
                {
                    // Remove the link itself; a Windows folder link is removed as a folder
                    if (OperatingSystem.IsWindows() && entry is DirectoryInfo)
                    {
                        Directory.Delete(entry.FullName);
                    }
                    else
                    {
                        File.Delete(entry.FullName);
                    }
                }
                else if (entry is DirectoryInfo)
                {
                    SafeDelete(entry.FullName);
                }
                else
                {
                    File.Delete(entry.FullName);
                }
            }

            Directory.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup of a temporary folder
        }
        catch (UnauthorizedAccessException)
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
    ///     Gets a parent walker over the walker.
    /// </summary>
    public ParentWalker Parents => new(Walker);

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
