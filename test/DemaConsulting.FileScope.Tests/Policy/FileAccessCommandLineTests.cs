namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the FileAccessCommandLine unit: the parsing of the two shared options, their messages, the help lines,
///     and the creation of the content scope over real temporary trees (and injected primitives for the faults a real
///     machine cannot provoke).
/// </summary>
public class FileAccessCommandLineTests
{
    /// <summary>The message of an invalid mode value, before the value and the fix.</summary>
    private const string NotValid = "is not valid";

    /// <summary>The ordinary no-source fix of a mode refusal.</summary>
    private const string ModeFix = "--file-access takes follow, within, or block";

    /// <summary>The empty list of source files.</summary>
    private static readonly string[] NoSources = [];

    /// <summary>
    ///     Builds the shared message of an invalid mode value.
    /// </summary>
    /// <param name="value">The value as quoted in the message.</param>
    /// <param name="rest">What follows the fix, for example a replacement; empty for none.</param>
    /// <returns>The expected message.</returns>
    private static string ModeMessage(string value, string rest = "") =>
        $"Option value '{value}' {NotValid}; {ModeFix}{rest}.";

    /// <summary>
    ///     Creates a helper that has accepted the given mode and roots.
    /// </summary>
    /// <param name="mode">The mode value, or null for none.</param>
    /// <param name="roots">The roots, as written.</param>
    /// <returns>The helper.</returns>
    private static FileAccessCommandLine With(string? mode, params string[] roots)
    {
        var access = new FileAccessCommandLine();
        if (mode is not null)
        {
            access.Accept(FileAccessCommandLine.ModeOption, mode);
        }

        foreach (var root in roots)
        {
            access.Accept(FileAccessCommandLine.RootOption, root);
        }

        return access;
    }

    /// <summary>
    ///     Creates the content scope over injected primitives and records the options that were asked for.
    /// </summary>
    /// <param name="access">The helper.</param>
    /// <param name="workingDirectory">The working directory.</param>
    /// <param name="sources">The source files.</param>
    /// <param name="primitives">The primitives to create scopes on.</param>
    /// <param name="seen">Receives every options value the helper asked for.</param>
    /// <returns>The scope.</returns>
    private static Scope CreateUsing(
        FileAccessCommandLine access,
        string workingDirectory,
        IReadOnlyList<string> sources,
        IFileSystemPrimitives primitives,
        List<ScopeOptions>? seen = null) =>
        access.CreateContentScopeUsing(
            workingDirectory,
            sources,
            options =>
            {
                seen?.Add(options);
                return Scope.Create(options, primitives);
            });

    /// <summary>
    ///     Creates primitives that report one folder as not on a known local file system.
    /// </summary>
    /// <param name="remote">The real path of the folder.</param>
    /// <returns>The primitives, or null when the platform has no native primitives to wrap.</returns>
    private static FaultInjectingPrimitives? NotLocal(string remote)
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        return new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                string.Equals(real, remote, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
    }

    /// <summary>
    ///     Validates that exactly the two option names are options, compared case-sensitively, and that null is refused.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_IsOption_ExactNamesOnly_Recognized()
    {
        // Act / Assert: the two names are options; near misses are not
        Assert.True(FileAccessCommandLine.IsOption("--file-access"));
        Assert.True(FileAccessCommandLine.IsOption("--allow-root"));
        Assert.Equal("--file-access", FileAccessCommandLine.ModeOption);
        Assert.Equal("--allow-root", FileAccessCommandLine.RootOption);
        foreach (var other in new[] { "--File-Access", "--ALLOW-ROOT", "--file-access=within", "--allow-root ", "", "-x", "within" })
        {
            Assert.False(FileAccessCommandLine.IsOption(other));
        }

        Assert.Throws<ArgumentNullException>(() => FileAccessCommandLine.IsOption(null!));
    }

    /// <summary>
    ///     Validates that Consume reads the option and its value, returns the index after the value, and that the options
    ///     in the list take effect.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Consume_ModeAndRoot_ReturnsIndexAfterValue()
    {
        // Arrange
        string[] args = ["--file-access", "block", "--allow-root", "docs", "tail"];
        var access = new FileAccessCommandLine();

        // Act
        var afterMode = access.Consume(args, 0);
        var afterRoot = access.Consume(args, afterMode);

        // Assert
        Assert.Equal(2, afterMode);
        Assert.Equal(4, afterRoot);
        Assert.Equal(LinkMode.Block, access.Mode);
        Assert.Equal(["docs"], access.Roots);
    }

    /// <summary>
    ///     Validates that Consume refuses a list that is null, an index that is not a position in the list, and an argument
    ///     that is not an option, and that an argument that looks like an option is an ordinary value.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Consume_InvalidIndexOrNotAnOption_Throws()
    {
        // Arrange
        string[] args = ["--file-access", "within", "other"];
        var access = new FileAccessCommandLine();

        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => access.Consume(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => access.Consume(args, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => access.Consume(args, 3));
        Assert.Throws<ArgumentException>(() => access.Consume(args, 2));

        // The next argument is the value, whatever it looks like: here an invalid mode, reported as such
        var error = Assert.Throws<PathException>(() => access.Consume(["--file-access", "--allow-root"], 0));
        Assert.Equal(PathFault.InvalidOption, error.Fault);
        Assert.Equal(ModeMessage("--allow-root"), error.Message);
        Assert.Equal(LinkMode.Follow, access.Mode);
    }

    /// <summary>
    ///     Validates that Accept refuses an unknown option, an option or value that is null, and a mode or root of the
    ///     wrong kind of argument, and that MissingValue refuses an unknown option too.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_UnknownOptionOrNullArguments_Throws()
    {
        // Arrange
        var access = new FileAccessCommandLine();

        // Act / Assert
        Assert.Throws<ArgumentException>(() => access.Accept("--other", "x"));
        Assert.Throws<ArgumentNullException>(() => access.Accept(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => access.Accept("--file-access", null!));
        Assert.Throws<ArgumentNullException>(() => FileAccessCommandLine.MissingValue(null!));
        Assert.Throws<ArgumentException>(() => FileAccessCommandLine.MissingValue("--other"));
        Assert.Equal(LinkMode.Follow, access.Mode);
        Assert.Empty(access.Roots);
    }

    /// <summary>
    ///     Validates that the mode values follow, within, and block are accepted case-insensitively after trimming white
    ///     space.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_ModeValues_CaseInsensitiveAndTrimmed()
    {
        // Arrange / Act / Assert
        foreach (var (value, expected) in new[]
        {
            ("follow", LinkMode.Follow),
            ("FOLLOW", LinkMode.Follow),
            ("within", LinkMode.Within),
            ("  Within\t", LinkMode.Within),
            ("block", LinkMode.Block),
            (" bLoCk ", LinkMode.Block),
        })
        {
            var access = With(value);
            Assert.Equal(expected, access.Mode);
            Assert.Equal(expected != LinkMode.Follow, access.IsContained);
        }
    }

    /// <summary>
    ///     Validates that when the mode is given more than once the last value wins.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_ModeGivenTwice_LastWins()
    {
        // Arrange
        var access = With("block");

        // Act
        access.Accept("--file-access", "follow");
        access.Accept("--file-access", "within");

        // Assert
        Assert.Equal(LinkMode.Within, access.Mode);
    }

    /// <summary>
    ///     Validates the defaults: with no option the mode is follow, the scope is not contained, and there are no roots.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Defaults_NoOptions_FollowNotContainedNoRoots()
    {
        // Act
        var access = new FileAccessCommandLine();

        // Assert
        Assert.Equal(LinkMode.Follow, access.Mode);
        Assert.False(access.IsContained);
        Assert.Empty(access.Roots);
    }

    /// <summary>
    ///     Validates that roots alone imply within, and that the roots are kept as written (not trimmed, not resolved), in
    ///     the order given, in a view that shows later roots.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_RootsAlone_ImpliesWithinAndKeepsOrderAsWritten()
    {
        // Arrange
        var access = new FileAccessCommandLine();
        var view = access.Roots;

        // Act
        access.Accept("--allow-root", "b/../a");
        access.Accept("--allow-root", " c ");

        // Assert
        Assert.Equal(LinkMode.Within, access.Mode);
        Assert.True(access.IsContained);
        Assert.Equal(["b/../a", " c "], access.Roots);
        Assert.Equal(["b/../a", " c "], view);
    }

    /// <summary>
    ///     Validates that an explicit mode, given before or after the roots, replaces the implied within.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_RootsThenExplicitMode_ExplicitModeWins()
    {
        // Arrange
        var blockAfter = With(null, "a");
        var blockBefore = With("block", "a");

        // Act
        blockAfter.Accept("--file-access", "block");

        // Assert
        Assert.Equal(LinkMode.Block, blockAfter.Mode);
        Assert.Equal(LinkMode.Block, blockBefore.Mode);
    }

    /// <summary>
    ///     Validates that a value that is neither a mode nor a legacy value is refused with the shared invalid-value
    ///     message, quoting the trimmed value, including the values that look almost valid.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_UnknownModeValue_RefusedWithSharedMessage()
    {
        // Arrange / Act / Assert
        foreach (var (value, quoted) in new[]
        {
            ("everything", "everything"),
            ("", ""),
            ("   ", ""),
            ("roots,roots", "roots,roots"),
            ("roots,", "roots,"),
            ("any,roots", "any,roots"),
            ("within,block", "within,block"),
            (" Strict ", "Strict"),
        })
        {
            var access = new FileAccessCommandLine();
            var error = Assert.Throws<PathException>(() => access.Accept("--file-access", value));
            Assert.Equal(PathFault.InvalidOption, error.Fault);
            Assert.Equal(quoted, error.Input);
            Assert.Equal(ModeMessage(quoted), error.Message);
        }

        Assert.Equal(
            "Option value 'everything' is not valid; --file-access takes follow, within, or block.",
            Assert.Throws<PathException>(() => new FileAccessCommandLine().Accept("--file-access", "everything")).Message);
    }

    /// <summary>
    ///     Validates that a refused value leaves the state unchanged: the mode, the roots, and the name that later messages
    ///     use for the mode.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_RefusedValue_LeavesStateUnchanged()
    {
        // Arrange
        using var tree = new TestTree();
        var access = new FileAccessCommandLine();
        access.Accept("--file-access", "follow", "FIRST_SOURCE");
        access.Accept("--allow-root", "x", "ROOT_SOURCE");

        // Act
        Assert.Throws<PathException>(() => access.Accept("--file-access", "bogus", "SECOND_SOURCE"));
        Assert.Throws<PathException>(() => access.Accept("--allow-root", " ", "THIRD_SOURCE"));
        var conflict = Assert.Throws<PathException>(() => access.CreateContentScope(tree.Base, NoSources));

        // Assert: the first mode source and the first root source are still the ones named
        Assert.Equal(LinkMode.Follow, access.Mode);
        Assert.Equal(["x"], access.Roots);
        Assert.Equal("Option value 'ROOT_SOURCE' is not valid; it cannot be used with FIRST_SOURCE follow.", conflict.Message);
    }

    /// <summary>
    ///     Validates the messages for the legacy values, which name the replacement, including the note for no-symlinks, the
    ///     other order and the tokens of the combined value, any case, and trimming.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_LegacyValues_RefusedNamingReplacement()
    {
        // Arrange / Act / Assert
        foreach (var (value, quoted, rest) in new[]
        {
            ("any", "any", ": write follow instead of any"),
            ("roots", "roots", ": write within instead of roots"),
            ("no-symlinks", "no-symlinks", ": write block instead of no-symlinks (block also keeps files inside the allowed roots)"),
            ("roots,no-symlinks", "roots,no-symlinks", ": write block instead of roots,no-symlinks"),
            ("no-symlinks,roots", "no-symlinks,roots", ": write block instead of no-symlinks,roots"),
            (" ROOTS ", "ROOTS", ": write within instead of ROOTS"),
            ("Roots, No-Symlinks", "Roots, No-Symlinks", ": write block instead of Roots, No-Symlinks"),
            ("ANY", "ANY", ": write follow instead of ANY"),
        })
        {
            var access = new FileAccessCommandLine();
            var error = Assert.Throws<PathException>(() => access.Accept("--file-access", value));
            Assert.Equal(PathFault.InvalidOption, error.Fault);
            Assert.Equal(quoted, error.Input);
            Assert.Equal(ModeMessage(quoted, rest), error.Message);
        }

        // The five messages of the contract, verbatim
        Assert.Equal(
            "Option value 'any' is not valid; --file-access takes follow, within, or block: write follow instead of any.",
            Assert.Throws<PathException>(() => With(null).Accept("--file-access", "any")).Message);
        Assert.Equal(
            "Option value 'no-symlinks' is not valid; --file-access takes follow, within, or block: write block instead of no-symlinks (block also keeps files inside the allowed roots).",
            Assert.Throws<PathException>(() => With(null).Accept("--file-access", "no-symlinks")).Message);
    }

    /// <summary>
    ///     Validates that a legacy value is never mapped: the mode stays what it was, whatever it was.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_LegacyValue_NeverChangesTheMode()
    {
        // Arrange
        var fresh = new FileAccessCommandLine();
        var within = With("within");

        // Act
        foreach (var legacy in new[] { "any", "roots", "no-symlinks", "roots,no-symlinks", "no-symlinks,roots" })
        {
            Assert.Throws<PathException>(() => fresh.Accept("--file-access", legacy));
            Assert.Throws<PathException>(() => within.Accept("--file-access", legacy));
        }

        // Assert
        Assert.Equal(LinkMode.Follow, fresh.Mode);
        Assert.Equal(LinkMode.Within, within.Mode);
    }

    /// <summary>
    ///     Validates that a mode option at the end of the list is refused with the message that says a mode is needed.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Consume_ModeAtEnd_RefusedNeedsMode()
    {
        // Arrange
        var access = new FileAccessCommandLine();

        // Act
        var error = Assert.Throws<PathException>(() => access.Consume(["--file-access"], 0));

        // Assert
        Assert.Equal(PathFault.InvalidOption, error.Fault);
        Assert.Equal("--file-access", error.Input);
        Assert.Equal("Option value '--file-access' is not valid; it needs a mode: follow, within, or block.", error.Message);
    }

    /// <summary>
    ///     Validates that a root option at the end of the list is refused with the message that says a folder or file is
    ///     needed, and that nothing was recorded.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Consume_RootAtEnd_RefusedNeedsFolderOrFile()
    {
        // Arrange
        var access = new FileAccessCommandLine();

        // Act
        var error = Assert.Throws<PathException>(() => access.Consume(["x", "--allow-root"], 1));

        // Assert
        Assert.Equal(PathFault.InvalidOption, error.Fault);
        Assert.Equal("Option value '--allow-root' is not valid; it needs a folder or file.", error.Message);
        Assert.Empty(access.Roots);
    }

    /// <summary>
    ///     Validates that a root value that is empty or white space is a missing value, with the same message.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_BlankRoot_RefusedNeedsFolderOrFile()
    {
        // Arrange
        var access = new FileAccessCommandLine();

        // Act / Assert
        foreach (var blank in new[] { "", "   ", "\t" })
        {
            var error = Assert.Throws<PathException>(() => access.Accept("--allow-root", blank));
            Assert.Equal("Option value '--allow-root' is not valid; it needs a folder or file.", error.Message);
        }

        Assert.Empty(access.Roots);
        Assert.Equal(LinkMode.Follow, access.Mode);
    }

    /// <summary>
    ///     Validates that MissingValue builds, without a state change, the same message that Consume and Accept raise, also
    ///     for a source.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_MissingValue_BuildsTheSameMessage()
    {
        // Act
        var mode = FileAccessCommandLine.MissingValue("--file-access");
        var root = FileAccessCommandLine.MissingValue("--allow-root");
        var named = FileAccessCommandLine.MissingValue("--allow-root", "CANVASNET_ROOTS");

        // Assert
        Assert.Equal(PathFault.InvalidOption, mode.Fault);
        Assert.Equal("Option value '--file-access' is not valid; it needs a mode: follow, within, or block.", mode.Message);
        Assert.Equal("Option value '--allow-root' is not valid; it needs a folder or file.", root.Message);
        Assert.Equal("Option value 'CANVASNET_ROOTS' is not valid; it needs a folder or file.", named.Message);
    }

    /// <summary>
    ///     Validates that every message of the option names the source instead of the option when a source is given: the
    ///     invalid value, a legacy value, and the missing values.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_WithSource_MessagesNameTheSource()
    {
        // Arrange
        const string Source = "CANVASNET_FILE_ACCESS";
        var access = new FileAccessCommandLine();

        // Act
        var invalid = Assert.Throws<PathException>(() => access.Accept("--file-access", "everything", Source));
        var legacy = Assert.Throws<PathException>(() => access.Accept("--file-access", "any", Source));
        var blankRoot = Assert.Throws<PathException>(() => access.Accept("--allow-root", " ", "CANVASNET_ROOTS"));

        // Assert
        Assert.Equal(
            "Option value 'everything' is not valid; CANVASNET_FILE_ACCESS takes follow, within, or block.",
            invalid.Message);
        Assert.Equal(
            "Option value 'any' is not valid; CANVASNET_FILE_ACCESS takes follow, within, or block: write follow instead of any.",
            legacy.Message);
        Assert.Equal("Option value 'CANVASNET_ROOTS' is not valid; it needs a folder or file.", blankRoot.Message);
    }

    /// <summary>
    ///     Validates that a source that is empty or white space is refused, and that no state changed.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_Accept_BlankSource_Throws()
    {
        // Arrange
        var access = new FileAccessCommandLine();

        // Act / Assert
        Assert.Throws<ArgumentException>(() => access.Accept("--file-access", "within", ""));
        Assert.Throws<ArgumentException>(() => access.Accept("--allow-root", "x", " "));
        Assert.Throws<ArgumentException>(() => FileAccessCommandLine.MissingValue("--allow-root", ""));
        Assert.Equal(LinkMode.Follow, access.Mode);
        Assert.Empty(access.Roots);
    }

    /// <summary>
    ///     Validates the two help lines: their words, the separate usage and description columns, and that a tool can pad
    ///     the usage column to thirty characters.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_HelpLines_TwoLinesWithNormativeWords()
    {
        // Act
        var lines = FileAccessCommandLine.HelpLines;

        // Assert
        Assert.Equal(2, lines.Count);
        Assert.Equal("--file-access <mode>", lines[0].Usage);
        Assert.Equal("How files named by documents are opened: follow (default), within, or block", lines[0].Description);
        Assert.Equal("--allow-root <folder or file>", lines[1].Usage);
        Assert.Equal("A folder or file those files may be in (repeatable; implies within)", lines[1].Description);
        Assert.All(lines, line => Assert.True(line.Usage.Length < 30));
        Assert.Equal(
            "  --allow-root <folder or file>  A folder or file those files may be in (repeatable; implies within)",
            $"  {lines[1].Usage,-30} {lines[1].Description}");
    }

    /// <summary>
    ///     Validates that roots with an explicit follow are refused in either order, naming the roots option and the mode,
    ///     and that the options themselves are accepted until the content scope is created.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_RootsWithExplicitFollow_RefusedInEitherOrder()
    {
        // Arrange
        using var tree = new TestTree();
        var rootFirst = With(null, tree.Root);
        rootFirst.Accept("--file-access", "follow");
        var followFirst = With("follow", tree.Root);

        // Act
        var first = Assert.Throws<PathException>(() => rootFirst.CreateContentScope(tree.Base, NoSources));
        var second = Assert.Throws<PathException>(() => followFirst.CreateContentScope(tree.Base, NoSources));
        var options = Assert.Throws<PathException>(() => followFirst.CreateContentOptions(tree.Base, NoSources));

        // Assert
        foreach (var error in new[] { first, second, options })
        {
            Assert.Equal(PathFault.InvalidOption, error.Fault);
            Assert.Equal("--allow-root", error.Input);
            Assert.Equal(
                "Option value '--allow-root' is not valid; it cannot be used with --file-access follow.",
                error.Message);
        }

        Assert.Equal(LinkMode.Follow, rootFirst.Mode);
    }

    /// <summary>
    ///     Validates that the conflict is decided on the final state: roots, a follow, and then a later mode that replaces it
    ///     are valid.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_FollowThenWithinWithRoots_Accepted()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        var access = With(null, tree.Root);
        access.Accept("--file-access", "follow");
        access.Accept("--file-access", "within");

        // Act
        using var scope = access.CreateContentScope(tree.Base, NoSources);

        // Assert
        Assert.True(scope.IsContained);
        Assert.Equal(LinkMode.Within, scope.LinkMode);
        Assert.Equal("A", scope.ReadAllText(tree.R("a.txt")));
    }

    /// <summary>
    ///     Validates that the conflict message names the source of the mode and the source of the first root.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_ConflictWithSource_NamesTheModeSource()
    {
        // Arrange
        using var tree = new TestTree();
        var access = new FileAccessCommandLine();
        access.Accept("--allow-root", tree.Root, "CANVASNET_ROOTS");
        access.Accept("--allow-root", tree.Outside);
        access.Accept("--file-access", "follow", "CANVASNET_FILE_ACCESS");

        // Act
        var error = Assert.Throws<PathException>(() => access.CreateContentScope(tree.Base, NoSources));

        // Assert
        Assert.Equal(
            "Option value 'CANVASNET_ROOTS' is not valid; it cannot be used with CANVASNET_FILE_ACCESS follow.",
            error.Message);
    }

    /// <summary>
    ///     Validates that follow creates the trusted scope over the working directory: links are followed, no roots, and
    ///     the source files are ignored.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_Follow_TrustedScopeOnWorkingDirectory()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        var access = With("follow");

        // Act
        using var scope = access.CreateContentScope(tree.Root, [tree.R("missing/doc.md")]);
        using var defaulted = new FileAccessCommandLine().CreateContentScope(tree.Root, NoSources);

        // Assert
        Assert.False(scope.IsContained);
        Assert.Equal(tree.Root, scope.BaseDirectory);
        Assert.Empty(scope.Roots);
        Assert.Equal(TestTree.Secret, scope.ReadAllText("escape/f.txt"));
        Assert.False(defaulted.IsContained);
    }

    /// <summary>
    ///     Validates that a working directory that is not fully qualified is refused as the trusted scope refuses it, in the
    ///     follow mode and in a contained mode.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_RelativeWorkingDirectory_Refused()
    {
        // Act
        var follow = Assert.Throws<PathException>(() => new FileAccessCommandLine().CreateContentScope("relative", NoSources));
        var contained = Assert.Throws<PathException>(() => With("block").CreateContentScope("relative", NoSources));
        var rooted = Assert.Throws<PathException>(() => With(null, "x").CreateContentScope("relative", NoSources));

        // Assert
        Assert.Equal(PathFault.Unsupported, follow.Fault);
        Assert.Equal(PathFault.Unsupported, contained.Fault);
        Assert.Equal(PathFault.Unsupported, rooted.Fault);
    }

    /// <summary>
    ///     Validates that the options of the follow mode describe the trusted scope and set no opt-in.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentOptions_Follow_TrustedOptions()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var options = new FileAccessCommandLine().CreateContentOptions(tree.Root, NoSources);

        // Assert
        Assert.Equal(new ScopeOptions { BaseDirectory = tree.Root }, options);
    }

    /// <summary>
    ///     Validates that a relative root is resolved against the working directory, as written, and that the scope allows
    ///     the root and refuses what is outside it.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_RelativeRoot_ResolvedAgainstWorkingDirectory()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        var access = With(null, "root");

        // Act
        using var scope = access.CreateContentScope(tree.Base, NoSources);
        var outside = scope.Check("outside/f.txt", ScopeAccess.Read);

        // Assert
        Assert.Equal([tree.Root], scope.Roots);
        Assert.Equal("A", scope.ReadAllText("root/a.txt"));
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
    }

    /// <summary>
    ///     Validates that the selected mode is applied: a link to a folder inside the root is followed at within and
    ///     refused at block.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_ModeApplied_WithinFollowsInsideLinkBlockRefuses()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("inner/x.txt", "X");
        tree.FolderLink("lnk", tree.R("inner"));
        using var within = With("within", tree.Root).CreateContentScope(tree.Root, NoSources);
        using var block = With("block", tree.Root).CreateContentScope(tree.Root, NoSources);

        // Act
        var followed = within.ReadAllText("lnk/x.txt");
        var refused = Assert.Throws<PathAccessException>(() => block.ReadAllText("lnk/x.txt"));

        // Assert
        Assert.Equal("X", followed);
        Assert.Equal(PathFault.LinkRefused, refused.Fault);
    }

    /// <summary>
    ///     Validates that a file may be a root: it is read, it is read-only, and nothing else in its folder is allowed.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_FileRoot_ReadsFileAndRefusesWrite()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Write("other.md", "OTHER");
        using var scope = With(null, tree.R("README.md")).CreateContentScope(tree.Root, NoSources);

        // Act
        var text = scope.ReadAllText("README.md");
        var write = scope.Check("README.md", ScopeAccess.Write);
        var sibling = scope.Check("other.md", ScopeAccess.Read);

        // Assert
        Assert.Equal("ROOT-FILE", text);
        Assert.Equal(PathFault.Denied, write.Fault);
        Assert.Equal(PathFault.OutsideRoots, sibling.Fault);
    }

    /// <summary>
    ///     Validates that a root that does not exist is refused with the catalog message that names the root as written,
    ///     the same text in every tool.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_MissingRoot_RefusedWithSharedNotFoundMessage()
    {
        // Arrange
        using var tree = new TestTree();
        var access = With(null, "build/out");

        // Act
        var error = Assert.Throws<PathException>(() => access.CreateContentScope(tree.Base, NoSources));

        // Assert
        Assert.Equal(PathFault.NotFound, error.Fault);
        Assert.Equal("build/out", error.Input);
        Assert.Equal("Path 'build/out' does not exist; pass an existing regular file or folder as a root.", error.Message);
    }

    /// <summary>
    ///     Validates that explicit roots are the only roots: the folder of a source file is not added.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_ExplicitRootsIgnoreSourceFiles()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/x.txt", "A");
        tree.Write("b/doc.md", "B");
        var access = With("block", tree.R("a"));

        // Act
        using var scope = access.CreateContentScope(tree.Root, [tree.R("b/doc.md")]);
        var source = scope.Check(tree.R("b/doc.md"), ScopeAccess.Read);

        // Assert
        Assert.Equal([tree.R("a")], scope.Roots);
        Assert.Equal(PathFault.OutsideRoots, source.Fault);
    }

    /// <summary>
    ///     Validates that two explicit roots, one inside the other through a link, are refused when the scope is created,
    ///     in both modes, with the catalog's fix that says to name the real path; the helper does not skip explicit roots.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_ExplicitNestedRootThroughLink_RefusedNamingTheRealPathFix()
    {
        foreach (var mode in new[] { "within", "block" })
        {
            // Arrange: root/vendor is a link to outside, which holds styles
            using var tree = new TestTree();
            tree.FolderLink("vendor", tree.Outside);
            Directory.CreateDirectory(tree.O("styles"));
            var access = With(mode, tree.Root, tree.R("vendor/styles"));

            // Act
            var error = Assert.Throws<PathAccessException>(() => access.CreateContentScope(tree.Base, NoSources));

            // Assert
            Assert.Equal(mode == "block" ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
            Assert.Contains("name the root by its real path", error.Message);
        }
    }

    /// <summary>
    ///     Validates the default roots in both contained modes: the working directory plus the folder of each source file,
    ///     relative or absolute, in that order, all readable.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_NoRoots_WorkingDirectoryAndSourceFolders()
    {
        foreach (var mode in new[] { "within", "block" })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("docs/a.md", "A");
            tree.Write("top.txt", "TOP");
            File.WriteAllText(tree.O("cfg.yaml"), "CFG");
            var access = With(mode);

            // Act
            using var scope = access.CreateContentScope(tree.Root, ["docs/a.md", tree.O("cfg.yaml")]);

            // Assert
            Assert.Equal([tree.Root, tree.R("docs"), tree.Outside], scope.Roots);
            Assert.Equal("TOP", scope.ReadAllText(tree.R("top.txt")));
            Assert.Equal("A", scope.ReadAllText(tree.R("docs/a.md")));
            Assert.Equal("CFG", scope.ReadAllText(tree.O("cfg.yaml")));
            Assert.Equal(PathFault.OutsideRoots, scope.Check(tree.Base + Path.DirectorySeparatorChar + "stray.txt", ScopeAccess.Read).Fault);
        }
    }

    /// <summary>
    ///     Validates that a source folder inside the working directory does not fail the run.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_SourceFolderInsideWorkingDirectory_Succeeds()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/deep/doc.md", "D");
        var access = With("block");

        // Act
        using var scope = access.CreateContentScope(tree.Root, [tree.R("sub/deep/doc.md")]);

        // Assert
        Assert.Equal([tree.Root, tree.R("sub/deep")], scope.Roots);
        Assert.Equal("D", scope.ReadAllText(tree.R("sub/deep/doc.md")));
    }

    /// <summary>
    ///     Validates that a source folder above the working directory, which contains it, does not fail the run, and that
    ///     both are roots.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_SourceFolderAboveWorkingDirectory_Succeeds()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/inner.txt", "IN");
        tree.Write("top.txt", "TOP");
        var access = With("within");

        // Act
        using var scope = access.CreateContentScope(tree.R("sub"), ["../doc.md"]);

        // Assert
        Assert.Equal([tree.R("sub"), tree.Root], scope.Roots);
        Assert.Equal("TOP", scope.ReadAllText(tree.R("top.txt")));
        Assert.Equal("IN", scope.ReadAllText(tree.R("sub/inner.txt")));
    }

    /// <summary>
    ///     Validates that source files in the same folder, and in the working directory, add one root each at most.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_SameSourceFolderTwice_Succeeds()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/b.md");
        var access = With("block");

        // Act
        using var scope = access.CreateContentScope(tree.Root, [tree.R("docs/a.md"), tree.R("docs/b.md"), tree.R("c.md")]);
        var options = access.CreateContentOptions(tree.Root, [tree.R("docs/a.md"), tree.R("docs/b.md")]);

        // Assert
        Assert.Equal([tree.Root, tree.R("docs")], scope.Roots);
        Assert.Equal([tree.Root, tree.R("docs")], options.Roots);
    }

    /// <summary>
    ///     Validates that a source folder reached through a link that the mode refuses is skipped, not an error, in both
    ///     modes: the run goes on with the roots chosen so far, a file in a plain source folder is read, and a file behind
    ///     the link is refused when it is used.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_SourceFolderReachedThroughLink_SkippedNotFailed()
    {
        foreach (var mode in new[] { "within", "block" })
        {
            // Arrange: root/lnk leads outside; the sources name a plain folder, the link, and another plain folder
            using var tree = new TestTree();
            tree.FolderLink("lnk", tree.Outside);
            tree.Write("plain/p.md", "P");
            tree.Write("last/l.md", "L");
            var access = With(mode);

            // Act
            using var scope = access.CreateContentScope(tree.Root, [tree.R("plain/p.md"), tree.R("lnk/cfg.yaml"), tree.R("last/l.md")]);
            var behind = Assert.Throws<PathAccessException>(() => scope.ReadAllText(tree.R("lnk/f.txt")));

            // Assert
            Assert.Equal([tree.Root, tree.R("plain"), tree.R("last")], scope.Roots);
            Assert.Equal("P", scope.ReadAllText(tree.R("plain/p.md")));
            Assert.Equal("L", scope.ReadAllText(tree.R("last/l.md")));
            Assert.Equal(mode == "block" ? PathFault.LinkRefused : PathFault.OutsideRoots, behind.Fault);
        }
    }

    /// <summary>
    ///     Validates that a default root (a source file's folder) whose path cannot be traced is skipped, not an error,
    ///     in both modes, like any other nesting refusal: the working directory and a plain source folder still work,
    ///     while the same folder named as an explicit root alongside another root is refused with <c>InvalidOption</c>.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_UntraceableSourceFolder_SkippedWhileExplicitRootRefused()
    {
        foreach (var mode in new[] { "within", "block" })
        {
            // Arrange: base/hop links to outside, which holds doc.md, and the primitives cannot follow hop by names
            using var tree = new TestTree();
            var hop = Path.Join(tree.Base, "hop");
            TestTree.CreateFolderLink(hop, tree.Outside);
            File.WriteAllText(tree.O("doc.md"), "OUT");
            tree.Write("plain/p.md", "P");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                MapReadLink = (name, target) => name == "hop" ? string.Empty : target,
            };

            // Act
            using var scope = CreateUsing(With(mode), tree.Root, [Path.Join(hop, "doc.md"), tree.R("plain/p.md")], primitives);
            var explicitRoot = Assert.Throws<PathException>(() => CreateUsing(With(mode, "root", hop), tree.Base, NoSources, primitives));

            // Assert
            Assert.Equal([tree.Root, tree.R("plain")], scope.Roots);
            Assert.Equal("P", scope.ReadAllText(tree.R("plain/p.md")));
            Assert.Equal(PathFault.InvalidOption, explicitRoot.Fault);
            Assert.Equal(hop, explicitRoot.Input);
        }
    }

    /// <summary>
    ///     Validates that without source files the working directory is the only default root.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_NoSourceFiles_WorkingDirectoryOnly()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        using var scope = With("within").CreateContentScope(tree.Root, NoSources);

        // Assert
        Assert.Equal([tree.Root], scope.Roots);
    }

    /// <summary>
    ///     Validates that a source file entry that is null or empty, and a list that is null, are refused.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_InvalidSourceFile_Throws()
    {
        // Arrange
        using var tree = new TestTree();
        var access = With("block");

        // Act / Assert
        Assert.Throws<ArgumentException>(() => access.CreateContentScope(tree.Root, [""]));
        Assert.Throws<ArgumentException>(() => access.CreateContentScope(tree.Root, [null!]));
        Assert.Throws<ArgumentNullException>(() => access.CreateContentScope(tree.Root, null!));
        Assert.Throws<ArgumentNullException>(() => access.CreateContentScope(null!, NoSources));
        Assert.Throws<ArgumentNullException>(() => access.CreateContentOptions(null!, NoSources));
    }

    /// <summary>
    ///     Validates that a source folder that does not exist is a real fault, not a skipped candidate: it is refused with
    ///     NotFound and a message that names the folder and the source file, not the advice for an explicit root.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_SourceFolderMissing_RefusedNotFound()
    {
        // Arrange
        using var tree = new TestTree();
        var access = With("block");

        // Act
        var error = Assert.Throws<PathException>(() => access.CreateContentScope(tree.Root, ["absent/a.md"]));

        // Assert
        Assert.Equal(PathFault.NotFound, error.Fault);
        Assert.Equal(tree.R("absent"), error.Input);
        Assert.Equal(
            $"Path '{tree.R("absent")}' does not exist; it is the folder of 'absent/a.md', which the command line names "
            + "as a document or configuration file; check the path of that file.",
            error.Message);
        Assert.DoesNotContain("as a root", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that many distinct source folders cost one scope creation, not one per folder: the factory is asked
    ///     once, for every candidate, and the roots are the working directory and each folder in order.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_ManySourceFolders_CreatesTheScopeOnce()
    {
        // Arrange: eight source files in eight distinct folders, two of them repeated, and one in the working directory
        using var tree = new TestTree();
        var sources = new List<string>();
        for (var index = 0; index < 8; index++)
        {
            tree.Write($"d{index}/doc.md", "D");
            sources.Add($"d{index}/doc.md");
        }

        sources.Add("d0/other.md");
        sources.Add("d7/other.md");
        sources.Add("top.md");
        var seen = new List<ScopeOptions>();
        var access = With("block");

        // Act
        using var scope = CreateUsing(access, tree.Root, sources, FileSystemPrimitives.ForCurrentPlatform(), seen);

        // Assert: one creation over every distinct root
        Assert.Single(seen);
        Assert.Equal([tree.Root, .. Enumerable.Range(0, 8).Select(index => tree.R($"d{index}"))], scope.Roots);
        Assert.Equal("D", scope.ReadAllText(tree.R("d5/doc.md")));
    }

    /// <summary>
    ///     Validates that a missing working directory is reported as the catalog does, not as a missing source folder,
    ///     even though the source files are named.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_WorkingDirectoryMissing_NotBlamedOnSourceFile()
    {
        // Arrange
        using var tree = new TestTree();
        var access = With("within");

        // Act
        var error = Assert.Throws<PathException>(() => access.CreateContentScope(tree.R("gone"), ["docs/a.md"]));

        // Assert
        Assert.Equal(PathFault.NotFound, error.Fault);
        Assert.Equal(tree.R("gone"), error.Input);
        Assert.DoesNotContain("folder of", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("a.md", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that a missing root is blamed on the source file whose folder it is, whichever candidate that is, and
    ///     that a missing root that is not the folder of any source file is propagated unchanged.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_MissingRootOfAnotherSource_BlamesThatSourceOnly()
    {
        // Arrange: a factory that reports a given path as missing, as when a root vanishes while the scope is created
        using var tree = new TestTree();
        var access = With("block");
        string[] sources = ["one/a.md", "two/b.md"];
        Scope Missing(string path) => throw new PathException(PathFault.NotFound, path, "it is gone");

        // Act
        var earlier = Assert.Throws<PathException>(
            () => access.CreateContentScopeUsing(tree.Root, sources, _ => Missing(tree.R("one"))));
        var other = Assert.Throws<PathException>(
            () => access.CreateContentScopeUsing(tree.Root, sources, _ => Missing(tree.R("elsewhere"))));

        // Assert
        Assert.Equal(PathFault.NotFound, earlier.Fault);
        Assert.Equal(tree.R("one"), earlier.Input);
        Assert.Contains("it is the folder of 'one/a.md'", earlier.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("b.md", earlier.Message, StringComparison.Ordinal);
        Assert.Equal(tree.R("elsewhere"), other.Input);
        Assert.Equal(new PathException(PathFault.NotFound, tree.R("elsewhere"), "it is gone").Message, other.Message);
    }

    /// <summary>
    ///     Validates that a root that is not on a known local file system is refused with NetworkRefused and the fix a
    ///     command-line user can follow, naming the root as written, with no handle leaked.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_RootNotLocal_NetworkRefusedWithCommandLineFix()
    {
        // Arrange
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.O("remote"));
        var primitives = NotLocal(tree.O("remote"))!;
        var access = With("within", "root", "outside/remote");

        // Act
        var error = Assert.Throws<PathAccessException>(() => CreateUsing(access, tree.Base, NoSources, primitives));
        var leaked = primitives.Leaked();

        // Assert
        Assert.Equal(PathFault.NetworkRefused, error.Fault);
        Assert.Equal("outside/remote", error.Input);
        Assert.Equal(
            "Path 'outside/remote' is on a network share or a file system not known to be local; use a root on a local file system, or run with --file-access follow.",
            error.Message);
        Assert.Empty(leaked);
    }

    /// <summary>
    ///     Validates that a default root that is not local is a real fault: it is raised with the command-line fix, not
    ///     skipped like a nesting refusal, and no handle leaked.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_DefaultRootNotLocal_NetworkRefusedNotSkipped()
    {
        // Arrange
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.O("remote"));
        var primitives = NotLocal(tree.O("remote"))!;
        var access = With("block");

        // Act
        var error = Assert.Throws<PathAccessException>(
            () => CreateUsing(access, tree.Root, [tree.O("remote/doc.md")], primitives));
        var leaked = primitives.Leaked();

        // Assert
        Assert.Equal(PathFault.NetworkRefused, error.Fault);
        Assert.Equal(
            $"Path '{tree.O("remote")}' is on a network share or a file system not known to be local; use a root on a local file system, or run with --file-access follow.",
            error.Message);
        Assert.Empty(leaked);
    }

    /// <summary>
    ///     Validates that the command-line fix names the source of the mode when there is one.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_RootNotLocalWithSource_NamesTheSource()
    {
        // Arrange
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.O("remote"));
        var primitives = NotLocal(tree.O("remote"))!;
        var access = new FileAccessCommandLine();
        access.Accept("--file-access", "within", "CANVASNET_FILE_ACCESS");
        access.Accept("--allow-root", "outside/remote", "CANVASNET_ROOTS");

        // Act
        var error = Assert.Throws<PathAccessException>(() => CreateUsing(access, tree.Base, NoSources, primitives));

        // Assert
        Assert.Equal(
            "Path 'outside/remote' is on a network share or a file system not known to be local; use a root on a local file system, or run with CANVASNET_FILE_ACCESS follow.",
            error.Message);
    }

    /// <summary>
    ///     Validates that a platform without race-safe operations is refused and never falls back to the name-based
    ///     primitives, in a contained mode.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_PrimitivesWithoutRaceSafety_RefusedNeverManaged()
    {
        // Arrange
        using var tree = new TestTree();
        var readsOnly = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.RaceSafeRead };
        var seen = new List<ScopeOptions>();

        // Act
        var explicitRoot = Assert.Throws<PathException>(() => CreateUsing(With("within", "root"), tree.Base, NoSources, readsOnly, seen));
        var defaultRoot = Assert.Throws<PathException>(() => CreateUsing(With("block"), tree.Root, NoSources, readsOnly, seen));

        // Assert
        Assert.Equal(PathFault.Unsupported, explicitRoot.Fault);
        Assert.Equal(PathFault.Unsupported, defaultRoot.Fault);
        Assert.All(seen, options => Assert.False(options.AcceptReducedGuarantees));
    }

    /// <summary>
    ///     Validates that a hard-linked file is refused when it is read in both contained modes, because the helper never
    ///     allows hard links, and that the options never ask for either opt-in.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentScope_HardLinkedFile_RefusedInWithinAndBlock()
    {
        foreach (var mode in new[] { "within", "block" })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt", "A");
            tree.HardLink("b.txt", tree.R("a.txt"));
            var access = With(mode);
            var seen = new List<ScopeOptions>();

            // Act
            using var scope = CreateUsing(access, tree.Root, NoSources, FileSystemPrimitives.ForCurrentPlatform(), seen);
            var error = Assert.Throws<PathAccessException>(() => scope.ReadAllText("b.txt"));

            // Assert
            Assert.Equal(PathFault.HardLinkRefused, error.Fault);
            Assert.All(seen, options => Assert.False(options.AllowHardLinks || options.AcceptReducedGuarantees));
        }
    }

    /// <summary>
    ///     Validates that the options describe the same run as the scope, explicit roots as written and default roots as
    ///     chosen, without the opt-ins and with the other settings at their defaults, and that they create an equal scope.
    /// </summary>
    [Fact]
    public void FileAccessCommandLine_CreateContentOptions_Contained_DescribesTheRunWithoutOptIns()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        var explicitRoots = With("block", tree.Root);
        var defaultRoots = With("within");

        // Act
        var given = explicitRoots.CreateContentOptions(tree.Base, NoSources);
        var chosen = defaultRoots.CreateContentOptions(tree.Root, ["docs/a.md"]);
        using var fromOptions = Scope.Create(chosen);
        using var scope = defaultRoots.CreateContentScope(tree.Root, ["docs/a.md"]);

        // Assert
        Assert.Equal(new ScopeOptions { BaseDirectory = tree.Base, LinkMode = LinkMode.Block, Roots = [tree.Root] }, given);
        Assert.Equal(new ScopeOptions { BaseDirectory = tree.Root, LinkMode = LinkMode.Within, Roots = [tree.Root, tree.R("docs")] }, chosen);
        Assert.Equal(scope.Roots, fromOptions.Roots);
        Assert.False(chosen.AcceptReducedGuarantees || chosen.AllowHardLinks || chosen.ReadOnly);
    }
}
