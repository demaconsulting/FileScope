using System.Collections.ObjectModel;

namespace DemaConsulting.FileScope;

/// <summary>
///     The one parser, help text, message set, and content-scope factory of the shared file-access command line
///     (<c>--file-access</c> and <c>--allow-root</c>) that a DEMA Consulting tool offers when it opens files named by
///     documents or configuration files.
/// </summary>
/// <remarks>
///     <para>
///         The values, the defaults, the conflicts, the help lines, and the messages of the two options are decided here
///         once, so every tool that uses the helper behaves and speaks identically. A tool that only opens files the user
///         names or files of its own state does not expose the options (the contract in
///         <c>cli-contract.md</c>). A tool that does expose them feeds the helper the options it meets
///         (<see cref="Consume"/> from an argument list,
///         <see cref="Accept"/> for one option and value, for example from an environment variable), and before it opens
///         any input it creates the scope that the files named by documents or configuration files are read through
///         (<see cref="CreateContentScope"/>, or <see cref="CreateContentOptions"/> for a tool that adds its own scope
///         settings). Every mistake is raised before any input is read, with the message that a tool prints as it is after
///         <c>Error: </c>.
///     </para>
///     <para>
///         The helper makes no security decision of its own and never compares path text to decide anything: it records
///         the options, and <see cref="Scope.Create(ScopeOptions)"/> decides what a root is, which roots lie inside one
///         another, which file systems are local, and which links are refused, on file identity. The scopes it creates
///         never set <see cref="ScopeOptions.AcceptReducedGuarantees"/> or <see cref="ScopeOptions.AllowHardLinks"/>:
///         there is no command-line switch for either, so a root on a network share, a platform without race-safe
///         operations, and a hard-linked file are refused with a message that tells the user to run with
///         <c>--file-access follow</c>.
///     </para>
///     <para>
///         One instance serves one run. It is not thread-safe: parse the command line on one thread, then share the
///         scope. Its members that read the file system (<see cref="CreateContentOptions"/> and
///         <see cref="CreateContentScope"/>) open and close handles; the others have no side effects.
///     </para>
/// </remarks>
public sealed class FileAccessCommandLine
{
    /// <summary>The name of the option that selects the link mode.</summary>
    public const string ModeOption = "--file-access";

    /// <summary>The name of the option that adds an allowed root; it may be repeated.</summary>
    public const string RootOption = "--allow-root";

    /// <summary>The text of the follow mode value.</summary>
    private const string FollowValue = "follow";

    /// <summary>The text of the within mode value.</summary>
    private const string WithinValue = "within";

    /// <summary>The text of the block mode value.</summary>
    private const string BlockValue = "block";

    /// <summary>The legacy value that meant "follow" and is refused.</summary>
    private const string LegacyAny = "any";

    /// <summary>The legacy value that meant "within" and is refused.</summary>
    private const string LegacyRoots = "roots";

    /// <summary>The legacy value that meant "refuse links" and is refused.</summary>
    private const string LegacyNoLinks = "no-symlinks";

    /// <summary>The separator between the tokens of a legacy combined value.</summary>
    private const char LegacyTokenSeparator = ',';

    /// <summary>The fix that every mode refusal ends with, before an optional replacement.</summary>
    private const string ModeValuesHint = "takes follow, within, or block";

    /// <summary>The note that the <c>no-symlinks</c> replacement also confines files to the roots (the old value did not).</summary>
    private const string ConfineNote = " (block also keeps files inside the allowed roots)";

    /// <summary>The fix of a missing mode value.</summary>
    private const string MissingModeHint = "it needs a mode: follow, within, or block";

    /// <summary>The fix of a missing root value.</summary>
    private const string MissingRootHint = "it needs a folder or file";

    /// <summary>The fix of the conflict between roots and an explicit follow mode, before the mode's name.</summary>
    private const string FollowConflictHint = "it cannot be used with ";

    /// <summary>The fix of a root that is not on a local file system, before the mode's name.</summary>
    private const string NotLocalHint = "use a root on a local file system, or run with ";

    /// <summary>The two help lines, as read-only usage and description columns.</summary>
    private static readonly IReadOnlyList<(string Usage, string Description)> HelpText = Array.AsReadOnly(
    [
        ("--file-access <mode>", "How files named by documents are opened: follow (default), within, or block"),
        ("--allow-root <folder or file>", "A folder or file those files may be in (repeatable; implies within)"),
    ]);

    /// <summary>The roots in the order they were given, as written.</summary>
    private readonly List<string> _roots = [];

    /// <summary>The live read-only view of <see cref="_roots"/> that <see cref="Roots"/> hands out.</summary>
    private readonly ReadOnlyCollection<string> _rootsView;

    /// <summary>The mode of the last <see cref="ModeOption"/> value, or <see langword="null"/> when none was given.</summary>
    private LinkMode? _explicitMode;

    /// <summary>The name that messages use for the last mode value: its source or the option name.</summary>
    private string _modeName = ModeOption;

    /// <summary>The name that messages use for the first root: its source or the option name.</summary>
    private string _rootName = RootOption;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FileAccessCommandLine"/> class with no option given: the mode is
    ///     <see cref="LinkMode.Follow"/> and there are no roots.
    /// </summary>
    public FileAccessCommandLine() => _rootsView = new ReadOnlyCollection<string>(_roots);

    /// <summary>
    ///     Gets the two help lines every tool prints, as the usage column and the description column.
    /// </summary>
    /// <remarks>
    ///     The words are normative. The usage text has no indentation and no padding: a tool pads it to its own layout
    ///     (for example <c>$"  {usage,-30} {description}"</c>; the longer usage is 29 characters), which keeps the lines
    ///     identical across tools whatever their column widths.
    /// </remarks>
    public static IReadOnlyList<(string Usage, string Description)> HelpLines => HelpText;

    /// <summary>
    ///     Gets the effective link mode: the last <see cref="ModeOption"/> value, else <see cref="LinkMode.Within"/> when a
    ///     root was given, else <see cref="LinkMode.Follow"/>.
    /// </summary>
    public LinkMode Mode => _explicitMode ?? (_roots.Count > 0 ? LinkMode.Within : LinkMode.Follow);

    /// <summary>
    ///     Gets a value indicating whether the effective <see cref="Mode"/> is <see cref="LinkMode.Within"/> or
    ///     <see cref="LinkMode.Block"/>, so that the content scope is contained.
    /// </summary>
    public bool IsContained => Mode != LinkMode.Follow;

    /// <summary>
    ///     Gets the <see cref="RootOption"/> values as written (not trimmed, not resolved, not checked), in the order given.
    /// </summary>
    /// <remarks>A read-only view of the list the instance owns; it shows roots accepted later.</remarks>
    public IReadOnlyList<string> Roots => _rootsView;

    /// <summary>
    ///     Decides whether an argument is exactly one of the two options of this contract.
    /// </summary>
    /// <remarks>
    ///     The comparison is ordinal (case-sensitive), so a tool decides in one place whether to hand an argument to
    ///     <see cref="Consume"/>. A form such as <c>--file-access=within</c> is not recognized; a tool that wants it splits
    ///     it and calls <see cref="Accept"/>.
    /// </remarks>
    /// <param name="argument">The argument as written. Must not be null.</param>
    /// <returns>True for <see cref="ModeOption"/> and <see cref="RootOption"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="argument"/> is null.</exception>
    public static bool IsOption(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        return string.Equals(argument, ModeOption, StringComparison.Ordinal)
            || string.Equals(argument, RootOption, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds the refusal for an option that has no value, so a tool whose parser finds the gap itself (a
    ///     command-line framework, for example) raises the identical message.
    /// </summary>
    /// <remarks>
    ///     The helper owns the message texts, so no tool words this refusal itself. The exception is returned, not thrown,
    ///     so the caller decides where to throw it.
    /// </remarks>
    /// <param name="option">The option that has no value: <see cref="ModeOption"/> or <see cref="RootOption"/>.</param>
    /// <param name="source">
    ///     Where the option came from, named in the message instead of the option; <see langword="null"/> for the option
    ///     name.
    /// </param>
    /// <returns>A <see cref="PathException"/> with <see cref="PathFault.InvalidOption"/> and the shared message.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="option"/> is null.</exception>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="option"/> is not one of the two options, or <paramref name="source"/> is empty or
    ///     white space.
    /// </exception>
    public static PathException MissingValue(string option, string? source = null)
    {
        ArgumentNullException.ThrowIfNull(option);
        RequireOption(option);
        var name = NameOf(option, source);
        var hint = string.Equals(option, ModeOption, StringComparison.Ordinal) ? MissingModeHint : MissingRootHint;
        return new PathException(PathFault.InvalidOption, name, hint);
    }

    /// <summary>
    ///     Reads the option at <paramref name="index"/> and its value, and returns the index after the value.
    /// </summary>
    /// <remarks>
    ///     The value is the next argument whatever it looks like: an argument that looks like another option is an
    ///     ordinary value here (an invalid mode, or a root that does not exist) and is refused with the shared message that
    ///     says so. Only the end of the list is a missing value. Nothing changes when the option is refused.
    /// </remarks>
    /// <param name="args">The arguments of the tool. Must not be null.</param>
    /// <param name="index">The position of the option in <paramref name="args"/>.</param>
    /// <returns>The index after the value, where the tool continues.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="args"/> or an argument read from it is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="index"/> is not a position in the list.</exception>
    /// <exception cref="ArgumentException">Thrown when the argument at <paramref name="index"/> is not one of the two options.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidOption"/> for a missing or refused value; see <see cref="Accept"/>.
    /// </exception>
    public int Consume(IReadOnlyList<string> args, int index)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, args.Count);

        // The argument must be one of the two options; the next one, if any, is its value
        var option = args[index];
        RequireOption(option);
        if (index + 1 >= args.Count)
        {
            throw MissingValue(option);
        }

        Accept(option, args[index + 1]);
        return index + 2;
    }

    /// <summary>
    ///     Accepts one option and its value.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         For <see cref="ModeOption"/> the value is trimmed and compared case-insensitively with <c>follow</c>,
    ///         <c>within</c>, and <c>block</c>; the last value wins. The values of earlier tools (<c>any</c>, <c>roots</c>,
    ///         <c>no-symlinks</c>, <c>roots,no-symlinks</c>, and <c>no-symlinks,roots</c>, tokens trimmed, any case) are
    ///         refused with a message that names the replacement and are never mapped, because they are not equivalent
    ///         (<c>no-symlinks</c> did not confine files to roots). For <see cref="RootOption"/> the value is kept as
    ///         written; whether it exists is decided when the scope is created, so every root problem is reported with the
    ///         catalog message.
    ///     </para>
    ///     <para>Atomic: a refused value leaves the state unchanged.</para>
    /// </remarks>
    /// <param name="option">The option: <see cref="ModeOption"/> or <see cref="RootOption"/>.</param>
    /// <param name="value">The value as written. Must not be null.</param>
    /// <param name="source">
    ///     Where the option came from, named in every message instead of the option (an environment variable, for example),
    ///     so the user sees what to correct; <see langword="null"/> for the option name.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="option"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="option"/> is not one of the two options, or <paramref name="source"/> is empty or
    ///     white space.
    /// </exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidOption"/> for a mode value that is not valid or is a legacy value, and
    ///     for a root value that is empty or white space (a missing value).
    /// </exception>
    public void Accept(string option, string value, string? source = null)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(value);
        RequireOption(option);
        var name = NameOf(option, source);

        // A root is recorded as written; the first root names the roots in the conflict message
        if (string.Equals(option, RootOption, StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw MissingValue(option, source);
            }

            if (_roots.Count == 0)
            {
                _rootName = name;
            }

            _roots.Add(value);
            return;
        }

        // A mode is parsed before anything is stored, so a refused value changes nothing
        _explicitMode = ParseMode(value.Trim(), name);
        _modeName = name;
    }

    /// <summary>
    ///     Creates the options of the content scope of the run, validated, without the opt-ins.
    /// </summary>
    /// <remarks>
    ///     For a tool that needs different settings than <see cref="CreateContentScope"/> gives (<see cref="ScopeOptions.ReadOnly"/>
    ///     or a different <see cref="ScopeOptions.Durability"/>, for example) and builds the scope itself with <c>with</c>.
    ///     The options are validated by creating, then disposing, the scope they describe, so every refusal of
    ///     <see cref="CreateContentScope"/> is raised here too. They never set <see cref="ScopeOptions.AcceptReducedGuarantees"/>
    ///     or <see cref="ScopeOptions.AllowHardLinks"/>; a tool that adds either does so outside the contract. The roots
    ///     are the roots as written, or for the default roots the working directory and the folders that were kept (see
    ///     <see cref="CreateContentScope"/>).
    /// </remarks>
    /// <param name="workingDirectory">The fully qualified working directory, the base of relative roots.</param>
    /// <param name="sourceFiles">The files named on the command line that the tool reads as documents or configuration files.</param>
    /// <returns>The options that describe the same run as <see cref="CreateContentScope"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an element of <paramref name="sourceFiles"/> is null or empty.</exception>
    /// <exception cref="PathException">See <see cref="CreateContentScope"/>.</exception>
    /// <exception cref="PathAccessException">See <see cref="CreateContentScope"/>.</exception>
    public ScopeOptions CreateContentOptions(string workingDirectory, IReadOnlyList<string> sourceFiles)
    {
        var (options, scope) = Build(workingDirectory, sourceFiles, Scope.Create);
        scope.Dispose();
        return options;
    }

    /// <summary>
    ///     Creates the content scope of the run: the scope that the files named by documents or configuration files are
    ///     read and written through.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Run it before the tool opens any input, so that every option mistake is reported first. Conflicts are decided
    ///         on the final state, so <c>--allow-root x --file-access follow --file-access within</c> is valid (the last
    ///         mode wins). For <see cref="LinkMode.Follow"/> the scope is <see cref="Scope.Trusted(string)"/> over the
    ///         working directory. Otherwise it is a contained scope over the roots as written, resolved against the working
    ///         directory; <paramref name="sourceFiles"/> are then ignored.
    ///     </para>
    ///     <para>
    ///         With a contained mode and no root, the roots are the working directory plus the folder of each source file.
    ///         A run does not fail only because one of these roots lies inside another: <see cref="Scope.Create(ScopeOptions)"/>
    ///         accepts nested roots and decides, on file identity and never on path text, which candidate lies inside which.
    ///         A folder that the nesting rules refuse (reached through a link the mode refuses, so that creation fails with
    ///         <see cref="PathFault.LinkRefused"/>, <see cref="PathFault.OutsideRoots"/>, <see cref="PathFault.MountCrossing"/>,
    ///         or <see cref="PathFault.InvalidOption"/>, which is also the refusal of a root whose path cannot be traced) is
    ///         skipped, which only narrows what the run may read: a file there
    ///         is then refused when it is used. Every other failure, for a folder that does not exist
    ///         (<see cref="PathFault.NotFound"/>) or is on a network share (<see cref="PathFault.NetworkRefused"/>, for
    ///         example), is raised.
    ///     </para>
    ///     <para>
    ///         A root on a network share or a file system not known to be local is refused with a message that tells the
    ///         user to use a local root or to run with <c>--file-access follow</c> (the mode's name is the option, or the
    ///         source given to <see cref="Accept"/>). The scope never accepts reduced guarantees or hard links.
    ///     </para>
    ///     <para>The scope holds handles: dispose it when the run ends.</para>
    /// </remarks>
    /// <param name="workingDirectory">The fully qualified working directory, the base of relative roots and files.</param>
    /// <param name="sourceFiles">
    ///     The files named on the command line that the tool reads as documents or configuration files (files whose content
    ///     names other files), as written; their folders are default roots. Empty when there are none.
    /// </param>
    /// <returns>The scope; the caller disposes it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an element of <paramref name="sourceFiles"/> is null or empty.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidOption"/> when roots were given with an explicit follow mode; with
    ///     <see cref="PathFault.NotFound"/> for a root that does not exist or is neither a regular file nor a folder (the
    ///     message is the catalog's); with <see cref="PathFault.Unsupported"/> for a relative working directory or a
    ///     platform without race-safe operations; and for a source file whose path cannot be resolved, with the fault of
    ///     <see cref="FsPath.Resolve(string, string)"/>.
    /// </exception>
    /// <exception cref="PathAccessException">
    ///     Thrown with <see cref="PathFault.NetworkRefused"/> for a root that is not on a known local file system, and
    ///     with the nesting faults for roots that were given explicitly and lie inside each other through a link.
    /// </exception>
    public Scope CreateContentScope(string workingDirectory, IReadOnlyList<string> sourceFiles) =>
        CreateContentScopeUsing(workingDirectory, sourceFiles, Scope.Create);

    /// <summary>
    ///     Creates the content scope with a given scope factory (the substitution point for tests).
    /// </summary>
    /// <remarks>
    ///     The public methods pass <see cref="Scope.Create(ScopeOptions)"/>; a test passes a factory over injected file
    ///     system primitives, to provoke the faults that a real machine cannot (a network share, a platform without
    ///     race-safe operations).
    /// </remarks>
    /// <param name="workingDirectory">The fully qualified working directory.</param>
    /// <param name="sourceFiles">The document and configuration files of the run.</param>
    /// <param name="create">The factory that creates a scope from options.</param>
    /// <returns>The scope.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an element of <paramref name="sourceFiles"/> is null or empty.</exception>
    /// <exception cref="PathException">See <see cref="CreateContentScope"/>.</exception>
    /// <exception cref="PathAccessException">See <see cref="CreateContentScope"/>.</exception>
    internal Scope CreateContentScopeUsing(
        string workingDirectory,
        IReadOnlyList<string> sourceFiles,
        Func<ScopeOptions, Scope> create) => Build(workingDirectory, sourceFiles, create).Scope;

    /// <summary>
    ///     Gets the name that a message uses for an option: its source, or the option name.
    /// </summary>
    /// <param name="option">The option name.</param>
    /// <param name="source">The source, or <see langword="null"/>.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="source"/> is empty or white space.</exception>
    private static string NameOf(string option, string? source)
    {
        if (source is null)
        {
            return option;
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            throw new ArgumentException("The source must name where the option came from, or be null.", nameof(source));
        }

        return source;
    }

    /// <summary>
    ///     Requires that an argument is one of the two options.
    /// </summary>
    /// <param name="option">The argument.</param>
    /// <exception cref="ArgumentException">Thrown when it is neither <see cref="ModeOption"/> nor <see cref="RootOption"/>.</exception>
    private static void RequireOption(string option)
    {
        if (!IsOption(option))
        {
            throw new ArgumentException($"'{option}' is not {ModeOption} or {RootOption}.", nameof(option));
        }
    }

    /// <summary>
    ///     Parses a trimmed mode value, refusing every other value with the shared message.
    /// </summary>
    /// <param name="value">The trimmed value.</param>
    /// <param name="name">The name that the message uses for the option.</param>
    /// <returns>The mode.</returns>
    /// <exception cref="PathException">Thrown for a legacy or unknown value.</exception>
    private static LinkMode ParseMode(string value, string name)
    {
        if (string.Equals(value, FollowValue, StringComparison.OrdinalIgnoreCase))
        {
            return LinkMode.Follow;
        }

        if (string.Equals(value, WithinValue, StringComparison.OrdinalIgnoreCase))
        {
            return LinkMode.Within;
        }

        if (string.Equals(value, BlockValue, StringComparison.OrdinalIgnoreCase))
        {
            return LinkMode.Block;
        }

        // A legacy value names its replacement; any other value only repeats what is valid
        var hint = $"{name} {ModeValuesHint}";
        var replacement = LegacyReplacement(value);
        if (replacement is not null)
        {
            hint += $": write {replacement.Value.Mode} instead of {value}{replacement.Value.Note}";
        }

        throw new PathException(PathFault.InvalidOption, value, hint);
    }

    /// <summary>
    ///     Finds the replacement for a value that earlier tools accepted.
    /// </summary>
    /// <remarks>
    ///     The tokens are split at commas, trimmed, and compared ignoring case. Only the single tokens, and the two
    ///     tokens <c>roots</c> and <c>no-symlinks</c> in either order, are legacy values; anything else (<c>roots,roots</c>,
    ///     <c>roots,</c>, <c>any,roots</c>) is an unknown value.
    /// </remarks>
    /// <param name="value">The trimmed value.</param>
    /// <returns>The replacement mode and the note to add, or <see langword="null"/> for a value that is not a legacy value.</returns>
    private static (string Mode, string Note)? LegacyReplacement(string value)
    {
        var tokens = value.Split(LegacyTokenSeparator, StringSplitOptions.TrimEntries);
        bool Is(string token, string expected) => string.Equals(token, expected, StringComparison.OrdinalIgnoreCase);

        // One token: any, roots, or no-symlinks
        if (tokens.Length == 1)
        {
            if (Is(tokens[0], LegacyAny))
            {
                return (FollowValue, string.Empty);
            }

            if (Is(tokens[0], LegacyRoots))
            {
                return (WithinValue, string.Empty);
            }

            // The old no-symlinks refused links without confining files to roots; block also confines
            return Is(tokens[0], LegacyNoLinks) ? (BlockValue, ConfineNote) : null;
        }

        // Two tokens: roots and no-symlinks, in either order
        if (tokens.Length == 2)
        {
            var rootsThenNoLinks = Is(tokens[0], LegacyRoots) && Is(tokens[1], LegacyNoLinks);
            var noLinksThenRoots = Is(tokens[0], LegacyNoLinks) && Is(tokens[1], LegacyRoots);
            return rootsThenNoLinks || noLinksThenRoots ? (BlockValue, string.Empty) : null;
        }

        return null;
    }

    /// <summary>
    ///     Decides the options and creates the scope of the run through a factory.
    /// </summary>
    /// <param name="workingDirectory">The fully qualified working directory.</param>
    /// <param name="sourceFiles">The document and configuration files of the run.</param>
    /// <param name="create">The factory that creates a scope from options.</param>
    /// <returns>The options that describe the scope and the scope itself.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an element of <paramref name="sourceFiles"/> is null or empty.</exception>
    /// <exception cref="PathException">See <see cref="CreateContentScope"/>.</exception>
    /// <exception cref="PathAccessException">See <see cref="CreateContentScope"/>.</exception>
    private (ScopeOptions Options, Scope Scope) Build(
        string workingDirectory,
        IReadOnlyList<string> sourceFiles,
        Func<ScopeOptions, Scope> create)
    {
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(sourceFiles);
        ArgumentNullException.ThrowIfNull(create);
        if (sourceFiles.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("A source file must be a path, not null or empty.", nameof(sourceFiles));
        }

        // Roots with an explicit follow are a conflict whatever the order of the options; the final state decides
        if (_explicitMode == LinkMode.Follow && _roots.Count > 0)
        {
            throw new PathException(PathFault.InvalidOption, _rootName, FollowConflictHint + _modeName + " " + FollowValue);
        }

        // Follow: the trusted scope of today's tools
        var mode = Mode;
        if (mode == LinkMode.Follow)
        {
            return CreateOne(new ScopeOptions { BaseDirectory = workingDirectory }, create);
        }

        // Explicit roots: exactly those, as written, so messages name them as the user did
        if (_roots.Count > 0)
        {
            return CreateOne(new ScopeOptions { BaseDirectory = workingDirectory, LinkMode = mode, Roots = _roots }, create);
        }

        return BuildDefaultRoots(workingDirectory, sourceFiles, mode, create);
    }

    /// <summary>
    ///     Creates the scope over the default roots: the working directory plus the folder of each source file.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The working directory comes first, then the folder of each source file, and the scope is created once over
    ///         all of them: <see cref="Scope.Create(ScopeOptions)"/> opens a root that lies inside another through the
    ///         outer one and decides on file identity, so the helper compares no path text to decide anything, and the
    ///         cost is that of one scope however many source files a document tool passes. Only equal text is dropped from
    ///         the candidates, to save work: a repeat would be harmless.
    ///     </para>
    ///     <para>
    ///         When that one creation is refused by the nesting rules (a default root reached through a link that the mode
    ///         refuses), the helper cannot tell from the refusal which candidate to leave out, so it falls back to adding
    ///         the folders one at a time on top of the working directory and keeps those that are not refused. A run never
    ///         fails only because one default root lies inside another; the narrower grant is enforced again when a file
    ///         in the dropped folder is used. Only this refusal case pays for more than one scope.
    ///     </para>
    ///     <para>
    ///         A <see cref="PathFault.NotFound"/> is blamed on a source file only when the path it names is the folder of
    ///         that file. The text is compared for the message alone, never for a decision. A missing working directory,
    ///         or any other root, is propagated as it is.
    ///     </para>
    /// </remarks>
    /// <param name="workingDirectory">The fully qualified working directory.</param>
    /// <param name="sourceFiles">The document and configuration files of the run.</param>
    /// <param name="mode">The contained link mode.</param>
    /// <param name="create">The factory that creates a scope from options.</param>
    /// <returns>The options of the chosen roots and the scope over them.</returns>
    /// <exception cref="PathException">Thrown for a failure that is not a nesting refusal, or an unresolvable source file.</exception>
    /// <exception cref="PathAccessException">Thrown for a failure that is not a nesting refusal.</exception>
    private (ScopeOptions Options, Scope Scope) BuildDefaultRoots(
        string workingDirectory,
        IReadOnlyList<string> sourceFiles,
        LinkMode mode,
        Func<ScopeOptions, Scope> create)
    {
        // Collect the distinct candidate folders first, each with the first source file that proposed it. The folder is
        // found lexically, which only proposes a root; Scope.Create decides whether it is one. Equal text is a repeat
        var candidates = new List<(string Folder, string File)>();
        var proposed = new HashSet<string>(StringComparer.Ordinal) { workingDirectory };
        foreach (var file in sourceFiles)
        {
            var folder = FsPath.Resolve(FsPath.Resolve(workingDirectory, file), "..");
            if (proposed.Add(folder))
            {
                candidates.Add((folder, file));
            }
        }

        // One scope over the working directory and every candidate: the common case costs a single creation
        var all = new ScopeOptions
        {
            BaseDirectory = workingDirectory,
            LinkMode = mode,
            Roots = [workingDirectory, .. candidates.Select(candidate => candidate.Folder)],
        };
        try
        {
            return CreateBlamingSourceFile(all, create, candidates);
        }
        catch (Exception ex) when (IsNestingRefusal(ex))
        {
            // The refusal does not say which candidate to leave out; select them one at a time instead
        }

        return BuildDefaultRootsOneByOne(workingDirectory, mode, create, candidates);
    }

    /// <summary>
    ///     Creates the scope over the working directory and then each candidate folder in turn, dropping a folder that the
    ///     nesting rules refuse.
    /// </summary>
    /// <remarks>
    ///     This is the slow path of <see cref="BuildDefaultRoots"/>, taken only when creating one scope over every
    ///     candidate was refused by the nesting rules. Each step creates a scope over the roots chosen so far plus one
    ///     folder, so it costs one scope per candidate; the previous scope is disposed when the next one succeeds, and
    ///     every scope is disposed when a failure propagates.
    /// </remarks>
    /// <param name="workingDirectory">The fully qualified working directory.</param>
    /// <param name="mode">The contained link mode.</param>
    /// <param name="create">The factory that creates a scope from options.</param>
    /// <param name="candidates">The distinct candidate folders with the source file that proposed each.</param>
    /// <returns>The options of the chosen roots and the scope over them.</returns>
    /// <exception cref="PathException">Thrown for a failure that is not a nesting refusal.</exception>
    /// <exception cref="PathAccessException">Thrown for a failure that is not a nesting refusal.</exception>
    private (ScopeOptions Options, Scope Scope) BuildDefaultRootsOneByOne(
        string workingDirectory,
        LinkMode mode,
        Func<ScopeOptions, Scope> create,
        IReadOnlyList<(string Folder, string File)> candidates)
    {
        // The working directory is the first root and must be usable
        var options = new ScopeOptions { BaseDirectory = workingDirectory, LinkMode = mode, Roots = [workingDirectory] };
        var scope = CreateOne(options, create).Scope;
        try
        {
            foreach (var (folder, _) in candidates)
            {
                var candidate = options with { Roots = [.. options.Roots, folder] };
                Scope created;
                try
                {
                    created = CreateBlamingSourceFile(candidate, create, candidates).Scope;
                }
                catch (Exception ex) when (IsNestingRefusal(ex))
                {
                    continue;
                }

                scope.Dispose();
                scope = created;
                options = candidate;
            }
        }
        catch
        {
            scope.Dispose();
            throw;
        }

        return (options, scope);
    }

    /// <summary>
    ///     Creates a scope, explaining a missing default root by the source file that proposed it.
    /// </summary>
    /// <remarks>
    ///     The user never named a default root, so the shared "pass an existing ... as a root" fix would mislead. The
    ///     message is rewritten only for a <see cref="PathFault.NotFound"/> whose <see cref="PathException.Input"/> is the
    ///     folder of a candidate; a missing working directory, or any root that is not a candidate, is propagated as it
    ///     is. The comparison of text chooses the message only and decides nothing about access.
    /// </remarks>
    /// <param name="options">The options to create the scope from.</param>
    /// <param name="create">The factory.</param>
    /// <param name="candidates">The distinct candidate folders with the source file that proposed each.</param>
    /// <returns>The options and the scope.</returns>
    /// <exception cref="PathException">Thrown with the source file named for a missing candidate folder; others are forwarded.</exception>
    /// <exception cref="PathAccessException">Forwarded from <see cref="CreateOne"/>.</exception>
    private (ScopeOptions Options, Scope Scope) CreateBlamingSourceFile(
        ScopeOptions options,
        Func<ScopeOptions, Scope> create,
        IReadOnlyList<(string Folder, string File)> candidates)
    {
        try
        {
            return CreateOne(options, create);
        }
        catch (PathException ex) when (ex.Fault == PathFault.NotFound && IsCandidateFolder(ex.Input, candidates))
        {
            var file = candidates.First(candidate => string.Equals(candidate.Folder, ex.Input, StringComparison.Ordinal)).File;
            throw new PathException(
                PathFault.NotFound,
                ex.Input,
                $"it is the folder of '{file}', which the command line names as a document or configuration file; check the path of that file",
                ex);
        }
    }

    /// <summary>
    ///     Decides whether a path named by a fault is the folder of one of the candidates, for the wording of a message.
    /// </summary>
    /// <param name="input">The path the fault names.</param>
    /// <param name="candidates">The distinct candidate folders with the source file that proposed each.</param>
    /// <returns>True when a candidate has exactly that folder text.</returns>
    private static bool IsCandidateFolder(string input, IReadOnlyList<(string Folder, string File)> candidates) =>
        candidates.Any(candidate => string.Equals(candidate.Folder, input, StringComparison.Ordinal));

    /// <summary>
    ///     Creates a scope through the factory, replacing the catalog's fix for a root that is not local by the one a
    ///     command-line user can follow.
    /// </summary>
    /// <remarks>
    ///     The catalog says "accept reduced guarantees explicitly", which no command-line switch does; the helper never
    ///     accepts them, so the user is told to run with follow instead. Every other fault is forwarded as it is.
    /// </remarks>
    /// <param name="options">The options to create the scope from.</param>
    /// <param name="create">The factory.</param>
    /// <returns>The options and the scope.</returns>
    /// <exception cref="PathException">Forwarded from the factory.</exception>
    /// <exception cref="PathAccessException">Thrown with the command-line fix for <see cref="PathFault.NetworkRefused"/>; others are forwarded.</exception>
    private (ScopeOptions Options, Scope Scope) CreateOne(ScopeOptions options, Func<ScopeOptions, Scope> create)
    {
        try
        {
            return (options, create(options));
        }
        catch (PathAccessException ex) when (ex.Fault == PathFault.NetworkRefused)
        {
            throw new PathAccessException(
                PathFault.NetworkRefused,
                ex.Input,
                NotLocalHint + _modeName + " " + FollowValue,
                ex);
        }
    }

    /// <summary>
    ///     Decides whether a failure to create a scope is the nesting rules refusing a root that lies inside another.
    /// </summary>
    /// <remarks>
    ///     These are the only faults that opening a root inside another raises (a link the mode refuses, a link that leaves
    ///     every root, a mount boundary, a root that cannot be traced); everything else is a real fault of the root.
    /// </remarks>
    /// <param name="ex">The failure.</param>
    /// <returns>True for a nesting refusal.</returns>
    private static bool IsNestingRefusal(Exception ex) => ex switch
    {
        PathAccessException access => access.Fault is PathFault.LinkRefused or PathFault.OutsideRoots or PathFault.MountCrossing,
        PathException input => input.Fault == PathFault.InvalidOption,
        _ => false,
    };
}
