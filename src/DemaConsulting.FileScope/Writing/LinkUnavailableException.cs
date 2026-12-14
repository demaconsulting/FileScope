namespace DemaConsulting.FileScope;

/// <summary>
///     Thrown by <see cref="ScratchDirectory.RequireLink(LinkKind)"/> when a kind of link cannot be created on this machine and
///     the run does not require it, so the test should be skipped.
/// </summary>
/// <remarks>
///     FileScope depends on no test framework, so it cannot skip a test itself. A one-line adapter catches this
///     exception and calls the framework's skip (for example <c>Assert.Skip(ex.Message)</c> in xUnit v3 or
///     <c>Assert.Inconclusive(ex.Message)</c> in MSTest). When the run requires the link
///     (<see cref="ScratchDirectory.IsLinkRequired(LinkKind)"/>), <see cref="ScratchDirectory.RequireLink(LinkKind)"/> throws an
///     <see cref="InvalidOperationException"/> instead, which every framework reports as a failure.
/// </remarks>
public class LinkUnavailableException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="LinkUnavailableException"/> class.
    /// </summary>
    /// <param name="kind">The kind of link that cannot be created.</param>
    /// <param name="reason">Why the kind cannot be created. Must not be null.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reason"/> is null.</exception>
    public LinkUnavailableException(LinkKind kind, string reason)
        : base($"The kind of link ({kind}) cannot be created on this machine: {reason}")
    {
        ArgumentNullException.ThrowIfNull(reason);
        Kind = kind;
        Reason = reason;
    }

    /// <summary>
    ///     Gets the kind of link that cannot be created.
    /// </summary>
    public LinkKind Kind { get; }

    /// <summary>
    ///     Gets why the kind of link cannot be created.
    /// </summary>
    public string Reason { get; }
}
