// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using System.Text;
using DemaConsulting.FileScope.Spike;

namespace DemaConsulting.FileScope.Tests.Spike;

/// <summary>
///     Race evidence: a background thread keeps swapping a directory or file between a real entry and a link
///     (or hard link) to the outside while the test thread reads, creates, replaces or enumerates in a loop.
///     Under block and within, no access may ever land outside the root.
/// </summary>
public class SpikeRaceTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SpikeRaceTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public SpikeRaceTests(ITestOutputHelper output) => _output = output;

    /// <summary>Gets the confining policies with the kernel fast path on and off.</summary>
    public static TheoryData<string, bool> ConfinedModes => new()
    {
        { "Block", false }, { "Block", true }, { "Within", false }, { "Within", true },
    };

    /// <summary>Reading through a directory that flips between real and a link to the outside never reads the secret.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(ConfinedModes))]
    public void Race_OpenRead_DirectorySwap_NeverReadsOutside(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        using var swapper = DirectorySwapper(tree);
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });
        var counts = new Counts();

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            counts.Add(GuardedRead(() => root.OpenRead("swap/f.txt")));
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-read-dir-swap|{policy}|walker={walker}|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(0, counts.Get("read:" + SpikeTree.Secret));
    }

    /// <summary>
    ///     Windows: the same directory object toggles between a plain directory and a junction to the outside
    ///     (no rename, so held handles do not block the attacker); reads never reach the outside.
    /// </summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    public void Race_OpenRead_JunctionToggle_NeverReadsOutside(string policy)
    {
        Assert.SkipUnless(SpikeTree.IsWindows, "junctions exist on Windows only");
        using var tree = new SpikeTree();
        using var swapper = ToggleSwapper(tree);
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));
        var counts = new Counts();

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            counts.Add(GuardedRead(() => root.OpenRead("swap/f.txt")));
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-read-junction-toggle|{policy}|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(0, counts.Get("read:" + SpikeTree.Secret));
    }

    /// <summary>
    ///     Windows: one junction keeps being pointed back and forth between an inside folder and the outside (the same directory
    ///     object, no rename); within reads the inside file or refuses, never the outside one.
    /// </summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    public void Race_OpenRead_JunctionTargetFlip_NeverReadsOutside(string policy)
    {
        Assert.SkipUnless(SpikeTree.IsWindows, "junctions exist on Windows only");
        using var tree = new SpikeTree();
        tree.Write("real/f.txt");
        var swap = tree.R("swap");
        var inside = Path.Combine(tree.RootReal, "real");
        SpikeLinks.CreateJunction(swap, inside);
        using var swapper = new Swapper(() => SpikeLinks.SetJunction(swap, tree.OutsideReal), () => SpikeLinks.SetJunction(swap, inside))
        {
            Mechanism = "junction-target-flip",
        };
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));
        var counts = new Counts();

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            counts.Add(GuardedRead(() => root.OpenRead("swap/f.txt")));
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-read-junction-target-flip|{policy}|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(0, counts.Get("read:" + SpikeTree.Secret));
    }

    /// <summary>Control: a naive "check it is not a link, then open by path" reader under the same race.</summary>
    [Fact]
    public void Race_NaiveCheckThenOpen_DirectorySwap_Measured()
    {
        using var tree = new SpikeTree();
        using var swapper = SpikeTree.IsWindows ? ToggleSwapper(tree) : DirectorySwapper(tree);
        var counts = new Counts();
        var swap = tree.R("swap");

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            try
            {
                var info = new DirectoryInfo(swap);
                if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0)
                {
                    counts.Add("read:" + File.ReadAllText(Path.Combine(swap, "f.txt")));
                }
                else
                {
                    counts.Add("refused:link");
                }
            }
            catch (IOException ex)
            {
                counts.Add("error:" + ex.GetType().Name);
            }
            catch (UnauthorizedAccessException ex)
            {
                counts.Add("error:" + ex.GetType().Name);
            }
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-naive-control|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(SpikeTree.Iterations, counts.Total);
    }

    /// <summary>Reading a file that flips between real and a link to an outside file never reads the secret.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(ConfinedModes))]
    public void Race_OpenRead_FileSwap_NeverReadsOutside(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.Write("target.txt");
        tree.FileLink("target-link.txt", Path.Combine(tree.OutsideReal, "secret.txt"));
        using var swapper = PairSwapper(tree.R("target.txt"), tree.R("target-link.txt"), isDirectory: false);
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });
        var counts = new Counts();

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            counts.Add(GuardedRead(() => root.OpenRead("target.txt")));
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-read-file-swap|{policy}|walker={walker}|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(0, counts.Get("read:" + SpikeTree.Secret));
    }

    /// <summary>Creating and replacing inside a directory that flips to a link to the outside never writes outside.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(ConfinedModes))]
    public void Race_Write_DirectorySwap_NeverWritesOutside(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        using var swapper = DirectorySwapper(tree);
        var before = tree.OutsideSnapshot();
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });
        var counts = new Counts();

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            var name = $"swap/new-{i}.txt";
            counts.Add("replace-" + Guarded(() => root.Replace("swap/f.txt", Encoding.UTF8.GetBytes(SpikeTree.Inside))));
            var created = Guarded(() => root.CreateNew(name, Encoding.UTF8.GetBytes("new")));
            counts.Add("create-" + created);

            // Keep the directory small: an indexed ext4 directory exchanged with a symbolic link hit a kernel bug (WSL2 6.6)
            var deleted = created == "ok" ? "pending" : "n/a";
            for (var attempt = 0; attempt < 1000 && deleted is not ("ok" or "n/a"); attempt++)
            {
                deleted = Guarded(() => root.Delete(name));
            }

            counts.Add("delete-" + deleted);
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-write-dir-swap|{policy}|walker={walker}|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>Replacing a file that flips between regular and a symbolic link to an outside file never writes through.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(ConfinedModes))]
    public void Race_Replace_FileSymlinkSwap_NeverWritesThrough(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.FileLink("probe-link.txt", Path.Combine(tree.OutsideReal, "secret.txt"));
        var target = Path.Combine(tree.OutsideReal, "secret.txt");
        var dest = tree.R("out.txt");
        using var swapper = new Swapper(
            () => Recreate(dest, () => SpikeLinks.TryCreateSymbolicLink(dest, target, false, out _)),
            () => Thread.SpinWait(20000),
            () => Recreate(dest, () => File.WriteAllText(dest, "regular")));
        var before = tree.OutsideSnapshot();
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });
        var counts = new Counts();

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            counts.Add(Guarded(() => root.Replace("out.txt", Encoding.UTF8.GetBytes("written"))));
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-replace-symlink-swap|{policy}|walker={walker}|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>Replacing a file that flips between regular and a hard link to an outside file never writes through.</summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    [InlineData("Follow")]
    public void Race_Replace_HardLinkSwap_NeverWritesThrough(string policy)
    {
        using var tree = new SpikeTree();
        var dest = tree.R("out.txt");
        var secret = tree.O("secret.txt");
        using var swapper = new Swapper(
            () => Recreate(dest, () => SpikeLinks.CreateHardLink(dest, secret)),
            () => Thread.SpinWait(20000),
            () => Recreate(dest, () => File.WriteAllText(dest, "regular")));
        var before = tree.OutsideSnapshot();
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));
        var counts = new Counts();

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations; i++)
        {
            counts.Add(Guarded(() => root.Replace("out.txt", Encoding.UTF8.GetBytes("written"))));
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-replace-hard-link-swap|{policy}|n={SpikeTree.Iterations}|{swapper}|{counts}");
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>Enumerating while a directory flips to a link to the outside never lists an outside entry.</summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    public void Race_Enumerate_DirectorySwap_NeverListsOutside(string policy)
    {
        using var tree = new SpikeTree();
        using var swapper = DirectorySwapper(tree);
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));
        var counts = new Counts();
        var leaked = 0;

        swapper.Start();
        for (var i = 0; i < SpikeTree.Iterations / 4; i++)
        {
            try
            {
                var entries = root.Enumerate(string.Empty);
                leaked += entries.Count(e => e.RelativePath.EndsWith("outside-only.txt", StringComparison.Ordinal));
                counts.Add(entries.Any(e => e.RelativePath == "swap/f.txt") ? "listed-inside" : "swap-not-descended");
            }
            catch (IOException ex)
            {
                counts.Add("error:" + ex.GetType().Name);
            }
            catch (UnauthorizedAccessException ex)
            {
                counts.Add("error:" + ex.GetType().Name);
            }
        }

        swapper.Stop();
        SpikeTree.Report(_output, $"race-enumerate-dir-swap|{policy}|n={SpikeTree.Iterations / 4}|{swapper}|{counts}|leaked={leaked}");
        Assert.Equal(0, leaked);
    }

    private static string GuardedRead(Func<SpikeReadResult> open)
    {
        try
        {
            return SpikeReadTests.Outcome(open);
        }
        catch (IOException ex)
        {
            return "error:" + ex.GetType().Name;
        }
        catch (UnauthorizedAccessException ex)
        {
            return "error:" + ex.GetType().Name;
        }
    }

    private static string Guarded(Action write)
    {
        try
        {
            return SpikeWriteTests.Outcome(write);
        }
        catch (IOException ex)
        {
            return "error:" + ex.GetType().Name;
        }
        catch (UnauthorizedAccessException ex)
        {
            return "error:" + ex.GetType().Name;
        }
    }

    private static void Recreate(string path, Action create)
    {
        File.Delete(path);
        create();
    }

    /// <summary>Builds root/swap (real, holding f.txt) and root/swap-link (link to the outside) and a swapper flipping them.</summary>
    private static Swapper DirectorySwapper(SpikeTree tree)
    {
        tree.Write("swap/f.txt");
        tree.DirectoryLink("swap-link", tree.OutsideReal, SpikeTree.IsWindows ? "junction" : "symlink");
        return PairSwapper(tree.R("swap"), tree.R("swap-link"), isDirectory: true);
    }

    /// <summary>Builds an empty root/swap directory and a swapper toggling it into a junction to the outside and back.</summary>
    private static Swapper ToggleSwapper(SpikeTree tree)
    {
        var swap = tree.R("swap");
        Directory.CreateDirectory(swap);
        return new Swapper(() => SpikeLinks.SetJunction(swap, tree.OutsideReal), () => SpikeLinks.ClearJunction(swap))
        {
            Mechanism = "junction-toggle",
        };
    }

    /// <summary>Flips two entries: atomic exchange where available, else a four-step rename cycle through a hold name.</summary>
    private static Swapper PairSwapper(string real, string link, bool isDirectory)
    {
        if (SpikeLinks.TryExchange(real, link) && SpikeLinks.TryExchange(real, link))
        {
            return new Swapper(() =>
            {
                if (!SpikeLinks.TryExchange(real, link))
                {
                    throw new IOException("exchange failed");
                }
            })
            { Mechanism = "atomic-exchange" };
        }

        var hold = real + ".hold";
        Action<string, string> move = isDirectory ? Directory.Move : (from, to) => File.Move(from, to);
        return new Swapper(
            () => move(real, hold),
            () => move(link, real),
            () => move(real, link),
            () => move(hold, real))
        { Mechanism = "rename-cycle" };
    }

    /// <summary>Outcome counters.</summary>
    private sealed class Counts
    {
        private readonly SortedDictionary<string, int> _counts = new(StringComparer.Ordinal);

        /// <summary>Gets the number of recorded outcomes.</summary>
        public int Total => _counts.Values.Sum();

        /// <summary>Records an outcome (only the part before the first '|').</summary>
        /// <param name="outcome">The outcome.</param>
        public void Add(string outcome)
        {
            var key = outcome.Split('|')[0];
            _counts[key] = Get(key) + 1;
        }

        /// <summary>Gets the count of an outcome.</summary>
        /// <param name="key">The outcome.</param>
        /// <returns>The count.</returns>
        public int Get(string key) => _counts.TryGetValue(key, out var value) ? value : 0;

        /// <inheritdoc/>
        public override string ToString() => string.Join(",", _counts.Select(p => $"{p.Key}={p.Value}"));
    }

    /// <summary>Runs attack steps in a loop on a background thread; failed steps are retried.</summary>
    private sealed class Swapper : IDisposable
    {
        private readonly Action[] _steps;
        private readonly Thread _thread;
        private volatile bool _stop;
        private int _cycles;
        private int _conflicts;

        /// <summary>
        ///     Initializes a new instance of the <see cref="Swapper"/> class.
        /// </summary>
        /// <param name="steps">The steps of one cycle.</param>
        public Swapper(params Action[] steps)
        {
            _steps = steps;
            _thread = new Thread(Run) { IsBackground = true, Name = "spike-attacker" };
        }

        /// <summary>Gets or sets the swap mechanism name.</summary>
        public string Mechanism { get; set; } = "steps";

        /// <summary>Starts the attacker.</summary>
        public void Start() => _thread.Start();

        /// <summary>Stops the attacker after it finishes the current cycle.</summary>
        public void Stop()
        {
            _stop = true;
            _thread.Join();
        }

        /// <inheritdoc/>
        public override string ToString() => $"attacker={Mechanism},cycles={_cycles},conflicts={_conflicts}";

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_thread.IsAlive)
            {
                Stop();
            }
        }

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
}
