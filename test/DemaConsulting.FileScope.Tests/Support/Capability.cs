namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Gates tests on capabilities of the machine: a missing capability skips the test locally and fails it when the
///     run requires it.
/// </summary>
/// <remarks>
///     A test that silently skips in CI gives no evidence; a test that fails on a developer machine without the
///     capability (for example symbolic links on Windows without Developer Mode) blocks local work. The run asks for
///     the failure by setting FILESCOPE_REQUIRE_LINKS=1, as the CI workflow does, and the gate uses the library's own
///     <see cref="ScratchDirectory.RequireLink(LinkKind)"/> and maps its <see cref="LinkUnavailableException"/> to a skip.
/// </remarks>
internal static class Capability
{
    /// <summary>
    ///     Requires a kind of link: skips the test when the machine cannot create it, and fails the test instead when the
    ///     run requires it.
    /// </summary>
    /// <param name="scratch">The scratch folder that probes the kind.</param>
    /// <param name="kind">The kind of link.</param>
    public static void RequireLink(ScratchDirectory scratch, LinkKind kind)
    {
        try
        {
            scratch.RequireLink(kind);
        }
        catch (LinkUnavailableException ex)
        {
            Assert.Skip(ex.Message);
        }
    }

    /// <summary>
    ///     Tells whether a kind of link can be created, using a private scratch folder.
    /// </summary>
    /// <param name="kind">The kind of link.</param>
    /// <returns>True when the kind can be created.</returns>
    public static bool CanCreateLink(LinkKind kind)
    {
        using var scratch = ScratchDirectory.Create("fs-cap-");
        return scratch.CanCreateLink(kind, out _);
    }
}
