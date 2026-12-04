// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using Microsoft.Win32.SafeHandles;

namespace DemaConsulting.FileScope.Spike;

/// <summary>
///     A root directory held open by handle; every operation resolves its relative path from that handle,
///     one component at a time (or with a kernel fast path), never by re-resolving a path string.
/// </summary>
internal sealed class SpikeRoot : IDisposable
{
    /// <summary>The maximum number of links followed in one resolution (the Linux symbolic link limit).</summary>
    private const int MaxLinks = 40;

    /// <summary>The maximum number of retries when a link changes between classification and reading.</summary>
    private const int MaxRetries = 8;

    private readonly SpikePlatform _platform;
    private readonly SafeFileHandle _root;

    private SpikeRoot(SpikePlatform platform, SafeFileHandle root, string rootPath, string rootRealPath, LinkPolicy policy, SpikeOptions options)
    {
        _platform = platform;
        _root = root;
        RootPath = rootPath;
        RootRealPath = rootRealPath;
        Policy = policy;
        Options = options;
    }

    /// <summary>Gets the root path as given.</summary>
    public string RootPath { get; }

    /// <summary>Gets the handle-derived real path of the root.</summary>
    public string RootRealPath { get; }

    /// <summary>Gets the link policy.</summary>
    public LinkPolicy Policy { get; }

    /// <summary>Gets the options.</summary>
    public SpikeOptions Options { get; }

    /// <summary>Gets the platform capabilities.</summary>
    public SpikeCapabilities Capabilities => _platform.Capabilities;

    /// <summary>Opens a root.</summary>
    /// <param name="rootPath">The root directory.</param>
    /// <param name="policy">The link policy.</param>
    /// <param name="options">The options, or null for defaults.</param>
    /// <returns>The root.</returns>
    public static SpikeRoot Open(string rootPath, LinkPolicy policy, SpikeOptions? options = null)
    {
        var platform = SpikePlatform.Current;
        var full = Path.GetFullPath(rootPath);
        var handle = platform.OpenRoot(full);
        var real = platform.GetRealPath(handle) ?? full;
        return new SpikeRoot(platform, handle, full, real.TrimEnd(platform.RealSeparator), policy, options ?? new SpikeOptions());
    }

    /// <summary>Opens a regular file for reading.</summary>
    /// <param name="relativePath">The path relative to the root.</param>
    /// <returns>The opened file and the evidence.</returns>
    public SpikeReadResult OpenRead(string relativePath)
    {
        var parts = SplitInput(relativePath);
        if (parts.Count == 0)
        {
            throw new SpikeAccessException(SpikeFailure.NotRegularFile, relativePath, "the root is a directory");
        }

        var (handle, mechanism) = ResolveFinal(parts, OpenIntent.ReadFile, relativePath);
        try
        {
            var info = _platform.GetInfo(handle);
            if (info.Kind != NodeKind.File)
            {
                throw new SpikeAccessException(SpikeFailure.NotRegularFile, relativePath, info.Kind.ToString());
            }

            if (Policy != LinkPolicy.Follow && Options.RefuseHardLinkedReads && info.LinkCount > 1)
            {
                throw new SpikeAccessException(SpikeFailure.HardLinkRefused, relativePath, $"{info.LinkCount} links");
            }

            var real = Verify(handle, relativePath, info.LinkCount);
            return new SpikeReadResult(new FileStream(handle, FileAccess.Read, 4096), real, info.LinkCount, mechanism);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Creates a new file; fails if any entry (file, link, dangling link) exists.</summary>
    /// <param name="relativePath">The path relative to the root.</param>
    /// <param name="content">The content.</param>
    public void CreateNew(string relativePath, byte[] content)
    {
        var (directory, owned, name) = ResolveParent(relativePath);
        try
        {
            using var stream = new FileStream(_platform.CreateNewFile(directory, name, relativePath), FileAccess.Write, 4096);
            stream.Write(content, 0, content.Length);
            stream.Flush(true);
        }
        finally
        {
            if (owned)
            {
                directory.Dispose();
            }
        }
    }

    /// <summary>Atomically replaces (or creates) a file through a temporary file renamed in the verified directory.</summary>
    /// <param name="relativePath">The path relative to the root.</param>
    /// <param name="content">The content.</param>
    public void Replace(string relativePath, byte[] content)
    {
        var (directory, owned, name) = ResolveParent(relativePath);
        try
        {
            CheckReplaceDestination(directory, name, relativePath);

            var temporaryName = ".fs-spike-" + Guid.NewGuid().ToString("N") + ".tmp";
            var temporary = _platform.CreateNewFile(directory, temporaryName, relativePath);
            using var stream = new FileStream(temporary, FileAccess.Write, 4096);
            try
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(true);
                _platform.RenameReplace(directory, stream.SafeFileHandle, temporaryName, name);
            }
            catch
            {
                try
                {
                    _platform.DeleteFile(directory, stream.SafeFileHandle, temporaryName);
                }
                catch (IOException)
                {
                    // Best effort removal of the temporary file
                }

                throw;
            }
        }
        finally
        {
            if (owned)
            {
                directory.Dispose();
            }
        }
    }

    /// <summary>Deletes a file or a link entry (never its target) in the verified parent directory.</summary>
    /// <param name="relativePath">The path relative to the root.</param>
    public void Delete(string relativePath)
    {
        var (directory, owned, name) = ResolveParent(relativePath);
        try
        {
            var existing = _platform.OpenChild(directory, name, OpenIntent.Any);
            switch (existing.Status)
            {
                case ChildStatus.NotFound:
                case ChildStatus.NotDirectory:
                    throw new SpikeAccessException(SpikeFailure.NotFound, relativePath, name);

                case ChildStatus.Opened:
                    using (existing.Handle)
                    {
                        if (existing.Kind == NodeKind.Directory)
                        {
                            throw new SpikeAccessException(SpikeFailure.NotRegularFile, relativePath, "directory");
                        }
                    }

                    break;

                default:
                    break;
            }

            _platform.DeleteFile(directory, null, name);
        }
        finally
        {
            if (owned)
            {
                directory.Dispose();
            }
        }
    }

    /// <summary>Enumerates a directory tree under the policy, cycle-safely.</summary>
    /// <param name="relativeDirectory">The directory relative to the root ("" for the root).</param>
    /// <returns>The entries, sorted by path.</returns>
    public IReadOnlyList<SpikeEntry> Enumerate(string relativeDirectory)
    {
        var parts = SplitInput(relativeDirectory);
        SafeFileHandle start;
        bool startOwned;
        if (parts.Count == 0)
        {
            start = _root;
            startOwned = false;
        }
        else
        {
            (start, _) = ResolveFinal(parts, OpenIntent.Directory, relativeDirectory);
            startOwned = true;
            if (_platform.GetInfo(start).Kind != NodeKind.Directory)
            {
                start.Dispose();
                throw new SpikeAccessException(SpikeFailure.NotDirectory, relativeDirectory, "not a directory");
            }
        }

        var results = new List<SpikeEntry>();
        var visited = new HashSet<(ulong, ulong)>();
        var work = new Stack<(SafeFileHandle Handle, bool Owned, string Prefix)>();
        var startInfo = _platform.GetInfo(start);
        visited.Add((startInfo.Device, startInfo.Index));
        work.Push((start, startOwned, string.Join("/", parts.Where(p => p.Length > 0 && p != "."))));

        while (work.Count > 0)
        {
            var (handle, owned, prefix) = work.Pop();
            try
            {
                foreach (var name in _platform.ListNames(handle).OrderBy(n => n, StringComparer.Ordinal))
                {
                    var logical = prefix.Length == 0 ? name : prefix + "/" + name;
                    EnumerateChild(handle, name, logical, results, visited, work);
                }
            }
            finally
            {
                if (owned)
                {
                    handle.Dispose();
                }
            }
        }

        return results.OrderBy(e => e.RelativePath, StringComparer.Ordinal).ToList();
    }

    /// <inheritdoc/>
    public void Dispose() => _root.Dispose();

    /// <summary>Checks whether a real path is the root or below it.</summary>
    /// <param name="realPath">The real path.</param>
    /// <returns>True when under the root.</returns>
    public bool IsUnderRoot(string realPath)
    {
        var trimmed = realPath.TrimEnd(_platform.RealSeparator);
        return string.Equals(trimmed, RootRealPath, _platform.PathComparison) ||
               trimmed.StartsWith(RootRealPath + _platform.RealSeparator, _platform.PathComparison);
    }

    private void EnumerateChild(
        SafeFileHandle directory,
        string name,
        string logical,
        List<SpikeEntry> results,
        HashSet<(ulong, ulong)> visited,
        Stack<(SafeFileHandle Handle, bool Owned, string Prefix)> work)
    {
        var child = _platform.OpenChild(directory, name, OpenIntent.Any);
        SafeFileHandle? handle;
        switch (child.Status)
        {
            case ChildStatus.NotFound:
            case ChildStatus.NotDirectory:
                return;

            case ChildStatus.Link when Policy == LinkPolicy.Block:
                results.Add(new SpikeEntry(logical, SpikeEntryKind.LinkSkipped, "block"));
                return;

            case ChildStatus.Link:
                try
                {
                    (handle, _) = ResolveFinal(SplitInput(logical), OpenIntent.Any, logical);
                    Verify(handle, logical);
                }
                catch (SpikeAccessException ex)
                {
                    results.Add(new SpikeEntry(logical, SpikeEntryKind.Refused, ex.Failure.ToString()));
                    return;
                }

                break;

            default:
                handle = child.Handle!;
                break;
        }

        var info = _platform.GetInfo(handle);
        switch (info.Kind)
        {
            case NodeKind.Directory when !visited.Add((info.Device, info.Index)):
                handle.Dispose();
                results.Add(new SpikeEntry(logical, SpikeEntryKind.CycleSkipped, "already visited"));
                return;

            case NodeKind.Directory:
                results.Add(new SpikeEntry(logical, SpikeEntryKind.Directory, child.Status == ChildStatus.Link ? "via link" : string.Empty));
                work.Push((handle, true, logical));
                return;

            case NodeKind.File:
                handle.Dispose();
                results.Add(new SpikeEntry(logical, SpikeEntryKind.File, child.Status == ChildStatus.Link ? "via link" : string.Empty));
                return;

            default:
                handle.Dispose();
                results.Add(new SpikeEntry(logical, SpikeEntryKind.Other, info.Kind.ToString()));
                return;
        }
    }

    private void CheckReplaceDestination(SafeFileHandle directory, string name, string relativePath)
    {
        var existing = _platform.OpenChild(directory, name, OpenIntent.Any);
        switch (existing.Status)
        {
            case ChildStatus.Link when Policy == LinkPolicy.Block:
                throw new SpikeAccessException(SpikeFailure.LinkRefused, relativePath, "destination is a link");

            case ChildStatus.Opened:
                using (existing.Handle)
                {
                    var info = _platform.GetInfo(existing.Handle!);
                    if (info.Kind != NodeKind.File)
                    {
                        throw new SpikeAccessException(SpikeFailure.NotRegularFile, relativePath, info.Kind.ToString());
                    }

                    if (Policy != LinkPolicy.Follow && Options.RefuseHardLinkedReplace && info.LinkCount > 1)
                    {
                        throw new SpikeAccessException(SpikeFailure.HardLinkRefused, relativePath, $"{info.LinkCount} links");
                    }
                }

                break;

            default:
                // Missing destination, or a link replaced (never written through) under within/follow
                break;
        }
    }

    private (SafeFileHandle Directory, bool Owned, string Name) ResolveParent(string relativePath)
    {
        var parts = SplitInput(relativePath);
        if (parts.Count == 0 || parts[parts.Count - 1] is "" or "." or "..")
        {
            throw new SpikeAccessException(SpikeFailure.InvalidName, relativePath, "no final file name");
        }

        var name = parts[parts.Count - 1];
        var parentParts = parts.Take(parts.Count - 1).ToList();
        if (parentParts.Count == 0)
        {
            return (_root, false, name);
        }

        var (directory, _) = ResolveFinal(parentParts, OpenIntent.Directory, relativePath);
        try
        {
            if (_platform.GetInfo(directory).Kind != NodeKind.Directory)
            {
                throw new SpikeAccessException(SpikeFailure.NotDirectory, relativePath, "parent is not a directory");
            }

            Verify(directory, relativePath);
            return (directory, true, name);
        }
        catch
        {
            directory.Dispose();
            throw;
        }
    }

    private (SafeFileHandle Handle, string Mechanism) ResolveFinal(IReadOnlyList<string> parts, OpenIntent intent, string logicalPath)
    {
        if (Policy == LinkPolicy.Follow)
        {
            var full = RootRealPath + _platform.RealSeparator + string.Join(_platform.RealSeparator.ToString(), parts);
            return (_platform.OpenFollowing(full, intent, logicalPath), "follow");
        }

        var walkerMechanism = _platform.WalkerName;
        if (!Options.ForceWalker)
        {
            var fast = _platform.TryKernelOpen(_root, parts, intent, Policy, logicalPath, out var mechanism);
            if (fast != null)
            {
                return (fast, mechanism);
            }

            walkerMechanism = mechanism;
        }

        var (handle, owned) = Walk(parts, intent, logicalPath);
        if (!owned)
        {
            // The walk ended on the root itself; reopen it so callers always own the handle
            return (_platform.ReopenDirectory(_root), walkerMechanism);
        }

        return (handle, walkerMechanism);
    }

    /// <summary>
    ///     Resolves components from the root handle, one openat-style step at a time, never following a link
    ///     implicitly. Under the within policy a link target is spliced into the remaining components (relative
    ///     targets from the link's directory, absolute targets only when they map under the root real path, then
    ///     re-walked from the root handle), so every object opened is reached from a held handle inside the root.
    /// </summary>
    private (SafeFileHandle Handle, bool Owned) Walk(IReadOnlyList<string> parts, OpenIntent intent, string logicalPath)
    {
        var stack = new List<SafeFileHandle>();
        var queue = new LinkedList<string>(parts);
        var links = 0;
        var retries = 0;

        try
        {
            while (queue.Count > 0)
            {
                var name = queue.First!.Value;
                queue.RemoveFirst();
                if (name.Length == 0 || name == ".")
                {
                    continue;
                }

                if (name == "..")
                {
                    if (stack.Count == 0)
                    {
                        throw new SpikeAccessException(SpikeFailure.EscapesRoot, logicalPath, "'..' above the root");
                    }

                    stack[stack.Count - 1].Dispose();
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }

                var top = stack.Count == 0 ? _root : stack[stack.Count - 1];
                var last = queue.Count == 0;
                var child = _platform.OpenChild(top, name, last ? intent : OpenIntent.Directory);
                switch (child.Status)
                {
                    case ChildStatus.NotFound:
                        throw new SpikeAccessException(SpikeFailure.NotFound, logicalPath, name);

                    case ChildStatus.NotDirectory:
                        throw new SpikeAccessException(SpikeFailure.NotDirectory, logicalPath, name);

                    case ChildStatus.Link:
                        if (Policy == LinkPolicy.Block)
                        {
                            throw new SpikeAccessException(SpikeFailure.LinkRefused, logicalPath, name);
                        }

                        var target = child.LinkTarget ?? _platform.ReadLink(top, name);
                        if (target == null)
                        {
                            // Swapped back to a non-link between the open and the read; classify again
                            if (++retries > MaxRetries)
                            {
                                throw new SpikeAccessException(SpikeFailure.NotFound, logicalPath, "unstable entry " + name);
                            }

                            queue.AddFirst(name);
                            continue;
                        }

                        if (++links > MaxLinks)
                        {
                            throw new SpikeAccessException(SpikeFailure.TooManyLinks, logicalPath, name);
                        }

                        SpliceLinkTarget(target, queue, stack, logicalPath);
                        continue;

                    default:
                        if (last)
                        {
                            return (child.Handle!, true);
                        }

                        if (child.Kind != NodeKind.Directory)
                        {
                            child.Handle!.Dispose();
                            throw new SpikeAccessException(SpikeFailure.NotDirectory, logicalPath, name);
                        }

                        stack.Add(child.Handle!);
                        continue;
                }
            }

            if (stack.Count == 0)
            {
                return (_root, false);
            }

            var result = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);
            return (result, true);
        }
        finally
        {
            foreach (var handle in stack)
            {
                handle.Dispose();
            }
        }
    }

    private void SpliceLinkTarget(string target, LinkedList<string> queue, List<SafeFileHandle> stack, string logicalPath)
    {
        if (target.Length == 0)
        {
            throw new SpikeAccessException(SpikeFailure.EscapesRoot, logicalPath, "unsupported link target");
        }

        IEnumerable<string> components;
        if (_platform.TryGetAbsoluteTarget(target, out var absolute))
        {
            if (absolute == null)
            {
                throw new SpikeAccessException(SpikeFailure.EscapesRoot, logicalPath, "unsupported absolute target " + target);
            }

            var trimmed = absolute.TrimEnd(_platform.RealSeparator);
            string remainder;
            if (string.Equals(trimmed, RootRealPath, _platform.PathComparison))
            {
                remainder = string.Empty;
            }
            else if (trimmed.StartsWith(RootRealPath + _platform.RealSeparator, _platform.PathComparison))
            {
                remainder = trimmed.Substring(RootRealPath.Length + 1);
            }
            else
            {
                throw new SpikeAccessException(SpikeFailure.EscapesRoot, logicalPath, "absolute target " + target);
            }

            // Re-walk from the root handle: the mapping decides only which in-root object is meant
            foreach (var handle in stack)
            {
                handle.Dispose();
            }

            stack.Clear();
            components = remainder.Split(_platform.InputSeparators);
        }
        else
        {
            components = target.Split(_platform.InputSeparators);
        }

        foreach (var component in components.Reverse())
        {
            if (component.Length > 0 && component != "." && component != ".." && !_platform.IsValidName(component))
            {
                throw new SpikeAccessException(SpikeFailure.InvalidName, logicalPath, "link target component " + component);
            }

            queue.AddFirst(component);
        }
    }

    private string? Verify(SafeFileHandle handle, string logicalPath, long linkCount = 1)
    {
        var real = _platform.GetRealPath(handle);
        if (Policy == LinkPolicy.Follow || !Options.VerifyByHandle || real == null)
        {
            return real;
        }

        if (linkCount > 1 && _platform.HardLinkPathsAmbiguous)
        {
            // The reported name may be another hard link of the same file: inconclusive, the walk is the guarantee
            return real;
        }

        if (!IsUnderRoot(real))
        {
            throw new SpikeAccessException(SpikeFailure.VerificationFailed, logicalPath, "handle path " + real);
        }

        return real;
    }

    private List<string> SplitInput(string relativePath)
    {
        if (relativePath.IndexOf('\0') >= 0)
        {
            throw new SpikeAccessException(SpikeFailure.InvalidName, relativePath, "NUL character");
        }

        if (relativePath.Length > 0 &&
            (Array.IndexOf(_platform.InputSeparators, relativePath[0]) >= 0 || Path.IsPathRooted(relativePath) ||
             (_platform.RealSeparator == '\\' && relativePath.IndexOf(':') >= 0)))
        {
            throw new SpikeAccessException(SpikeFailure.InvalidName, relativePath, "rooted, drive-relative or stream path");
        }

        var parts = relativePath.Split(_platform.InputSeparators).ToList();
        var depth = 0;
        foreach (var part in parts)
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                // Lexical containment of the input itself, for every policy (follow trusts links, not input)
                if (--depth < 0)
                {
                    throw new SpikeAccessException(SpikeFailure.EscapesRoot, relativePath, "'..' above the root");
                }

                continue;
            }

            if (!_platform.IsValidName(part))
            {
                throw new SpikeAccessException(SpikeFailure.InvalidName, relativePath, part);
            }

            depth++;
        }

        return parts.Where(p => p.Length > 0).ToList();
    }
}
