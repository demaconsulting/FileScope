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
    ///     Writes a file through a scope, returning "written" or the refusal fault.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path as written.</param>
    /// <param name="text">The content.</param>
    /// <returns>"written" when allowed, otherwise "refused:{fault}".</returns>
    public static string WriteOutcome(this Scope scope, string path, string text) =>
        scope.TryWriteAllText(path, text, out var decision) ? "written" : "refused:" + decision.Fault;
}
