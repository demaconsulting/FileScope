using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The single rule FileScope uses to decide whether two paths name the same entry.
/// </summary>
/// <remarks>
///     Windows and macOS file systems ignore case and Linux file systems do not; macOS file systems also ignore the
///     Unicode normalization form of a name. Using one comparer for every equality, dictionary key, containment test,
///     and deduplication removes the conflicting case rules found across the consuming tools. Stateless and
///     thread-safe.
/// </remarks>
public static class PathIdentity
{
    /// <summary>
    ///     Gets the comparer for paths on the current operating system: ordinal ignoring case on Windows, ordinal
    ///     ignoring case after Unicode normalization form C on macOS, and ordinal on Linux.
    /// </summary>
    public static StringComparer Comparer { get; } = ForRule(IdentityRules.Current);

    /// <summary>
    ///     Gets the string comparison matching <see cref="Comparer"/>: <see cref="StringComparison.OrdinalIgnoreCase"/>
    ///     on Windows and macOS and <see cref="StringComparison.Ordinal"/> on Linux.
    /// </summary>
    /// <remarks>
    ///     A <see cref="StringComparison"/> cannot express Unicode normalization; on macOS compare the results of
    ///     <see cref="Prepare(string)"/> or use <see cref="Comparer"/> when names may differ in normalization form.
    /// </remarks>
    public static StringComparison Comparison { get; } = ComparisonFor(IdentityRules.Current);

    /// <summary>
    ///     Prepares text for comparison with <see cref="Comparison"/>: Unicode normalization form C on macOS and the
    ///     text unchanged elsewhere.
    /// </summary>
    /// <param name="path">The path text. Must not be null.</param>
    /// <returns>The prepared text.</returns>
    internal static string Prepare(string path) => Prepare(path, IdentityRules.Current);

    /// <summary>
    ///     Prepares text for comparison under a rule.
    /// </summary>
    /// <param name="path">The path text. Must not be null.</param>
    /// <param name="rule">The identity rule.</param>
    /// <returns>Normalization form C for <see cref="IdentityRule.IgnoreCaseNormalized"/>, else the text unchanged.</returns>
    internal static string Prepare(string path, IdentityRule rule) =>
        rule == IdentityRule.IgnoreCaseNormalized && !path.IsNormalized(NormalizationForm.FormC)
            ? path.Normalize(NormalizationForm.FormC)
            : path;

    /// <summary>
    ///     Creates the comparer for an identity rule.
    /// </summary>
    /// <param name="rule">The identity rule.</param>
    /// <returns>The comparer.</returns>
    internal static StringComparer ForRule(IdentityRule rule) => rule switch
    {
        IdentityRule.Ordinal => StringComparer.Ordinal,
        IdentityRule.IgnoreCase => StringComparer.OrdinalIgnoreCase,
        _ => NormalizedIgnoreCaseComparer.Instance,
    };

    /// <summary>
    ///     Returns the string comparison for an identity rule (applied to prepared text).
    /// </summary>
    /// <param name="rule">The identity rule.</param>
    /// <returns>The comparison.</returns>
    internal static StringComparison ComparisonFor(IdentityRule rule) =>
        rule == IdentityRule.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    ///     Compares names by ordinal value ignoring case after Unicode normalization form C, the identity rule of macOS.
    /// </summary>
    private sealed class NormalizedIgnoreCaseComparer : StringComparer
    {
        /// <summary>
        ///     The single instance; the comparer has no state.
        /// </summary>
        public static readonly NormalizedIgnoreCaseComparer Instance = new();

        /// <inheritdoc/>
        public override int Compare(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Compare(
            x is null ? null : Prepare(x, IdentityRule.IgnoreCaseNormalized),
            y is null ? null : Prepare(y, IdentityRule.IgnoreCaseNormalized));

        /// <inheritdoc/>
        public override bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(
            x is null ? null : Prepare(x, IdentityRule.IgnoreCaseNormalized),
            y is null ? null : Prepare(y, IdentityRule.IgnoreCaseNormalized));

        /// <inheritdoc/>
        public override int GetHashCode(string obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            return StringComparer.OrdinalIgnoreCase.GetHashCode(Prepare(obj, IdentityRule.IgnoreCaseNormalized));
        }
    }
}

/// <summary>
///     The identity rules of the supported operating systems.
/// </summary>
internal enum IdentityRule
{
    /// <summary>Exact ordinal comparison (Linux).</summary>
    Ordinal,

    /// <summary>Ordinal comparison ignoring case (Windows).</summary>
    IgnoreCase,

    /// <summary>Ordinal comparison ignoring case after Unicode normalization form C (macOS).</summary>
    IgnoreCaseNormalized,
}

/// <summary>
///     Selects the identity rule of the current operating system.
/// </summary>
internal static class IdentityRules
{
    /// <summary>
    ///     Gets the identity rule of the current operating system.
    /// </summary>
    public static IdentityRule Current { get; } = Select();

    /// <summary>
    ///     Selects the identity rule of the current operating system.
    /// </summary>
    /// <returns>Ignore case on Windows, ignore case after normalization on macOS, and ordinal elsewhere.</returns>
    private static IdentityRule Select()
    {
        if (OperatingSystem.IsWindows())
        {
            return IdentityRule.IgnoreCase;
        }

        return OperatingSystem.IsMacOS() ? IdentityRule.IgnoreCaseNormalized : IdentityRule.Ordinal;
    }
}
