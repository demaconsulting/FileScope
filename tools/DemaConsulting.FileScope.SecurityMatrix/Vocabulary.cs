namespace DemaConsulting.FileScope.SecurityMatrix;

/// <summary>
///     The closed vocabulary of scenarios: every word that a scenario of the matrix may use, which the executor of the
///     tests maps to a fixture and a call. A word that is not here fails the check, so a typo never silently runs
///     another scenario.
/// </summary>
internal static class Vocabulary
{
    /// <summary>The operations.</summary>
    public static readonly IReadOnlySet<string> Ops = new HashSet<string>
    {
        "read", "write", "create-new", "create-folder", "delete", "delete-tree", "delete-if", "delete-empty", "move",
        "list", "info", "real-path", "create-scope",
    };

    /// <summary>The ways the final name is reached.</summary>
    public static readonly IReadOnlySet<string> Ways = new HashSet<string>
    {
        "plain", "missing", "link-in", "link-out", "escape", "mount", "network",
    };

    /// <summary>The entries that can stand at a final name or at the destination of a move.</summary>
    public static readonly IReadOnlySet<string> Entries = new HashSet<string>
    {
        "missing", "file", "folder", "link-in", "link-out", "link-ro", "link-hard", "dangling-parent", "dangling-no-parent",
        "hard", "folder-link-in", "folder-link-out",
    };

    /// <summary>The named fixtures.</summary>
    public static readonly IReadOnlySet<string> Trees = new HashSet<string>
    {
        "plain", "names", "mounts", "other-volume", "roots", "roots-hard", "roots-file-links", "deny", "deny-links", "deny-hard", "deny-hard-alias",
        "invalid-injected", "invalid-disk", "deny-fat", "scope-nested-link-in",
        "scope-nested-link-out", "root-on-network", "file-root-only",
    };

    /// <summary>The options of a scope.</summary>
    public static readonly IReadOnlySet<string> Options = new HashSet<string>
    {
        "read-only", "allow-hard-links", "accept-reduced",
    };

    /// <summary>The kinds of exception that a row can declare, by identifier.</summary>
    public static readonly IReadOnlySet<string> ExceptionKinds = new HashSet<string>
    {
        ConfigError, NotApplicable, KindDifference, OptionRow, FixtureSubstitute, NameRule, PlatformDifference,
    };

    /// <summary>The faults of a name rule: a spelling refused by its form before anything is looked up.</summary>
    public static readonly IReadOnlySet<string> NameRuleFaults = new HashSet<string>
    {
        "InvalidName", "AlternateStream", "ShortName", "ReservedName", "TooLong",
    };

    /// <summary>A cell that is no access decision because the call or the scope is a configuration error.</summary>
    public const string ConfigError = "config-error";

    /// <summary>A cell with nothing to decide at its level.</summary>
    public const string NotApplicable = "not-applicable";

    /// <summary>A row that is allowed at two levels with a different kind of action.</summary>
    public const string KindDifference = "kind-difference";

    /// <summary>A row that sets an option of the scope, so its levels are comparable only for equal options.</summary>
    public const string OptionRow = "option-row";

    /// <summary>A cell run on a stated stand-in because its level cannot build the fixture.</summary>
    public const string FixtureSubstitute = "fixture-substitute";

    /// <summary>A spelling refused by a name rule instead of the decision of the base row.</summary>
    public const string NameRule = "name-rule";

    /// <summary>A cell whose outcome differs on a platform, which the cell states by condition.</summary>
    public const string PlatformDifference = "platform-difference";
}
