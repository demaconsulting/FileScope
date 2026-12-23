using System.Text;

namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Seeded robustness tests of the resolver: random and hostile reference text must never throw, never escape a
///     contained scope, and always normalize to the same form. They stand in for a fuzz harness, which this repository
///     does not have; every seed is fixed, so a failure is reproducible.
/// </summary>
public class ResourceRobustnessTests
{
    /// <summary>The fragments that random references are built from: separators, dots, schemes, devices, and controls.</summary>
    private static readonly string[] Pieces =
    [
        "a", "b.txt", "docs", "outside", "f.txt", "secret.txt", "..", ".", "...", "/", "\\", "//", "\\\\", ":", "C:", "c:\\",
        "file:///", "file://", "https://", "http:", "data:", "%2e%2e", "%2F", "%5C", "%00", "\u0001", "\n", "\u007F", " ", "\t",
        "?", "#", "*", "|", "\"", "<", ">", "CON", "NUL.txt", "~1", "é", "\u202E", ".\u200B", "x:y", ":$DATA", "\\\\.\\", "\\\\?\\",
    ];

    /// <summary>
    ///     Builds a random reference from the fragments.
    /// </summary>
    /// <param name="random">The seeded generator.</param>
    /// <returns>The reference text.</returns>
    private static string RandomReference(Random random)
    {
        var count = random.Next(0, 9);
        var builder = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            builder.Append(Pieces[random.Next(Pieces.Length)]);
            if (random.Next(3) == 0)
            {
                builder.Append(random.Next(2) == 0 ? '/' : '\\');
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Validates for many seeded random references that classification and parsing never throw, that a refusal is a
    ///     one-line message, and that an accepted location is normalized: no backslash, no dot or empty segment, no '..'
    ///     after a name, and parsing it again changes nothing.
    /// </summary>
    /// <param name="seed">The seed.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(20260101)]
    [InlineData(20261223)]
    public void ResourceRobustness_ContentLocation_RandomReferences_NeverThrowAndAlwaysNormalized(int seed)
    {
        // Arrange
        var random = new Random(seed);
        var referrer = ContentLocation.Parse("docs/sub/doc.md");

        // Act / Assert
        for (var i = 0; i < 2000; i++)
        {
            var text = RandomReference(random);
            var parsed = ContentLocation.TryParse(text, out var location, out var decision);
            var resolved = referrer.TryResolve(text, out var target, out var resolveDecision);
            foreach (var d in new[] { decision, resolveDecision })
            {
                if (!d.IsAllowed)
                {
                    Assert.DoesNotContain('\n', d.Message);
                    Assert.DoesNotContain('\r', d.Message);
                    Assert.NotEqual(PathFault.None, d.Fault);
                }
            }

            foreach (var accepted in new[] { parsed ? location : (ContentLocation?)null, resolved ? target : (ContentLocation?)null })
            {
                if (accepted is { } value)
                {
                    AssertNormalized(value, text);
                }
            }
        }
    }

    /// <summary>
    ///     Asserts that a location is in normal form and that parsing its path returns it unchanged.
    /// </summary>
    /// <param name="location">The location.</param>
    /// <param name="source">The text it came from, for the failure message.</param>
    private static void AssertNormalized(ContentLocation location, string source)
    {
        Assert.DoesNotContain('\\', location.Path);
        var segments = location.Path.Length == 0 ? [] : location.Path.Split('/');
        var seenName = false;
        foreach (var segment in segments)
        {
            Assert.False(segment.Length == 0 || segment == ".", $"'{source}' gave '{location.Path}'");
            if (segment == "..")
            {
                Assert.False(seenName, $"'{source}' gave '{location.Path}'");
            }
            else
            {
                seenName = true;
            }
        }

        Assert.Equal(location.IsEscaping, segments.Length > 0 && segments[0] == "..");
        Assert.Equal(location, ContentLocation.Parse(location.Path));
    }

    /// <summary>
    ///     Validates for many seeded random references that a memory resolver never throws and that everything it opens
    ///     was added under the root.
    /// </summary>
    [Fact]
    public void ResourceRobustness_MemoryResources_RandomReferences_NeverThrowAndStayBelowTheRoot()
    {
        // Arrange
        var random = new Random(42);
        var memory = new MemoryResources().Add("a", "a").Add("docs/b.txt", "b").Add("docs/sub/f.txt", "f");
        var referrers = new[] { ContentLocation.Root, ContentLocation.Parse("docs/doc.md"), ContentLocation.Parse("docs/sub/x.md"), ContentLocation.Parse("../up.md") };

        // Act / Assert
        for (var i = 0; i < 4000; i++)
        {
            var reference = RandomReference(random);
            var referrer = referrers[random.Next(referrers.Length)];
            if (memory.TryOpen(reference, referrer, out var resource, out var decision))
            {
                using (resource)
                {
                    Assert.False(resource.Location.IsEscaping);
                    Assert.StartsWith("memory:", resource.Identity, StringComparison.Ordinal);
                    Assert.True(memory.Contains(resource.Location));
                }
            }
            else
            {
                Assert.False(decision.IsAllowed);
                Assert.Null(resource);
            }
        }
    }

    /// <summary>
    ///     Validates for many seeded random references, from several referrers, that a contained scope never throws and
    ///     never opens anything outside its root, whatever the mode, and that a link and a hard link planted for the
    ///     purpose never lead out.
    /// </summary>
    /// <param name="mode">The contained link mode.</param>
    [Theory]
    [InlineData(LinkMode.Within)]
    [InlineData(LinkMode.Block)]
    public void ResourceRobustness_ContainedScope_RandomReferences_NeverOpenOutsideTheRoot(LinkMode mode)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a", "inside");
        tree.Write("b.txt", "inside");
        tree.Write("docs/f.txt", "inside");
        tree.FolderLink("escape", tree.Outside);
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var scope = tree.OpenScope(mode);
        var random = new Random(7);
        var referrers = new[] { ContentLocation.Root, ContentLocation.Parse("docs/doc.md"), ContentLocation.Parse("../outside/x.md") };
        var rootPrefix = tree.Root + Path.DirectorySeparatorChar;
        var opened = 0;

        // Act
        for (var i = 0; i < 3000; i++)
        {
            var reference = RandomReference(random);
            if (i % 5 == 0)
            {
                reference = new[] { "escape/", "../outside/", "hl.txt", tree.Outside + "/", new Uri(tree.O("f.txt")).AbsoluteUri }[random.Next(5)] + reference;
            }

            if (scope.TryOpen(reference, referrers[random.Next(referrers.Length)], out var resource, out var decision))
            {
                opened++;
                using (resource)
                {
                    // Assert: whatever opened is a file under the root
                    Assert.StartsWith(rootPrefix, resource.Identity, StringComparison.OrdinalIgnoreCase);
                    Assert.NotEqual(TestTree.Secret, new StreamReader(resource.Stream).ReadToEnd());
                }
            }
            else
            {
                Assert.False(decision.IsAllowed);
            }
        }

        // Assert: the generator reached real files, so the check above was exercised
        Assert.True(opened > 0);
    }
}
