namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Test helpers over the public scope.
/// </summary>
internal static class ScopeTestExtensions
{
    /// <summary>
    ///     Reads a file through a scope, returning its text or the refusal fault.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path as written.</param>
    /// <returns>"read:{text}" when allowed, otherwise "refused:{fault}".</returns>
    public static string Outcome(this Scope scope, string path) =>
        scope.TryReadAllText(path, out var text, out var decision) ? "read:" + text : "refused:" + decision.Fault;

    /// <summary>
    ///     Reads a file through the scope's stream entry point (<see cref="Scope.TryOpenRead"/>), returning its text or the
    ///     refusal fault, in the form of <see cref="Outcome(Scope, string)"/>.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path as written.</param>
    /// <returns>"read:{text}" when allowed, otherwise "refused:{fault}".</returns>
    public static string StreamOutcome(this Scope scope, string path)
    {
        if (!scope.TryOpenRead(path, out var file, out var decision))
        {
            return "refused:" + decision.Fault;
        }

        using (file)
        {
            using var reader = new StreamReader(file.Stream);
            return "read:" + reader.ReadToEnd();
        }
    }

    /// <summary>
    ///     Reads a file through the scope as a resource resolver (<see cref="Scope.TryOpen"/>, a reference from the root),
    ///     returning its text or the refusal fault, in the form of <see cref="Outcome(Scope, string)"/>.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="reference">The reference as written.</param>
    /// <returns>"read:{text}" when allowed, otherwise "refused:{fault}".</returns>
    public static string ResolverOutcome(this Scope scope, string reference)
    {
        if (!scope.TryOpen(reference, ContentLocation.Root, out var resource, out var decision))
        {
            return "refused:" + decision.Fault;
        }

        using (resource)
        {
            using var reader = new StreamReader(resource.Stream);
            return "read:" + reader.ReadToEnd();
        }
    }

    /// <summary>
    ///     Writes a file through a scope, returning "written" or the refusal fault.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path as written.</param>
    /// <param name="text">The content.</param>
    /// <returns>"written" when allowed, otherwise "refused:{fault}".</returns>
    public static string WriteOutcome(this Scope scope, string path, string text) =>
        scope.TryWriteAllText(path, text, out var decision) ? "written" : "refused:" + decision.Fault;

    /// <summary>
    ///     Reads a file that another handle may hold open for writing, sharing read, write, and deletion so that the read
    ///     succeeds on Windows while a stream returned by <c>CreateOrReplace</c> is still open (its handle holds delete
    ///     access, so a reader that does not share deletion, such as the scope's own reads, gets a sharing violation).
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <returns>The text of the file.</returns>
    public static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
