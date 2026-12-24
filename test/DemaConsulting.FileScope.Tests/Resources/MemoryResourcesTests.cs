using System.Text;

namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Unit tests of the MemoryResources unit: content at logical locations, relative resolution against a referrer,
///     masking, case handling, and safe concurrent use.
/// </summary>
public class MemoryResourcesTests
{
    /// <summary>
    ///     Validates that content is opened by a reference relative to the referrer's folder, with the stream, the found
    ///     location, the memory identity, and the length of the stored bytes.
    /// </summary>
    [Fact]
    public void MemoryResources_TryOpen_RelativeToReferrer_ReturnsContentLocationAndIdentity()
    {
        // Arrange
        var memory = new MemoryResources().Add("docs/img/a.txt", "hello");
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var opened = memory.TryOpen("img/a.txt", referrer, out var resource, out var decision);

        // Assert
        Assert.True(opened);
        Assert.NotNull(resource);
        using (resource)
        {
            Assert.True(decision.IsAllowed);
            Assert.Equal("docs/img/a.txt", resource.Location.Path);
            Assert.Equal("memory:docs/img/a.txt", resource.Identity);
            Assert.Equal(5, resource.Length);
            Assert.False(resource.ReducedGuarantees);
            Assert.True(resource.Stream.CanRead);
            Assert.True(resource.Stream.CanSeek);
            Assert.False(resource.Stream.CanWrite);
            using var reader = new StreamReader(resource.Stream, Encoding.UTF8);
            Assert.Equal("hello", reader.ReadToEnd());
        }
    }

    /// <summary>
    ///     Validates that two spellings of one reference are one resource and that the namespace is ordinal, so a different
    ///     case is a miss.
    /// </summary>
    [Fact]
    public void MemoryResources_TryOpen_SpellingsAndCase_NormalizedAndOrdinal()
    {
        // Arrange
        var memory = new MemoryResources().Add("docs/a.txt", "a");

        // Act
        var plain = memory.TryOpen("docs/a.txt", default, out var first, out _);
        var dotted = memory.TryOpen(@".\docs\x\..\a.txt", default, out var second, out _);
        var upper = memory.TryOpen("DOCS/A.TXT", default, out var third, out var upperDecision);

        // Assert
        using (first)
        using (second)
        {
            Assert.True(plain);
            Assert.True(dotted);
            Assert.Equal(first!.Identity, second!.Identity);
        }

        Assert.False(upper);
        Assert.Null(third);
        Assert.Equal(PathFault.NotFound, upperDecision.Fault);
    }

    /// <summary>
    ///     Validates that a miss is NotFound, that a masked location is Hidden, and that Remove and Add uncover it.
    /// </summary>
    [Fact]
    public void MemoryResources_HideRemoveAdd_MissHiddenAndRestored()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "a");

        // Act / Assert
        Assert.False(memory.TryOpen("missing.txt", default, out _, out var missing));
        Assert.Equal(PathFault.NotFound, missing.Fault);

        memory.Hide("a.txt");
        Assert.False(memory.Contains(ContentLocation.Parse("a.txt")));
        Assert.False(memory.TryOpen("a.txt", default, out _, out var hidden));
        Assert.Equal(PathFault.Hidden, hidden.Fault);
        Assert.True(hidden.IsMissing());
        Assert.Empty(memory.Locations);

        memory.Add("a.txt", "again");
        Assert.True(memory.TryOpen("a.txt", default, out var restored, out _));
        restored.Dispose();

        memory.Hide("a.txt").Remove("a.txt");
        Assert.False(memory.TryOpen("a.txt", default, out _, out var removed));
        Assert.Equal(PathFault.NotFound, removed.Fault);
    }

    /// <summary>
    ///     Validates that a rooted reference is refused Rooted, that a target above the root is refused Escapes, and that
    ///     a reference that climbs and comes back is resolved inside the root.
    /// </summary>
    [Fact]
    public void MemoryResources_TryOpen_RootedAndEscaping_Refused()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "a").Add("docs/b.txt", "b");
        var referrer = ContentLocation.Parse("docs/doc.md");

        // Act
        var rooted = memory.TryOpen("/a.txt", referrer, out _, out var rootedDecision);
        var escaping = memory.TryOpen("../../a.txt", referrer, out _, out var escapingDecision);
        var back = memory.TryOpen("../a.txt", referrer, out var found, out _);
        found?.Dispose();

        // Assert
        Assert.False(rooted);
        Assert.Equal(PathFault.Rooted, rootedDecision.Fault);
        Assert.False(escaping);
        Assert.Equal(PathFault.Escapes, escapingDecision.Fault);
        Assert.True(back);
    }

    /// <summary>
    ///     Validates that remote, network, device, stream, and control-character references are refused before any lookup,
    ///     even when content with that name could be stored.
    /// </summary>
    [Fact]
    public void MemoryResources_TryOpen_NeverLocalForms_RefusedBeforeLookup()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "a");
        var expected = new Dictionary<string, PathFault>
        {
            ["https://example.com/a.txt"] = PathFault.RemoteRefused,
            [@"\\srv\share\a.txt"] = PathFault.NetworkRefused,
            [@"\\.\COM1"] = PathFault.DeviceNamespace,
            ["a.txt:stream"] = PathFault.AlternateStream,
            ["a\u0001.txt"] = PathFault.InvalidName,
            ["C:a.txt"] = PathFault.DriveRelative,
        };

        // Act / Assert
        foreach (var (reference, fault) in expected)
        {
            Assert.False(memory.TryOpen(reference, default, out var resource, out var decision));
            Assert.Null(resource);
            Assert.Equal(fault, decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that content is copied when it is added: changing the source array afterwards does not change what is
    ///     read, and that Add replaces existing content.
    /// </summary>
    [Fact]
    public void MemoryResources_Add_CopiesAndReplaces()
    {
        // Arrange
        var bytes = "one"u8.ToArray();
        var memory = new MemoryResources().Add("a.bin", bytes);
        bytes[0] = (byte)'X';

        // Act
        Assert.True(memory.TryReadAllBytes("a.bin", default, 100, out var before, out _));
        memory.Add("a.bin", "two");
        Assert.True(memory.TryReadAllBytes("a.bin", default, 100, out var after, out _));

        // Assert
        Assert.Equal("one", Encoding.UTF8.GetString(before));
        Assert.Equal("two", Encoding.UTF8.GetString(after));
    }

    /// <summary>
    ///     Validates that text is stored as UTF-8 without a byte-order mark.
    /// </summary>
    [Fact]
    public void MemoryResources_AddText_Utf8WithoutBom()
    {
        // Arrange
        var memory = new MemoryResources().Add("a.txt", "é");

        // Act
        memory.TryReadAllBytes("a.txt", default, 100, out var bytes, out _);

        // Assert
        Assert.Equal(new byte[] { 0xC3, 0xA9 }, bytes);
    }

    /// <summary>
    ///     Validates that a location must name an entry below the root, and that null and non-relative text are refused.
    /// </summary>
    [Fact]
    public void MemoryResources_InvalidLocation_Throws()
    {
        // Arrange
        var memory = new MemoryResources();

        // Act / Assert
        Assert.Throws<ArgumentException>(() => memory.Add(string.Empty, "x"));
        Assert.Throws<ArgumentException>(() => memory.Add("../x.txt", "x"));
        Assert.Throws<ArgumentException>(() => memory.Add("a/../../x.txt", "x"));
        Assert.Throws<ArgumentException>(() => memory.Remove("."));
        Assert.Throws<ArgumentException>(() => memory.Hide(".."));
        Assert.Equal(PathFault.Rooted, Assert.Throws<PathException>(() => memory.Add("/x.txt", "x")).Fault);
        Assert.Equal(PathFault.RemoteRefused, Assert.Throws<PathException>(() => memory.Add("https://x/y", "x")).Fault);
        Assert.Throws<ArgumentNullException>(() => memory.Add(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => memory.Add("a", (string)null!));
        Assert.Throws<ArgumentNullException>(() => memory.TryOpen(null!, default, out _, out _));
    }

    /// <summary>
    ///     Validates that the locations that hold content are listed in ordinal order, without hidden ones.
    /// </summary>
    [Fact]
    public void MemoryResources_Locations_OrdinalOrderWithoutHidden()
    {
        // Arrange
        var memory = new MemoryResources().Add("b.txt", "b").Add("a/z.txt", "z").Add("B.txt", "B").Add("gone.txt", "g").Hide("gone.txt");

        // Act
        var locations = memory.Locations.Select(l => l.Path).ToList();

        // Assert
        Assert.Equal(["B.txt", "a/z.txt", "b.txt"], locations);
        Assert.True(memory.Contains(ContentLocation.Parse("a/z.txt")));
        Assert.False(memory.Contains(ContentLocation.Parse("gone.txt")));
    }

    /// <summary>
    ///     Validates that an instance created to ignore case finds a location in any case, reports the spelling that was
    ///     added first as the location and identity, and so treats every spelling as one resource.
    /// </summary>
    [Fact]
    public void MemoryResources_IgnoreCase_OneResourceForEverySpelling()
    {
        // Arrange
        var memory = new MemoryResources(ignoreCase: true).Add("Docs/Read.MD", "one");
        memory.Add("docs/read.md", "two");

        // Act
        var found = memory.TryOpen("DOCS/READ.md", default, out var resource, out _);

        // Assert
        Assert.True(found);
        using (resource)
        {
            Assert.Equal("Docs/Read.MD", resource!.Location.Path);
            Assert.Equal("memory:Docs/Read.MD", resource.Identity);
        }

        Assert.Single(memory.Locations);
        Assert.True(memory.TryReadAllBytes("docs/READ.md", default, 100, out var bytes, out _));
        Assert.Equal("two", Encoding.UTF8.GetString(bytes));
        memory.Hide("DOCS/read.md");
        Assert.False(memory.TryOpen("Docs/Read.MD", default, out _, out var decision));
        Assert.Equal(PathFault.Hidden, decision.Fault);
    }

    /// <summary>
    ///     Validates that concurrent adds, opens, hides, and listings never fail or return torn content.
    /// </summary>
    [Fact]
    public void MemoryResources_ConcurrentUse_NoFailures()
    {
        // Arrange
        var memory = new MemoryResources().Add("fixed.txt", "fixed");
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();

        // Act
        Parallel.For(0, 400, i =>
        {
            memory.Add($"dir/{i % 20}.txt", $"content-{i % 20}");
            if (i % 7 == 0)
            {
                memory.Hide($"dir/{i % 20}.txt");
            }

            if (memory.TryOpen("fixed.txt", default, out var resource, out _))
            {
                using (resource)
                {
                    using var reader = new StreamReader(resource.Stream);
                    var text = reader.ReadToEnd();
                    if (text != "fixed")
                    {
                        failures.Add(text);
                    }
                }
            }
            else
            {
                failures.Add("fixed.txt missing");
            }

            if (memory.TryOpen($"dir/{i % 20}.txt", default, out var other, out var decision))
            {
                using (other)
                {
                    using var reader = new StreamReader(other.Stream);
                    var text = reader.ReadToEnd();
                    if (text != $"content-{i % 20}")
                    {
                        failures.Add(text);
                    }
                }
            }
            else if (!decision.IsMissing())
            {
                failures.Add(decision.Fault.ToString());
            }

            _ = memory.Locations.Count;
        });

        // Assert
        Assert.Empty(failures);
    }
}
