namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of the native name contract for a name that an operation creates (a proposed name): the policy
///     decides on it with the rule of the create and rename primitives, so every form returns a decision, or throws the
///     decision's PathException, and never a PathException that only the primitive raised after the policy had allowed.
///     Through the public API only.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates that on Windows a name with a control character, which an existing entry may have but no create or
    ///     rename may use, is refused with InvalidName by every create and rename form as the final name, as the name of a
    ///     folder that would be created on the way, and as a move destination, in every link mode: each Try form returns
    ///     the decision, each throwing form throws it, and nothing is created.
    /// </summary>
    [Fact]
    public void FileScope_ProposedName_ControlCharacter_InvalidNameByEveryCreateAndRenameForm()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a control character is a legal name on Linux and macOS");

        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/public.md exists; the proposed names hold a tab
            using var tree = new TestTree();
            tree.Write("public.md", "PUBLIC");
            using var scope = tree.OpenScope(mode);
            var finalName = "a\tb.txt";
            var folderName = "new\tfolder/file.txt";

            // Act: each form with each of the two spellings
            var forms = new List<(string Form, Func<string, PathDecision> Try, Action<string> Throwing)>
            {
                ("write all text", p => { scope.TryWriteAllText(p, "X", out var d); return d; }, p => scope.WriteAllText(p, "X")),
                ("write file", p => { scope.TryWriteFile(p, new byte[] { 1 }, out var d); return d; }, p => scope.WriteFile(p, new byte[] { 1 })),
                ("write", p => { scope.TryWrite(p, s => s.WriteByte(1), out var d); return d; }, p => scope.Write(p, s => s.WriteByte(1))),
                ("create new", p => { scope.TryCreateNew(p, out var s, out var d); s?.Dispose(); return d; }, p => scope.CreateNew(p).Dispose()),
                ("create or replace", p => { scope.TryCreateOrReplace(p, out var s, out var d); s?.Dispose(); return d; }, p => scope.CreateOrReplace(p).Dispose()),
                ("open write atomic", p => { scope.TryOpenWriteAtomic(p, out var s, out var d); s?.Dispose(); return d; }, p => scope.OpenWriteAtomic(p).Dispose()),
                ("create folder", p => { scope.TryCreateFolder(p, out _, out var d); return d; }, p => scope.CreateFolder(p)),
                ("move destination", p => { scope.TryMove("public.md", p, false, out var d); return d; }, p => scope.Move("public.md", p)),
                ("move destination, overwrite", p => { scope.TryMove("public.md", p, true, out var d); return d; }, p => scope.Move("public.md", p, overwrite: true)),
            };
            var results = forms
                .SelectMany(f => new[] { finalName, folderName }.Select(p => (f.Form, Path: p, Decision: f.Try(p), Thrown: Record.Exception(() => f.Throwing(p)))))
                .ToList();

            // Assert: every form refused InvalidName, returned or thrown, and nothing was created or moved
            Assert.All(results, r => Assert.True(r.Decision.Fault == PathFault.InvalidName, $"{mode} {r.Form} {r.Path}: {r.Decision.Fault}"));
            Assert.All(results, r => Assert.True(
                r.Thrown is PathException { Fault: PathFault.InvalidName },
                $"{mode} {r.Form} {r.Path}: {r.Thrown?.GetType().Name ?? "no exception"}"));
            Assert.Equal(["public.md"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName).ToArray());
            Assert.Equal("PUBLIC", File.ReadAllText(tree.R("public.md")));
        }
    }
}
