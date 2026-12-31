namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of the native name contract (the name decided is the name acted on): a name that is longer than the
///     operating system allows is refused with TooLong before any decision or native call uses it, and is never cut to a
///     shorter name that is another entry. Through the public API only.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates the name-integrity contract at the system level: a name of 32,779 code units that starts with the name
    ///     of an existing file is refused with TooLong by every operation that takes a path, in every link mode, and is
    ///     never acted on as the 22-unit name that a 16-bit native length would wrap it to (which on Windows is the
    ///     existing file itself: the move, delete, replace, and create all reached it before the length was checked). The
    ///     existing file keeps its content, the predicate of a conditional deletion never runs, and nothing else is
    ///     created.
    /// </summary>
    [Fact]
    public void FileScope_OverlongName_WithExistingPrefix_TooLongAndPrefixFileUntouched()
    {
        // Arrange: root/secrets.txt exists; the overlong name starts with its name
        var overlong = "secrets.txt" + new string('x', 32768);
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            using var tree = new TestTree();
            tree.Write("secrets.txt", "SECRET");
            tree.Write("public.md", "PUBLIC");
            using var scope = tree.OpenScope(mode);
            var ran = false;

            // Act
            var decisions = new List<(string Operation, bool Succeeded, PathDecision Decision)>();
            decisions.Add(("write", scope.TryWriteAllText(overlong, "X", out var write), write));
            decisions.Add(("create new", scope.TryCreateNew(overlong, out var created, out var createNew), createNew));
            created?.Dispose();
            decisions.Add(("create or replace", scope.TryCreateOrReplace(overlong, out var replaced, out var replace), replace));
            replaced?.Dispose();
            decisions.Add(("create folder", scope.TryCreateFolder(overlong, out _, out var folder), folder));
            decisions.Add(("delete", scope.TryDelete(overlong, out var delete), delete));
            decisions.Add(("delete if", scope.TryDeleteIf(overlong, _ => ran = true, out _, out var deleteIf), deleteIf));
            decisions.Add(("delete empty folder", scope.TryDeleteEmptyFolder(overlong, out var deleteEmpty), deleteEmpty));
            decisions.Add(("delete tree", scope.TryDeleteTree(overlong, out var deleteTree), deleteTree));
            decisions.Add(("move source", scope.TryMove(overlong, "moved.txt", false, out var moveSource), moveSource));
            decisions.Add(("move destination", scope.TryMove("public.md", overlong, true, out var moveDestination), moveDestination));
            decisions.Add(("move destination without overwrite", scope.TryMove("public.md", overlong, false, out var moveNew), moveNew));
            decisions.Add(("open read", scope.TryOpenRead(overlong, out var opened, out var openRead), openRead));
            opened?.Dispose();
            decisions.Add(("read", scope.TryReadAllText(overlong, out _, out var read), read));
            decisions.Add(("exists", scope.TryExists(overlong, out _, out var exists), exists));

            // Assert: each is refused as TooLong, the predicate never ran, and the files are as they were
            Assert.All(decisions, d => Assert.False(d.Succeeded, $"{mode} {d.Operation}"));
            Assert.All(decisions, d => Assert.True(d.Decision.Fault == PathFault.TooLong, $"{mode} {d.Operation}: {d.Decision.Fault}"));
            Assert.False(ran, mode.ToString());
            Assert.Equal("SECRET", File.ReadAllText(tree.R("secrets.txt")));
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("public.md")));
            Assert.Equal(["public.md", "secrets.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
        }
    }
}
