namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Unit tests of the NativeComponent unit: the contract of a single native name component (structure, length,
///     encoding, the stricter rule of a proposed name, whole relative and full paths, and the checked 16-bit length).
/// </summary>
public class NativeComponentTests
{
    /// <summary>
    ///     Validates that an empty name, '.', and '..' are never a name, under either rule set and for either use.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_EmptyDotAndDotDot_InvalidName()
    {
        // Act / Assert: every combination of rules and use refuses the three forms
        Assert.Multiple(new[] { string.Empty, ".", ".." }
            .SelectMany(name => new[] { PathRules.Windows, PathRules.Posix }
                .SelectMany(rules => new[] { NameUse.Existing, NameUse.New }.Select(use => (Action)(() =>
                    AssertFault(PathFault.InvalidName, NativeComponent.Check(name, rules, use), $"'{name}'")))))
            .ToArray());
    }

    /// <summary>
    ///     Validates that a name with an embedded NUL is refused: the native call would cut the string at the NUL and act
    ///     on a shorter name than the one that was decided on.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_EmbeddedNul_InvalidName()
    {
        // Act / Assert
        Assert.Multiple(new[] { PathRules.Windows, PathRules.Posix }.Select(rules => (Action)(() =>
        {
            Assert.Equal(PathFault.InvalidName, NativeComponent.Check("secret\0.txt", rules, NameUse.Existing));
            Assert.Equal(PathFault.InvalidName, NativeComponent.Check("\0", rules, NameUse.Existing));
            Assert.Equal(PathFault.InvalidName, NativeComponent.Check("a\0", rules, NameUse.New));
        })).ToArray());
    }

    /// <summary>
    ///     Validates that '/' separates under both rule sets and '\' only under the Windows rules, where it is ordinary
    ///     data on Linux and macOS.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_Separators_PerRules()
    {
        // Act / Assert
        Assert.Equal(PathFault.InvalidName, NativeComponent.Check("a/b", PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.InvalidName, NativeComponent.Check("a/b", PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.InvalidName, NativeComponent.Check(@"a\b", PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.None, NativeComponent.Check(@"a\b", PathRules.Posix, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that the Windows rules refuse the alternate-stream selector and the wildcard characters, which the
    ///     Linux and macOS rules accept as ordinary data.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_WindowsColonAndWildcards_InvalidName()
    {
        // Act / Assert
        Assert.Multiple(new[] { "a:b", "a:", "*", "a?b", "a\"b", "a<b", "a>b", "a|b" }.Select(name => (Action)(() =>
        {
            AssertFault(PathFault.InvalidName, NativeComponent.Check(name, PathRules.Windows, NameUse.Existing), name);
            AssertFault(PathFault.None, NativeComponent.Check(name, PathRules.Posix, NameUse.Existing), name);
        })).ToArray());
    }

    /// <summary>
    ///     Validates that a Windows name of 255 UTF-16 code units is accepted and one of 256 is refused with TooLong,
    ///     counting code units (a supplementary character is two).
    /// </summary>
    [Fact]
    public void NativeComponent_Check_WindowsLength_255Accepted_256TooLong()
    {
        // Act / Assert
        Assert.Equal(PathFault.None, NativeComponent.Check(new string('a', 255), PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(new string('a', 256), PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(new string('a', 256), PathRules.Windows, NameUse.New));
        Assert.Equal(PathFault.None, NativeComponent.Check(string.Concat(Enumerable.Repeat("\U0001F600", 127)) + "a", PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(string.Concat(Enumerable.Repeat("\U0001F600", 128)), PathRules.Windows, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that a name that is far beyond the limit, as the 16-bit length of a native string would wrap, is
    ///     refused with TooLong: a name of 32,779 code units that starts with a denied name must never be acted on.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_WrappingLength_TooLong()
    {
        // Arrange: 11 + 32,768 code units, twice that is 65,558 bytes, which a 16-bit cast turns into 22
        var name = "secrets.txt" + new string('x', 32768);

        // Act / Assert
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(name, PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(name, PathRules.Posix, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that the Linux and macOS length is counted in UTF-8 bytes, not in UTF-16 code units.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_PosixLength_CountsUtf8Bytes()
    {
        // Act / Assert: 255 ASCII bytes are accepted; 128 two-byte characters are 256 bytes; 63 four-byte characters
        // are 252 bytes and 64 are 256 bytes
        Assert.Equal(PathFault.None, NativeComponent.Check(new string('a', 255), PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(new string('a', 256), PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.None, NativeComponent.Check(new string('\u00E9', 127), PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(new string('\u00E9', 128), PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.None, NativeComponent.Check(string.Concat(Enumerable.Repeat("\U0001F600", 63)), PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(string.Concat(Enumerable.Repeat("\U0001F600", 64)), PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.None, NativeComponent.Check(new string('\u20AC', 85), PathRules.Posix, NameUse.Existing));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(new string('\u20AC', 86), PathRules.Posix, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that a Linux or macOS name with an unpaired surrogate is refused: it cannot be encoded as UTF-8, and
    ///     the marshaller would send U+FFFD, which is another name.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_PosixLoneSurrogate_InvalidName()
    {
        // Act / Assert
        Assert.Multiple(new[] { "a\uD800", "\uDC00b", "a\uD800\uD800", "\uDC00\uD800" }.Select(name => (Action)(() =>
            Assert.Equal(PathFault.InvalidName, NativeComponent.Check(name, PathRules.Posix, NameUse.Existing)))).ToArray());
        Assert.Equal(PathFault.None, NativeComponent.Check("a\uD83D\uDE00b", PathRules.Posix, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that a Windows name with an unpaired surrogate is accepted for an existing name: NTFS stores any
    ///     sequence of code units (issue 44) and the code units are sent as they are.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_WindowsLoneSurrogate_AcceptedForExistingName()
    {
        // Act / Assert
        Assert.Equal(PathFault.None, NativeComponent.Check("a\uD800", PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.None, NativeComponent.Check("\uDC00b", PathRules.Windows, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that a proposed Windows name may not end with a dot or a space, which Win32 path handling removes
    ///     silently, and may not hold a control character.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_NewWindowsName_TrailingDotSpaceAndControlCharacters_InvalidName()
    {
        // Act / Assert
        Assert.Multiple(new[] { "name.", "name ", "name..", "a\tb", "a\u001Fb", "a\nb" }.Select(name => (Action)(() =>
        {
            AssertFault(PathFault.InvalidName, NativeComponent.Check(name, PathRules.Windows, NameUse.New), name);
        })).ToArray());
        Assert.Equal(PathFault.None, NativeComponent.Check("a.b c", PathRules.Windows, NameUse.New));
    }

    /// <summary>
    ///     Validates that an existing Windows name may end with a dot or a space and hold a control character: every NT
    ///     call is literal, so a stored name of that shape is reached as it is.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_ExistingWindowsName_TrailingDotAndControlCharacter_Accepted()
    {
        // Act / Assert
        Assert.Equal(PathFault.None, NativeComponent.Check("name.", PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.None, NativeComponent.Check("name ", PathRules.Windows, NameUse.Existing));
        Assert.Equal(PathFault.None, NativeComponent.Check("a\tb", PathRules.Windows, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that the Linux and macOS rules are the same for an existing and a proposed name.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_NewPosixName_SameAsExisting()
    {
        // Act / Assert
        Assert.Equal(PathFault.None, NativeComponent.Check("name. ", PathRules.Posix, NameUse.New));
        Assert.Equal(PathFault.None, NativeComponent.Check("a\tb", PathRules.Posix, NameUse.New));
        Assert.Equal(PathFault.TooLong, NativeComponent.Check(new string('a', 256), PathRules.Posix, NameUse.New));
    }

    /// <summary>
    ///     Validates that ordinary names, including dotted names and names with spaces inside, are accepted.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_OrdinaryNames_None()
    {
        // Act / Assert
        Assert.Multiple(new[] { "readme.md", "a..b", "..data", ".gitignore", "a b", "\u00E9t\u00E9", "\U0001F600" }
            .SelectMany(name => new[] { PathRules.Windows, PathRules.Posix }.Select(rules => (Action)(() =>
                AssertFault(PathFault.None, NativeComponent.Check(name, rules, NameUse.New), name))))
            .ToArray());
    }

    /// <summary>
    ///     Validates that a null name or null rules are an argument error, not a fault.
    /// </summary>
    [Fact]
    public void NativeComponent_Check_Null_ThrowsArgumentNull()
    {
        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => NativeComponent.Check(null!, PathRules.Posix, NameUse.Existing));
        Assert.Throws<ArgumentNullException>(() => NativeComponent.Check("a", null!, NameUse.Existing));
    }

    /// <summary>
    ///     Validates that Require returns the very same instance for a valid name and throws a PathException with the
    ///     fault and the input for an invalid one.
    /// </summary>
    [Fact]
    public void NativeComponent_Require_ValidReturnsSameInstance_InvalidThrowsPathExceptionWithFault()
    {
        // Arrange
        var name = new string('a', 10);

        // Act
        var same = NativeComponent.Require(name, PathRules.Posix, NameUse.Existing);
        var invalid = Assert.Throws<PathException>(() => NativeComponent.Require("a/b", PathRules.Posix, NameUse.Existing));
        var tooLong = Assert.Throws<PathException>(() => NativeComponent.Require(new string('a', 256), PathRules.Windows, NameUse.Existing));

        // Assert
        Assert.Same(name, same);
        Assert.Equal(PathFault.InvalidName, invalid.Fault);
        Assert.Equal("a/b", invalid.Input);
        Assert.NotNull(invalid.Hint);
        Assert.Equal(PathFault.TooLong, tooLong.Fault);
    }

    /// <summary>
    ///     Validates that a relative path sent to the kernel as one string has every component checked: no empty, '.',
    ///     '..', or leading separator, and no invalid or over-long component.
    /// </summary>
    [Fact]
    public void NativeComponent_CheckRelativePath_ValidatesEveryComponent()
    {
        // Act / Assert: valid paths
        Assert.Equal(PathFault.None, NativeComponent.CheckRelativePath("a", PathRules.Posix));
        Assert.Equal(PathFault.None, NativeComponent.CheckRelativePath("a/b/c.txt", PathRules.Posix));
        Assert.Equal(PathFault.None, NativeComponent.CheckRelativePath(@"a\b/c", PathRules.Posix));

        // Act / Assert: each violation
        Assert.Multiple(new[] { string.Empty, "/a", "a//b", "a/./b", "a/../b", "a/", "a/b\0c", "a/\uD800" }.Select(path => (Action)(() =>
            AssertFault(PathFault.InvalidName, NativeComponent.CheckRelativePath(path, PathRules.Posix), path))).ToArray());
        Assert.Equal(PathFault.TooLong, NativeComponent.CheckRelativePath("a/" + new string('b', 256), PathRules.Posix));
        Assert.Equal(PathFault.InvalidName, NativeComponent.CheckRelativePath(@"a\b/c", PathRules.Windows));
    }

    /// <summary>
    ///     Validates the full-path rules: no NUL, no empty path, no extended or device prefix already present, and a
    ///     length that fits the extended form, on the Windows rules; valid UTF-8 text on the Linux and macOS rules.
    /// </summary>
    [Fact]
    public void NativeComponent_CheckFullPath_NulPrefixLengthAndEncoding()
    {
        // Act / Assert: Windows
        Assert.Equal(PathFault.None, NativeComponent.CheckFullPath(@"C:\work\a", PathRules.Windows));
        Assert.Equal(PathFault.None, NativeComponent.CheckFullPath(@"\\server\share\a", PathRules.Windows));
        Assert.Equal(PathFault.InvalidName, NativeComponent.CheckFullPath(string.Empty, PathRules.Windows));
        Assert.Equal(PathFault.InvalidName, NativeComponent.CheckFullPath("C:\\work\0\\a", PathRules.Windows));
        Assert.Equal(PathFault.InvalidName, NativeComponent.CheckFullPath(@"\\?\C:\work", PathRules.Windows));
        Assert.Equal(PathFault.InvalidName, NativeComponent.CheckFullPath(@"\\.\C:\work", PathRules.Windows));
        Assert.Equal(PathFault.None, NativeComponent.CheckFullPath(@"C:\" + new string('a', 32000), PathRules.Windows));
        Assert.Equal(PathFault.TooLong, NativeComponent.CheckFullPath(@"C:\" + new string('a', 32767), PathRules.Windows));

        // Act / Assert: Linux and macOS
        Assert.Equal(PathFault.None, NativeComponent.CheckFullPath("/work/a\\b", PathRules.Posix));
        Assert.Equal(PathFault.InvalidName, NativeComponent.CheckFullPath("/work\0/a", PathRules.Posix));
        Assert.Equal(PathFault.InvalidName, NativeComponent.CheckFullPath("/work/\uD800", PathRules.Posix));
        Assert.Equal(PathFault.None, NativeComponent.CheckFullPath("/work/\U0001F600", PathRules.Posix));
    }

    /// <summary>
    ///     Validates that RequireFullPath returns the same instance for a valid path and throws a PathException for an
    ///     invalid one.
    /// </summary>
    [Fact]
    public void NativeComponent_RequireFullPath_ValidReturnsSameInstance_InvalidThrows()
    {
        // Arrange
        var path = "/work/a";

        // Act / Assert
        Assert.Same(path, NativeComponent.RequireFullPath(path, PathRules.Posix));
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => NativeComponent.RequireFullPath("/a\0b", PathRules.Posix)).Fault);
    }

    /// <summary>
    ///     Validates that the byte length for a UNICODE_STRING is exact up to 65,534 bytes (32,767 code units) and is
    ///     refused above that, never wrapped: a plain 16-bit cast of 32,768 code units gives zero and of 32,779 gives 22.
    /// </summary>
    [Fact]
    public void NativeComponent_ToUnicodeStringBytes_32767UnitsOk_32768UnitsTooLong_NeverWraps()
    {
        // Act / Assert
        Assert.Equal((ushort)0, NativeComponent.ToUnicodeStringBytes(string.Empty));
        Assert.Equal((ushort)20, NativeComponent.ToUnicodeStringBytes(new string('a', 10)));
        Assert.Equal((ushort)65534, NativeComponent.ToUnicodeStringBytes(new string('a', 32767)));
        Assert.Equal(PathFault.TooLong, Assert.Throws<PathException>(() => NativeComponent.ToUnicodeStringBytes(new string('a', 32768))).Fault);
        Assert.Equal(PathFault.TooLong, Assert.Throws<PathException>(() => NativeComponent.ToUnicodeStringBytes("secrets.txt" + new string('x', 32768))).Fault);
    }

    /// <summary>
    ///     Validates the UTF-8 length of valid text, and that an unpaired surrogate is reported as not encodable.
    /// </summary>
    [Fact]
    public void NativeComponent_TryGetUtf8Length_CountsBytes_LoneSurrogateFails()
    {
        // Act / Assert
        Assert.True(NativeComponent.TryGetUtf8Length(string.Empty, out var empty));
        Assert.Equal(0, empty);
        Assert.True(NativeComponent.TryGetUtf8Length("a\u00E9\u20AC\U0001F600", out var bytes));
        Assert.Equal(1 + 2 + 3 + 4, bytes);
        Assert.False(NativeComponent.TryGetUtf8Length("a\uD800", out var failed));
        Assert.Equal(0, failed);
        Assert.False(NativeComponent.TryGetUtf8Length("\uDC00", out _));
        Assert.False(NativeComponent.TryGetUtf8Length("\uD800a", out _));
    }

    /// <summary>
    ///     Asserts that a check reported the expected fault, naming the input on failure.
    /// </summary>
    /// <param name="expected">The expected fault.</param>
    /// <param name="actual">The reported fault.</param>
    /// <param name="label">The input, for the failure message.</param>
    private static void AssertFault(PathFault expected, PathFault actual, string label) =>
        Assert.True(expected == actual, $"'{label}': expected {expected}, reported {actual}");
}
