namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Declares the test collection of the tests that change the process-wide <c>DEMA_KEEP_TEMP</c> environment variable.
/// </summary>
/// <remarks>
///     A set <c>DEMA_KEEP_TEMP</c> makes every scratch folder disposed in the process stay on disk, so the collection must
///     not run alongside any other collection: a test elsewhere that checks its scratch folder is removed on disposal would
///     fail while the variable is set. xUnit runs a collection with parallelization disabled on its own, after the
///     parallel collections finish. The definition must be in the test assembly that uses the collection.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class KeepTempEnvironment
{
    /// <summary>
    ///     The name of the collection, used in the <see cref="CollectionAttribute"/> of each member class.
    /// </summary>
    public const string Name = "KeepTempEnvironment";

    /// <summary>
    ///     Prevents instances: the class only carries the definition, and xUnit never creates it.
    /// </summary>
    private KeepTempEnvironment()
    {
    }
}
