namespace DemaConsulting.FileScope;

/// <summary>
///     What a validated name is used for, which decides how strict the contract of <see cref="NativeComponent"/> is.
/// </summary>
internal enum NameUse
{
    /// <summary>A name that is looked up, opened, read, deleted, inspected, or renamed from.</summary>
    Existing,

    /// <summary>A name that FileScope proposes to create, or to rename to.</summary>
    New,
}

/// <summary>
///     The one contract of a single native name component: the name that a policy decision is made on is exactly the
///     name that the operating system is asked to act on, or the operation is refused.
/// </summary>
/// <remarks>
///     <para>
///         A native call takes a name as text the marshaller converts: a length stored in 16 bits wraps, a NUL ends a
///         string early, and a lone surrogate becomes another character. Each of those makes the call act on a name
///         other than the one that was checked (the name decided is not the name acted on). So every component is
///         validated here before a policy decision uses it, and again at every primitive boundary before a native call,
///         and a component that does not satisfy the contract is refused (<see cref="PathFault.InvalidName"/>, or
///         <see cref="PathFault.TooLong"/> for the length rule) and never repaired, truncated, or normalized. A
///         normalized, case-folded, or otherwise derived key is a policy value and is never sent to the operating
///         system.
///     </para>
///     <para>
///         The contract is a lexical rule with no input or output, so it is a function from the name and the rules to a
///         fault rather than a wrapper type: the primitives interface takes plain strings, and one validating function
///         at every boundary guarantees the rule without changing every caller. Stateless and thread-safe.
///     </para>
/// </remarks>
internal static class NativeComponent
{
    /// <summary>The longest Windows name component, in UTF-16 code units (the same limit as the portable rule).</summary>
    internal const int MaxNameUnits = 255;

    /// <summary>The longest Linux or macOS name component, in UTF-8 bytes (<c>NAME_MAX</c>).</summary>
    internal const int MaxNameBytes = 255;

    /// <summary>
    ///     The largest byte length of a <c>UNICODE_STRING</c>: its length is a 16-bit even number of bytes, so 65,534.
    /// </summary>
    internal const int MaxUnicodeStringBytes = 65534;

    /// <summary>The longest Windows path in its extended form, in UTF-16 code units.</summary>
    internal const int MaxFullPathUnits = 32767;

    /// <summary>
    ///     The longest prefix the extended form adds to a fully qualified path (<c>\\?\UNC\</c> for a network path), in
    ///     UTF-16 code units, so one limit holds for every way a primitive opens the path.
    /// </summary>
    private const int ExtendedPrefixUnits = 8;

    /// <summary>The hint of every structural refusal.</summary>
    private const string InvalidNameHint =
        "a name is one component: it cannot be empty, '.' or '..', or contain NUL, a separator, or an invalid character";

    /// <summary>The characters a Windows name never contains, besides NUL and the separators.</summary>
    private const string WindowsForbidden = ":*?\"<>|";

    /// <summary>
    ///     Checks one name component against the contract.
    /// </summary>
    /// <remarks>
    ///     A name is refused when it is empty, '.', or '..'; contains NUL or a separator ('/' for the POSIX rules, '/' and
    ///     '\' for the Windows rules); on Windows contains ':' (an alternate-stream selector) or one of '* ? " &lt; &gt; |';
    ///     on Linux and macOS is not valid UTF-8 text (an unpaired surrogate cannot be encoded, and the marshaller would
    ///     substitute U+FFFD, another name) or is longer than 255 bytes in UTF-8; on Windows is longer than 255 UTF-16
    ///     code units. A Windows name is otherwise any sequence of code units, as NTFS stores it (an unpaired surrogate
    ///     is a legal name, issue 44). For <see cref="NameUse.New"/> the Windows rule is stricter: no character below
    ///     U+0020 and no trailing dot or space, which Win32 path handling removes silently. A trailing dot or space of an
    ///     <see cref="NameUse.Existing"/> name is accepted, because every NT call is literal and a stored name may end in
    ///     one.
    /// </remarks>
    /// <param name="name">The name. Must not be null.</param>
    /// <param name="rules">The rules of the platform the name is sent to.</param>
    /// <param name="use">Whether the name exists or is proposed.</param>
    /// <returns>
    ///     <see cref="PathFault.None"/> when the name satisfies the contract, <see cref="PathFault.TooLong"/> for the
    ///     length rule, and <see cref="PathFault.InvalidName"/> for every other violation.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> or <paramref name="rules"/> is null.</exception>
    internal static PathFault Check(string name, PathRules rules, NameUse use)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(rules);

        if (name.Length == 0 || name is "." or "..")
        {
            return PathFault.InvalidName;
        }

        return rules.IsWindows ? CheckWindows(name, use) : CheckPosix(name);
    }

    /// <summary>
    ///     Validates one name component and returns it unchanged, or refuses it.
    /// </summary>
    /// <param name="name">The name. Must not be null.</param>
    /// <param name="rules">The rules of the platform the name is sent to.</param>
    /// <param name="use">Whether the name exists or is proposed.</param>
    /// <returns>The same instance that was passed in.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> or <paramref name="rules"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidName"/> or <see cref="PathFault.TooLong"/> when the name does not
    ///     satisfy the contract (see <see cref="Check"/>).
    /// </exception>
    internal static string Require(string name, PathRules rules, NameUse use)
    {
        var fault = Check(name, rules, use);
        if (fault != PathFault.None)
        {
            throw Refusal(fault, name);
        }

        return name;
    }

    /// <summary>
    ///     Checks a relative path that is sent to the operating system as one string (the kernel's whole-path resolve).
    /// </summary>
    /// <remarks>
    ///     Every component is an <see cref="NameUse.Existing"/> name: the path is not empty, does not start with '/',
    ///     has no empty component, and no '.' or '..' component, so the kernel resolves exactly the components that were
    ///     decided on and none that were dropped or added.
    /// </remarks>
    /// <param name="relative">The components joined with '/'. Must not be null.</param>
    /// <param name="rules">The rules of the platform the path is sent to.</param>
    /// <returns>The first violation, or <see cref="PathFault.None"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relative"/> or <paramref name="rules"/> is null.</exception>
    internal static PathFault CheckRelativePath(string relative, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(rules);

        if (relative.Length == 0)
        {
            return PathFault.InvalidName;
        }

        var start = 0;
        while (true)
        {
            var end = relative.IndexOf('/', start);
            var component = end < 0 ? relative[start..] : relative[start..end];
            var fault = Check(component, rules, NameUse.Existing);
            if (fault != PathFault.None || end < 0)
            {
                return fault;
            }

            start = end + 1;
        }
    }

    /// <summary>
    ///     Checks a fully qualified path that is sent to the operating system as one string.
    /// </summary>
    /// <remarks>
    ///     The path is not empty and contains no NUL (which would end the string early). On Windows its length in the
    ///     extended form is at most 32,767 UTF-16 code units, and it does not already carry an extended or device prefix
    ///     (<c>\\?\</c> or <c>\\.\</c>), which the primitives add themselves. On Linux and macOS it is valid UTF-8 text
    ///     (no unpaired surrogate); the length is left to the kernel, which refuses an over-long path instead of cutting
    ///     it.
    /// </remarks>
    /// <param name="path">The path. Must not be null.</param>
    /// <param name="rules">The rules of the platform the path is sent to.</param>
    /// <returns>The violation, or <see cref="PathFault.None"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="rules"/> is null.</exception>
    internal static PathFault CheckFullPath(string path, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(rules);

        if (path.Length == 0 || path.Contains('\0', StringComparison.Ordinal))
        {
            return PathFault.InvalidName;
        }

        if (rules.IsWindows)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                return PathFault.InvalidName;
            }

            return path.Length + ExtendedPrefixUnits > MaxFullPathUnits ? PathFault.TooLong : PathFault.None;
        }

        return TryGetUtf8Length(path, out _) ? PathFault.None : PathFault.InvalidName;
    }

    /// <summary>
    ///     Validates a fully qualified path and returns it unchanged, or refuses it.
    /// </summary>
    /// <param name="path">The path. Must not be null.</param>
    /// <param name="rules">The rules of the platform the path is sent to.</param>
    /// <returns>The same instance that was passed in.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> or <paramref name="rules"/> is null.</exception>
    /// <exception cref="PathException">Thrown when the path does not satisfy <see cref="CheckFullPath"/>.</exception>
    internal static string RequireFullPath(string path, PathRules rules)
    {
        var fault = CheckFullPath(path, rules);
        if (fault != PathFault.None)
        {
            throw Refusal(fault, path);
        }

        return path;
    }

    /// <summary>
    ///     Returns the byte length of a name for a Windows <c>UNICODE_STRING</c>, checked, never wrapped.
    /// </summary>
    /// <remarks>
    ///     The length field of a <c>UNICODE_STRING</c> is 16 bits, so a name of 32,768 code units has a length that a
    ///     plain cast turns into zero and a name of 32,779 units into 22: the call then names something else. The length
    ///     is refused instead.
    /// </remarks>
    /// <param name="name">The name. Must not be null.</param>
    /// <returns>Twice the number of UTF-16 code units, at most 65,534.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null.</exception>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.TooLong"/> above 65,534 bytes.</exception>
    internal static ushort ToUnicodeStringBytes(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var bytes = (long)name.Length * 2;
        if (bytes > MaxUnicodeStringBytes)
        {
            throw Refusal(PathFault.TooLong, name);
        }

        return checked((ushort)bytes);
    }

    /// <summary>
    ///     Measures a name as UTF-8, failing for text that cannot be encoded without substitution.
    /// </summary>
    /// <param name="name">The name. Must not be null.</param>
    /// <param name="bytes">The length in bytes when the text is valid; otherwise zero.</param>
    /// <returns>False when the text holds an unpaired surrogate, which the marshaller would replace with U+FFFD.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null.</exception>
    internal static bool TryGetUtf8Length(string name, out int bytes)
    {
        ArgumentNullException.ThrowIfNull(name);

        long total = 0;
        var index = 0;
        while (index < name.Length)
        {
            var c = name[index];
            if (!char.IsSurrogate(c))
            {
                total += Utf8Length(c);
                index++;
            }
            else if (char.IsHighSurrogate(c) && index + 1 < name.Length && char.IsLowSurrogate(name[index + 1]))
            {
                total += 4;
                index += 2;
            }
            else
            {
                bytes = 0;
                return false;
            }
        }

        bytes = (int)Math.Min(total, int.MaxValue);
        return true;
    }

    /// <summary>
    ///     Gets the number of UTF-8 bytes of a character that is not a surrogate.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns>One, two, or three.</returns>
    private static int Utf8Length(char c)
    {
        if (c < 0x80)
        {
            return 1;
        }

        return c < 0x800 ? 2 : 3;
    }

    /// <summary>
    ///     Applies the Windows rules to a non-empty name that is not '.' or '..'.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="use">Whether the name exists or is proposed.</param>
    /// <returns>The violation, or <see cref="PathFault.None"/>.</returns>
    private static PathFault CheckWindows(string name, NameUse use)
    {
        foreach (var c in name)
        {
            if (c == '\0' || c == '/' || c == '\\' || WindowsForbidden.Contains(c, StringComparison.Ordinal))
            {
                return PathFault.InvalidName;
            }

            if (use == NameUse.New && c < ' ')
            {
                return PathFault.InvalidName;
            }
        }

        if (name.Length > MaxNameUnits)
        {
            return PathFault.TooLong;
        }

        return use == NameUse.New && name[^1] is '.' or ' ' ? PathFault.InvalidName : PathFault.None;
    }

    /// <summary>
    ///     Applies the Linux and macOS rules to a non-empty name that is not '.' or '..'.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The violation, or <see cref="PathFault.None"/>.</returns>
    private static PathFault CheckPosix(string name)
    {
        if (name.Contains('\0', StringComparison.Ordinal) || name.Contains('/', StringComparison.Ordinal))
        {
            return PathFault.InvalidName;
        }

        if (!TryGetUtf8Length(name, out var bytes))
        {
            return PathFault.InvalidName;
        }

        return bytes > MaxNameBytes ? PathFault.TooLong : PathFault.None;
    }

    /// <summary>
    ///     Builds the refusal for a fault.
    /// </summary>
    /// <param name="fault">The violated rule.</param>
    /// <param name="input">The text that violated it.</param>
    /// <returns>The exception to throw.</returns>
    private static PathException Refusal(PathFault fault, string input) =>
        new(fault, input, fault == PathFault.InvalidName ? InvalidNameHint : null);
}
