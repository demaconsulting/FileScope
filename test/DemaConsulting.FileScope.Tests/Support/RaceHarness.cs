namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     The real-race harness ported from the TOCTOU spike: an attacker thread keeps swapping an entry between a real
///     folder or file and a link to the outside while the test thread reads in a loop.
/// </summary>
/// <remarks>
///     Race outcomes are counts, not proofs, so race tests assert safety only (no secret read, outside folder
///     unchanged) and report the naive control and liveness in the test output instead of asserting them, which made
///     an earlier spike run flaky. Iterations default to 300 and can be raised with FILESCOPE_RACE_ITERATIONS.
/// </remarks>
internal static class RaceHarness
{
    /// <summary>
    ///     Gets the number of operations each real-race test performs.
    /// </summary>
    public static int Iterations { get; } =
        int.TryParse(Environment.GetEnvironmentVariable("FILESCOPE_RACE_ITERATIONS"), out var n) && n > 0 ? n : 300;

    /// <summary>
    ///     Builds root/swap (a real folder holding f.txt) and root/swap-link (a link to the outside folder) and an
    ///     attacker that flips them: an atomic exchange on Linux and macOS, a four-step rename cycle on Windows.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <returns>The attacker, not yet started.</returns>
    public static Swapper FolderSwapper(TestTree tree)
    {
        tree.Write("swap/f.txt");
        tree.FolderLink("swap-link", tree.Outside);
        return PairSwapper(tree.R("swap"), tree.R("swap-link"));
    }

    /// <summary>
    ///     Builds an empty root/swap folder and an attacker that toggles the same folder object between a plain folder and
    ///     a junction to the outside (Windows).
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <returns>The attacker, not yet started.</returns>
    public static Swapper JunctionToggler(TestTree tree)
    {
        var swap = tree.R("swap");
        Directory.CreateDirectory(swap);
        return new Swapper(() => LinkFactory.SetJunction(swap, tree.Outside), () => LinkFactory.ClearJunction(swap))
        {
            Mechanism = "junction-toggle",
        };
    }

    /// <summary>
    ///     Builds root/swap as a junction to root/real (holding f.txt) and an attacker that keeps pointing the same
    ///     junction at the outside folder and back (Windows).
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <returns>The attacker, not yet started.</returns>
    public static Swapper JunctionTargetFlipper(TestTree tree)
    {
        tree.Write("real/f.txt");
        var swap = tree.R("swap");
        var inside = tree.R("real");
        tree.Junction("swap", inside);
        return new Swapper(() => LinkFactory.SetJunction(swap, tree.Outside), () => LinkFactory.SetJunction(swap, inside))
        {
            Mechanism = "junction-target-flip",
        };
    }

    /// <summary>
    ///     Builds an attacker that keeps creating root/hl.txt as a hard link to outside/secret.txt and removing it
    ///     again, so a walk can open the inside name and lose it before deciding (the unlink-after-open attack).
    /// </summary>
    /// <remarks>
    ///     Hard links need no privilege on any platform. The attacker stops after a removal, so the tree ends without
    ///     the link and the outside file is never changed. On Windows a removal fails while any reader holds the file.
    /// </remarks>
    /// <param name="tree">The tree.</param>
    /// <returns>The attacker, not yet started.</returns>
    public static Swapper HardLinkFlipper(TestTree tree)
    {
        var link = tree.R("hl.txt");
        var secret = tree.O("secret.txt");
        return new Swapper(() => LinkCreator.TryCreate(LinkKind.HardLink, link, secret, false, out _), () => File.Delete(link))
        {
            Mechanism = "hard-link-flip",
        };
    }

    /// <summary>
    ///     Flips two entries: an atomic exchange where available, else a four-step rename cycle through a hold name.
    /// </summary>
    /// <param name="real">The real folder.</param>
    /// <param name="link">The link.</param>
    /// <returns>The attacker, not yet started.</returns>
    private static Swapper PairSwapper(string real, string link)
    {
        if (LinkFactory.TryExchange(real, link) && LinkFactory.TryExchange(real, link))
        {
            return new Swapper(() =>
            {
                if (!LinkFactory.TryExchange(real, link))
                {
                    throw new IOException("exchange failed");
                }
            })
            {
                Mechanism = "atomic-exchange",
            };
        }

        var hold = real + ".hold";
        return new Swapper(
            () => Directory.Move(real, hold),
            () => Directory.Move(link, real),
            () => Directory.Move(real, link),
            () => Directory.Move(hold, real))
        {
            Mechanism = "rename-cycle",
        };
    }
}

/// <summary>
///     Runs attack steps in a loop on a background thread; a step that fails (for example because a held handle pins
///     the folder) is retried.
/// </summary>
internal sealed class Swapper : IDisposable
{
    /// <summary>The steps of one attack cycle.</summary>
    private readonly Action[] _steps;

    /// <summary>The attacker thread.</summary>
    private readonly Thread _thread;

    /// <summary>Set to stop the attacker after its current cycle.</summary>
    private volatile bool _stop;

    /// <summary>The number of completed cycles.</summary>
    private int _cycles;

    /// <summary>The number of failed steps.</summary>
    private int _conflicts;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Swapper"/> class.
    /// </summary>
    /// <param name="steps">The steps of one cycle.</param>
    public Swapper(params Action[] steps)
    {
        _steps = steps;
        _thread = new Thread(Run) { IsBackground = true, Name = "filescope-race-attacker" };
    }

    /// <summary>
    ///     Gets or sets the name of the attack mechanism, for the report.
    /// </summary>
    public string Mechanism { get; set; } = "steps";

    /// <summary>
    ///     Starts the attacker.
    /// </summary>
    public void Start() => _thread.Start();

    /// <summary>
    ///     Stops the attacker after it completes its current cycle, so the tree ends in its original state.
    /// </summary>
    public void Stop()
    {
        _stop = true;
        _thread.Join();
    }

    /// <inheritdoc/>
    public override string ToString() => $"attacker={Mechanism},cycles={_cycles},conflicts={_conflicts}";

    /// <summary>
    ///     Stops the attacker if it is still running.
    /// </summary>
    public void Dispose()
    {
        if (_thread.IsAlive)
        {
            Stop();
        }
    }

    /// <summary>
    ///     The attacker loop: runs the steps in order until stopped at the end of a cycle.
    /// </summary>
    private void Run()
    {
        var index = 0;
        var failuresAfterStop = 0;
        while ((!_stop || index != 0) && failuresAfterStop < 10000)
        {
            try
            {
                _steps[index]();
                index = (index + 1) % _steps.Length;
                if (index == 0)
                {
                    _cycles++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _conflicts++;
                if (_stop)
                {
                    failuresAfterStop++;
                }

                Thread.Yield();
            }
        }
    }
}

/// <summary>
///     Counts race outcomes by kind ("read:INSIDE", "refused:OutsideRoots", ...).
/// </summary>
internal sealed class OutcomeCounts
{
    /// <summary>The counts by outcome.</summary>
    private readonly SortedDictionary<string, int> _counts = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the total number of outcomes.
    /// </summary>
    public int Total => _counts.Values.Sum();

    /// <summary>
    ///     Records an outcome.
    /// </summary>
    /// <param name="outcome">The outcome.</param>
    public void Add(string outcome) => _counts[outcome] = Get(outcome) + 1;

    /// <summary>
    ///     Gets the count of an outcome.
    /// </summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The count.</returns>
    public int Get(string outcome) => _counts.TryGetValue(outcome, out var value) ? value : 0;

    /// <inheritdoc/>
    public override string ToString() => string.Join(",", _counts.Select(p => $"{p.Key}={p.Value}"));
}

/// <summary>
///     The primitives implementations every contract test runs against.
/// </summary>
internal static class PrimitiveMatrix
{
    /// <summary>
    ///     Gets the platform implementation with its kernel fast path, the same implementation forced to walk, and the
    ///     managed implementation.
    /// </summary>
    public static IReadOnlyList<(string Name, IFileSystemPrimitives Primitives, bool UseKernelFastPath)> All { get; } =
    [
        ("native", FileSystemPrimitives.ForCurrentPlatform(), true),
        ("native-walker", FileSystemPrimitives.ForCurrentPlatform(), false),
        ("managed", ManagedPrimitives.Instance, true),
    ];

    /// <summary>
    ///     Gets the race-safe rows (the platform implementation with and without its fast path).
    /// </summary>
    public static IReadOnlyList<(string Name, IFileSystemPrimitives Primitives, bool UseKernelFastPath)> Native { get; } =
        All.Take(2).ToList();
}
