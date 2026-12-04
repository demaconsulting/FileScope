// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

namespace DemaConsulting.FileScope.Spike;

/// <summary>
///     How symbolic links, junctions and other name-surrogate reparse points met while resolving a path are treated.
/// </summary>
internal enum LinkPolicy
{
    /// <summary>Refuse any link anywhere below the root.</summary>
    Block,

    /// <summary>Follow links only while every step stays under the root.</summary>
    Within,

    /// <summary>Follow every link (trusted mode); the input path is still confined lexically.</summary>
    Follow,
}

/// <summary>
///     Why a spike operation was refused.
/// </summary>
internal enum SpikeFailure
{
    /// <summary>The input name is rooted, drive-relative, an alternate data stream, or otherwise invalid.</summary>
    InvalidName,

    /// <summary>The path or a link target leads outside the root.</summary>
    EscapesRoot,

    /// <summary>A link was met under the block policy.</summary>
    LinkRefused,

    /// <summary>More than the maximum number of links were followed.</summary>
    TooManyLinks,

    /// <summary>A component does not exist.</summary>
    NotFound,

    /// <summary>An intermediate component is not a directory.</summary>
    NotDirectory,

    /// <summary>The final object is not a regular file.</summary>
    NotRegularFile,

    /// <summary>The destination of a create-new operation exists.</summary>
    AlreadyExists,

    /// <summary>The file has more than one hard link and the operation refuses hard-linked files.</summary>
    HardLinkRefused,

    /// <summary>The path of the opened handle is not under the root.</summary>
    VerificationFailed,
}

/// <summary>
///     The intent of an open, which selects access rights and type checks.
/// </summary>
internal enum OpenIntent
{
    /// <summary>A directory to continue the walk from or to enumerate.</summary>
    Directory,

    /// <summary>A regular file to read.</summary>
    ReadFile,

    /// <summary>Anything; the caller classifies the result.</summary>
    Any,
}

/// <summary>
///     The outcome of opening one child name relative to a directory handle without following links.
/// </summary>
internal enum ChildStatus
{
    /// <summary>The child was opened; the handle is valid.</summary>
    Opened,

    /// <summary>The child is a link; it was not followed.</summary>
    Link,

    /// <summary>The child does not exist.</summary>
    NotFound,

    /// <summary>A directory was required but the child is not one.</summary>
    NotDirectory,
}

/// <summary>
///     The kind of an opened object.
/// </summary>
internal enum NodeKind
{
    /// <summary>A regular file.</summary>
    File,

    /// <summary>A directory.</summary>
    Directory,

    /// <summary>Anything else (FIFO, device, socket).</summary>
    Other,
}

/// <summary>
///     Tuning switches for the spike.
/// </summary>
internal sealed class SpikeOptions
{
    /// <summary>Gets or sets a value indicating whether kernel fast paths (openat2, O_NOFOLLOW_ANY) are disabled.</summary>
    public bool ForceWalker { get; set; }

    /// <summary>Gets or sets a value indicating whether reads of files with more than one hard link are refused.</summary>
    public bool RefuseHardLinkedReads { get; set; }

    /// <summary>Gets or sets a value indicating whether replacing a file with more than one hard link is refused.</summary>
    public bool RefuseHardLinkedReplace { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether every opened handle is verified by its real path.</summary>
    public bool VerifyByHandle { get; set; } = true;
}

/// <summary>
///     The result of opening one child name.
/// </summary>
/// <param name="Status">The outcome.</param>
/// <param name="Handle">The opened handle when <paramref name="Status"/> is <see cref="ChildStatus.Opened"/>.</param>
/// <param name="Kind">The kind of the opened object.</param>
/// <param name="LinkTarget">The link target when known from the same handle (Windows), otherwise null.</param>
internal readonly record struct ChildResult(
    ChildStatus Status,
    Microsoft.Win32.SafeHandles.SafeFileHandle? Handle,
    NodeKind Kind,
    string? LinkTarget);

/// <summary>
///     Handle-derived facts about an opened object.
/// </summary>
/// <param name="Kind">The kind of the object.</param>
/// <param name="Device">The device or volume serial number.</param>
/// <param name="Index">The inode or file index.</param>
/// <param name="LinkCount">The number of hard links.</param>
internal readonly record struct NodeInfo(NodeKind Kind, ulong Device, ulong Index, long LinkCount);

/// <summary>
///     A refused spike operation.
/// </summary>
internal sealed class SpikeAccessException : IOException
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SpikeAccessException"/> class.
    /// </summary>
    /// <param name="failure">Why the operation was refused.</param>
    /// <param name="path">The input path.</param>
    /// <param name="detail">Extra detail.</param>
    public SpikeAccessException(SpikeFailure failure, string path, string detail)
        : base($"{failure}: '{path}' ({detail})")
    {
        Failure = failure;
        RequestedPath = path;
    }

    /// <summary>Gets why the operation was refused.</summary>
    public SpikeFailure Failure { get; }

    /// <summary>Gets the input path.</summary>
    public string RequestedPath { get; }
}

/// <summary>
///     An opened file plus the evidence of how it was opened.
/// </summary>
internal sealed class SpikeReadResult : IDisposable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SpikeReadResult"/> class.
    /// </summary>
    /// <param name="stream">The read stream.</param>
    /// <param name="realPath">The handle-derived real path, or null when the platform cannot report it.</param>
    /// <param name="linkCount">The hard link count.</param>
    /// <param name="mechanism">The mechanism that opened the file.</param>
    public SpikeReadResult(Stream stream, string? realPath, long linkCount, string mechanism)
    {
        Stream = stream;
        RealPath = realPath;
        LinkCount = linkCount;
        Mechanism = mechanism;
    }

    /// <summary>Gets the read stream.</summary>
    public Stream Stream { get; }

    /// <summary>Gets the handle-derived real path, or null.</summary>
    public string? RealPath { get; }

    /// <summary>Gets the hard link count.</summary>
    public long LinkCount { get; }

    /// <summary>Gets the mechanism that opened the file (openat2, O_NOFOLLOW_ANY, walker, follow).</summary>
    public string Mechanism { get; }

    /// <summary>Reads the whole file as UTF-8 text.</summary>
    /// <returns>The text.</returns>
    public string ReadAllText()
    {
        using var reader = new StreamReader(Stream, System.Text.Encoding.UTF8, false, 4096, leaveOpen: true);
        return reader.ReadToEnd();
    }

    /// <inheritdoc/>
    public void Dispose() => Stream.Dispose();
}

/// <summary>
///     One entry found by enumeration.
/// </summary>
/// <param name="RelativePath">The logical path relative to the root, with forward slashes.</param>
/// <param name="Kind">What the entry is or why it was skipped.</param>
/// <param name="Detail">Extra detail (refusal reason).</param>
internal readonly record struct SpikeEntry(string RelativePath, SpikeEntryKind Kind, string Detail);

/// <summary>
///     The classification of an enumerated entry.
/// </summary>
internal enum SpikeEntryKind
{
    /// <summary>A regular file (reached directly or through an accepted link).</summary>
    File,

    /// <summary>A directory (reached directly or through an accepted link) that was descended.</summary>
    Directory,

    /// <summary>A link that was not followed (block policy).</summary>
    LinkSkipped,

    /// <summary>A link or directory that was refused (escape, too many links).</summary>
    Refused,

    /// <summary>A directory already visited (cycle) that was not descended again.</summary>
    CycleSkipped,

    /// <summary>Something else (FIFO, device) that was listed but not opened as a file.</summary>
    Other,
}
