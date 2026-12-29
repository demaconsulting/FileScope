namespace DemaConsulting.FileScope;

/// <summary>
///     Safe, consistent file and path access: <c>Scope</c> resolves paths against an explicit base folder, applies a
///     chosen policy for symbolic links and junctions, and decides every read, write, listing and deletion on the entry
///     it actually opened. Start at <c>Scope.Trusted</c> (a command-line tool) or <c>Scope.Contained</c> (an agent host
///     confined to its roots); <c>FsPath</c> joins, normalizes and resolves path text without touching the disk; and
///     <c>Scope.Glob</c> selects files with a <c>PatternList</c> of glob patterns, which also matches paths in memory.
///     <c>IResourceResolver</c> reads the content that a document references (an image, an include) from a
///     <c>Scope</c>, from <c>MemoryResources</c>, or from anything a host supplies.
/// </summary>
/// <remarks>
///     <para>
///         Key rules: a scope never resolves against the process working directory. A trusted scope
///         (<c>LinkMode.Follow</c>) follows links wherever they lead and enforces no roots. A contained scope confines
///         every operation to its roots and checks the handle it opened, not the path text: <c>LinkMode.Within</c>
///         follows a link only when its final target is under a root, <c>LinkMode.Block</c> refuses every link, and
///         both refuse a file with more than one hard link unless <c>ScopeOptions.AllowHardLinks</c> is set. Writes
///         replace the destination atomically and never write in place: a hard link has only its name replaced, and a
///         link at the written name follows the link mode (refused by <c>Block</c>, its target replaced by
///         <c>Within</c> when under a folder root, the name replaced by <c>Follow</c>).
///     </para>
///     <para>
///         Reads, writes, listings and deletions have a throwing form and a <c>Try</c> form. The throwing form raises
///         <c>PathException</c> for an invalid path and <c>PathAccessException</c> for a refusal; the <c>Try</c> form
///         returns false with a <c>PathDecision</c> whose <c>Fault</c> (a <c>PathFault</c>) and <c>Message</c> say why.
///         A contained scope fails closed on network and unknown file systems unless
///         <c>ScopeOptions.AcceptReducedGuarantees</c> is set, and then every operation that loses a guarantee reports
///         it.
///     </para>
///     <para>
///         Glob patterns use '*', '**', '?', '[...]' and, with <c>GlobOptions.Braces</c>, '{a,b}'; a <c>PatternList</c>
///         is evaluated in order and a pattern written with '!' excludes. Matching ignores case by default on every
///         operating system. <c>Scope.Glob</c> walks loop-safely through the scope's link mode, does not enter links it
///         finds unless <c>GlobOptions.FollowLinks</c> is set, and returns sorted <c>GlobResult.Matches</c> with
///         <c>Diagnostics</c> instead of throwing for an entry it could not use.
///     </para>
///     <para>
///         A resolver turns a reference, as a document wrote it, into an opened <c>Resource</c>:
///         <c>IResourceResolver.TryOpen(reference, referrer, ...)</c> takes the <c>ContentLocation</c> of the referring
///         file, classifies the reference itself (a remote, network, device or stream reference is refused before any
///         I/O), reports a miss as <c>PathFault.NotFound</c> and every other fault as a refusal, and never throws for
///         either. <c>Scope</c> is a resolver with the same handle-based decisions as <c>TryOpenRead</c>;
///         <c>MemoryResources</c> holds content with no file system; <c>Overlay</c>, <c>WithLimits</c>,
///         <c>Recording</c>, <c>Filter</c>, <c>WithSearchFolders</c> and <c>WithCancellation</c> are decorators that
///         never weaken the resolver they wrap.
///     </para>
/// </remarks>
/// <example>
///     Read, write, and glob through a trusted scope, then confine an agent's request to its workspace.
///     <code language="csharp">
/// using System;
/// using System.IO;
/// using DemaConsulting.FileScope;
///
/// using var scope = Scope.Trusted(Environment.CurrentDirectory);
/// scope.WriteAllText("reports/summary.md", scope.ReadAllText("docs/input.md"));
///
/// // Select files with ordered glob patterns; problems are diagnostics, not exceptions
/// var docs = scope.Glob(PatternList.Of("docs/**/*.md", "!docs/generated/**"));
/// foreach (var diagnostic in docs.Diagnostics)
/// {
///     Console.Error.WriteLine($"Warning: {diagnostic.Message}");
/// }
///
/// // An absolute workspace folder on every platform; a contained scope opens its roots, so the folder must exist
/// var workspaceFolder = Path.GetFullPath("agent-workspace", Path.GetTempPath());
/// Directory.CreateDirectory(workspaceFolder);
/// using var workspace = Scope.Contained(workspaceFolder, ["."], LinkMode.Within);
/// if (!workspace.TryReadAllText("../secrets.txt", out var content, out var decision))
/// {
///     Console.WriteLine($"Refused ({decision.Fault}): {decision.Message}");
/// }
///
/// var output = FsPath.Join(workspaceFolder, "reports", "summary.md");
/// </code>
/// </example>
internal static class NamespaceDoc
{
}
