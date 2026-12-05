namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Gates tests on capabilities of the machine: a missing capability skips the test locally and fails it in CI.
/// </summary>
/// <remarks>
///     A test that silently skips in CI gives no evidence; a test that fails on a developer machine without the
///     capability (for example symbolic links on Windows without Developer Mode) blocks local work. CI is detected by
///     the GITHUB_ACTIONS or CI environment variables.
/// </remarks>
internal static class Capability
{
    /// <summary>
    ///     Gets a value indicating whether the tests run in continuous integration.
    /// </summary>
    public static bool IsCi { get; } =
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")) ||
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"));

    /// <summary>
    ///     Requires a capability: skips the test locally and fails it in CI when the capability is missing.
    /// </summary>
    /// <param name="available">True when the capability is available.</param>
    /// <param name="reason">The capability, for the skip or failure message.</param>
    public static void Require(bool available, string reason)
    {
        if (available)
        {
            return;
        }

        if (IsCi)
        {
            Assert.Fail("Required capability is missing in CI: " + reason);
        }

        Assert.Skip("Capability unavailable on this machine: " + reason);
    }

    /// <summary>
    ///     Requires symbolic links (always available on Linux and macOS; on Windows they need a privilege).
    /// </summary>
    public static void RequireSymbolicLinks() =>
        Require(LinkFactory.CanCreateSymbolicLinks, "symbolic links (Windows needs Developer Mode or administrator rights)");
}
