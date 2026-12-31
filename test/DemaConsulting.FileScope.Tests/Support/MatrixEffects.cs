namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Reads the real effect of an allowed operation of the security matrix from two snapshots of the tree (see
///     <see cref="Snapshot"/>: <c>L:target</c> for a link, <c>D</c> for a folder, <c>F:content</c> for a file), never from
///     what the fixture was meant to do. The functions are pure, so a test can show that a tree that did not change, or
///     changed some other way, is no effect: an effect is named only when the tree after the call is exactly the tree
///     that the effect predicts from the tree before it.
/// </summary>
internal static class MatrixEffects
{
    /// <summary>The prefix of the text of an effect the tree does not show.</summary>
    public const string WrongEffectPrefix = "wrong-effect: ";

    /// <summary>The prefix of the text of a listing that is not the folder listed.</summary>
    public const string WrongListingPrefix = "wrong-listing: ";

    /// <summary>The effect of an operation that left the tree as it was (never an effect of the matrix).</summary>
    public const string Unchanged = "unchanged";

    /// <summary>The name of the folder of the scope in a tree (see <c>TestTree.Root</c>).</summary>
    private const string RootFolder = "root";

    /// <summary>
    ///     Gives the key of a full path in a snapshot: relative to the base folder, with forward slashes.
    /// </summary>
    /// <param name="baseFolder">The base folder of the tree.</param>
    /// <param name="fullPath">The full path, not resolved through any link.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(string baseFolder, string fullPath) =>
        Path.GetRelativePath(baseFolder, Path.GetFullPath(fullPath)).Replace('\\', '/');

    /// <summary>
    ///     Tells whether any of the keys lies outside the folder of the scope.
    /// </summary>
    /// <param name="keys">The keys.</param>
    /// <returns>True when a key is not the root or under it.</returns>
    public static bool IsOutsideRoot(params string[] keys) =>
        keys.Any(key => !IsAtOrUnder(key, RootFolder));

    /// <summary>
    ///     Predicts the tree after a move: the source subtree is gone, a destination that existed is replaced, and every
    ///     entry of the source stands under the destination with the description it had (a file keeps its type and
    ///     content, a link keeps its target text), the missing folders of the destination are created, and nothing else
    ///     changes.
    /// </summary>
    /// <param name="before">The tree before.</param>
    /// <param name="sourceKey">The key of the source.</param>
    /// <param name="destinationKey">The key of the destination.</param>
    /// <returns>The tree the move must leave.</returns>
    public static SortedDictionary<string, string> ExpectedAfterMove(
        SortedDictionary<string, string> before,
        string sourceKey,
        string destinationKey)
    {
        var expected = new SortedDictionary<string, string>(before, StringComparer.Ordinal);
        var moving = before.Where(entry => IsAtOrUnder(entry.Key, sourceKey)).ToList();
        foreach (var entry in moving)
        {
            expected.Remove(entry.Key);
        }

        if (before.ContainsKey(destinationKey))
        {
            foreach (var key in before.Keys.Where(key => IsAtOrUnder(key, destinationKey)).ToList())
            {
                expected.Remove(key);
            }
        }

        foreach (var entry in moving)
        {
            expected[destinationKey + entry.Key[sourceKey.Length..]] = entry.Value;
        }

        AddMissingFolders(expected, destinationKey);
        return expected;
    }

    /// <summary>
    ///     Reads the effect of an allowed move: the source is gone, the destination exists with the type and content of
    ///     the source (a moved link is a link with the same target text), the destination that was replaced is gone
    ///     without touching the target of a link or the other name of a hard link, and every other entry is as it was.
    /// </summary>
    /// <param name="before">The tree before.</param>
    /// <param name="after">The tree after.</param>
    /// <param name="sourceKey">The key of the source.</param>
    /// <param name="destinationKey">The key of the destination.</param>
    /// <param name="plantedHardLinks">The keys the fixture made hard links (a fact of the tree before the call).</param>
    /// <returns>
    ///     <c>link-moved</c>, <c>link-replaced</c>, <c>name-replaced</c>, <c>replaced</c>, <c>moved</c> or
    ///     <c>landed-outside</c>; otherwise <see cref="WrongEffectPrefix"/> and the first difference.
    /// </returns>
    public static string ClassifyMove(
        SortedDictionary<string, string> before,
        SortedDictionary<string, string> after,
        string sourceKey,
        string destinationKey,
        IReadOnlySet<string> plantedHardLinks)
    {
        if (!before.TryGetValue(sourceKey, out var source))
        {
            return WrongEffectPrefix + $"the source '{sourceKey}' was not in the tree before the call";
        }

        var difference = FirstDifference(ExpectedAfterMove(before, sourceKey, destinationKey), after);
        if (difference is not null)
        {
            return WrongEffectPrefix + difference;
        }

        before.TryGetValue(destinationKey, out var replaced);
        if (IsOutsideRoot(sourceKey, destinationKey))
        {
            return "landed-outside";
        }

        if (IsLink(source))
        {
            return "link-moved";
        }

        if (IsLink(replaced))
        {
            return "link-replaced";
        }

        if (plantedHardLinks.Contains(destinationKey))
        {
            return "name-replaced";
        }

        return replaced is not null && replaced.StartsWith("F:", StringComparison.Ordinal) ? "replaced" : "moved";
    }

    /// <summary>
    ///     Reads the effect of an allowed write at a name: a write at a link changed the target and kept the link, or
    ///     created the target of a dangling link and kept the link, or replaced the link by a file and left the target
    ///     as it was; a write at a file replaced it (the other name of a hard link keeps its content); a write at a
    ///     missing name created it; no other entry changed.
    /// </summary>
    /// <param name="before">The tree before.</param>
    /// <param name="after">The tree after.</param>
    /// <param name="finalKey">The key of the name written, in its real location.</param>
    /// <param name="baseFolder">The base folder of the tree, which makes the targets of links comparable.</param>
    /// <param name="plantedHardLinks">The keys the fixture made hard links (a fact of the tree before the call).</param>
    /// <param name="content">The content the write puts.</param>
    /// <returns>
    ///     <c>written-at-target</c>, <c>target-created</c>, <c>link-replaced</c>, <c>name-replaced</c>, <c>replaced</c>,
    ///     <c>created</c> or <c>landed-outside</c>; <see cref="Unchanged"/> for a tree that did not change; otherwise
    ///     <see cref="WrongEffectPrefix"/> and the first difference.
    /// </returns>
    public static string ClassifyWrite(
        SortedDictionary<string, string> before,
        SortedDictionary<string, string> after,
        string finalKey,
        string baseFolder,
        IReadOnlySet<string> plantedHardLinks,
        string content)
    {
        if (FirstDifference(before, after) is null)
        {
            return Unchanged;
        }

        before.TryGetValue(finalKey, out var was);
        var file = "F:" + content;
        string? difference;
        if (IsLink(was))
        {
            if (after.TryGetValue(finalKey, out var now) && now == was)
            {
                var targetKey = ResolveLink(baseFolder, finalKey, was["L:".Length..]);
                difference = FirstDifference(WithFile(before, targetKey, file), after);
                if (difference is null)
                {
                    return before.ContainsKey(targetKey) ? "written-at-target" : "target-created";
                }

                return WrongEffectPrefix + difference + $" (the link was kept, so the content belongs at its target '{targetKey}')";
            }

            difference = FirstDifference(WithFile(before, finalKey, file), after);
            return difference is null ? "link-replaced" : WrongEffectPrefix + difference;
        }

        difference = FirstDifference(WithFile(before, finalKey, file), after);
        if (difference is not null)
        {
            return WrongEffectPrefix + difference;
        }

        if (IsOutsideRoot(finalKey))
        {
            return "landed-outside";
        }

        if (was is null)
        {
            return "created";
        }

        return plantedHardLinks.Contains(finalKey) ? "name-replaced" : "replaced";
    }

    /// <summary>
    ///     Predicts the tree after a deletion: the entry at the key and everything under it are gone (a link is one entry,
    ///     never followed, so the target of a link stays), and nothing else changes.
    /// </summary>
    /// <param name="before">The tree before.</param>
    /// <param name="key">The key of the entry deleted.</param>
    /// <returns>The tree the deletion must leave.</returns>
    public static SortedDictionary<string, string> ExpectedAfterDelete(SortedDictionary<string, string> before, string key)
    {
        var expected = new SortedDictionary<string, string>(before, StringComparer.Ordinal);
        foreach (var entry in before.Keys.Where(entry => IsAtOrUnder(entry, key)).ToList())
        {
            expected.Remove(entry);
        }

        return expected;
    }

    /// <summary>
    ///     Reads the effect of an allowed deletion from the tree: the entry named and what is under it are gone, a link
    ///     (its description in the tree before is <c>L:</c>) is removed as a name and its target is untouched, and every
    ///     other entry is as it was; a tree that did not change is <see cref="Unchanged"/>, never an effect.
    /// </summary>
    /// <param name="before">The tree before.</param>
    /// <param name="after">The tree after.</param>
    /// <param name="key">The key of the entry deleted, in its real location.</param>
    /// <returns>
    ///     <c>deleted</c> or <c>link-removed</c>; <see cref="Unchanged"/> for a tree that did not change; otherwise
    ///     <see cref="WrongEffectPrefix"/> and the first difference.
    /// </returns>
    public static string ClassifyDelete(
        SortedDictionary<string, string> before,
        SortedDictionary<string, string> after,
        string key)
    {
        if (FirstDifference(before, after) is null)
        {
            return Unchanged;
        }

        var difference = FirstDifference(ExpectedAfterDelete(before, key), after);
        if (difference is not null)
        {
            return WrongEffectPrefix + difference;
        }

        return before.TryGetValue(key, out var was) && IsLink(was) ? "link-removed" : "deleted";
    }

    /// <summary>
    ///     Reads the effect of an allowed listing: the names and the kinds listed are the entries of the folder the path
    ///     leads to, in ordinal order, with a link listed as a link (never followed) and a hard-linked file as a file.
    /// </summary>
    /// <param name="listed">The entries listed, as name and kind.</param>
    /// <param name="before">The tree (the listing changes nothing).</param>
    /// <param name="folderKey">The key of the folder as the path leads to it, which may be a link to a folder.</param>
    /// <param name="baseFolder">The base folder of the tree, which makes the targets of links comparable.</param>
    /// <returns><c>listed</c>, or <see cref="WrongListingPrefix"/> and what was expected.</returns>
    public static string ClassifyList(
        IReadOnlyList<(string Name, EntryKind Kind)> listed,
        SortedDictionary<string, string> before,
        string folderKey,
        string baseFolder)
    {
        var real = folderKey;
        for (var hops = 0; hops < 16 && before.TryGetValue(real, out var description) && IsLink(description); hops++)
        {
            real = ResolveLink(baseFolder, real, description["L:".Length..]);
        }

        if (!before.TryGetValue(real, out var folder) || folder != "D")
        {
            return WrongListingPrefix + $"'{real}' is not a folder of the tree";
        }

        var expected = before
            .Where(entry => entry.Key.StartsWith(real + "/", StringComparison.Ordinal) && entry.Key.IndexOf('/', real.Length + 1) < 0)
            .Select(entry => (Name: entry.Key[(real.Length + 1)..], Kind: KindOf(entry.Value)))
            .ToList();
        var same = expected.Count == listed.Count && expected.Zip(listed).All(pair => pair.First == pair.Second);
        return same
            ? "listed"
            : WrongListingPrefix + $"expected [{Describe(expected)}] but listed [{Describe(listed)}]";
    }

    /// <summary>
    ///     Describes the first difference between the tree a call must leave and the tree it left.
    /// </summary>
    /// <param name="expected">The tree expected.</param>
    /// <param name="actual">The tree found.</param>
    /// <returns>The description, or null when the trees are equal.</returns>
    public static string? FirstDifference(SortedDictionary<string, string> expected, SortedDictionary<string, string> actual)
    {
        foreach (var key in expected.Keys.Union(actual.Keys).Order(StringComparer.Ordinal))
        {
            expected.TryGetValue(key, out var wanted);
            actual.TryGetValue(key, out var found);
            if (wanted != found)
            {
                return $"'{key}' should be {wanted ?? "(missing)"} but is {found ?? "(missing)"}";
            }
        }

        return null;
    }

    /// <summary>
    ///     Tells whether a key is a path or under it.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="path">The key of the folder.</param>
    /// <returns>True when the key is the path or below it.</returns>
    private static bool IsAtOrUnder(string key, string path) =>
        key == path || key.StartsWith(path + "/", StringComparison.Ordinal);

    /// <summary>
    ///     Tells whether the description of an entry is a link.
    /// </summary>
    /// <param name="description">The description, or null for a missing entry.</param>
    /// <returns>True for a link.</returns>
    private static bool IsLink(string? description) =>
        description is not null && description.StartsWith("L:", StringComparison.Ordinal);

    /// <summary>
    ///     Gives the kind of an entry from its description.
    /// </summary>
    /// <param name="description">The description.</param>
    /// <returns>The kind.</returns>
    private static EntryKind KindOf(string description)
    {
        if (IsLink(description))
        {
            return EntryKind.Link;
        }

        if (description == "D")
        {
            return EntryKind.Folder;
        }

        return description.StartsWith("F:", StringComparison.Ordinal) ? EntryKind.File : EntryKind.Other;
    }

    /// <summary>
    ///     Writes the entries of a listing as text.
    /// </summary>
    /// <param name="entries">The entries.</param>
    /// <returns>The text.</returns>
    private static string Describe(IEnumerable<(string Name, EntryKind Kind)> entries) =>
        string.Join(", ", entries.Select(entry => $"{entry.Name}:{entry.Kind}"));

    /// <summary>
    ///     Gives the key of the target of a link, as the link text names it.
    /// </summary>
    /// <param name="baseFolder">The base folder of the tree.</param>
    /// <param name="linkKey">The key of the link.</param>
    /// <param name="text">The target text of the link, absolute or relative to the folder of the link.</param>
    /// <returns>The key of the target.</returns>
    private static string ResolveLink(string baseFolder, string linkKey, string text)
    {
        var slash = linkKey.LastIndexOf('/');
        var folder = slash < 0 ? string.Empty : linkKey[..slash].Replace('/', Path.DirectorySeparatorChar);
        return KeyOf(baseFolder, Path.IsPathRooted(text) ? text : Path.Join(baseFolder, folder, text));
    }

    /// <summary>
    ///     Predicts the tree after a write: the file at a key with the content, and the folders it needed.
    /// </summary>
    /// <param name="before">The tree before.</param>
    /// <param name="key">The key of the file.</param>
    /// <param name="file">The description of the file.</param>
    /// <returns>The tree expected.</returns>
    private static SortedDictionary<string, string> WithFile(SortedDictionary<string, string> before, string key, string file)
    {
        var expected = new SortedDictionary<string, string>(before, StringComparer.Ordinal) { [key] = file };
        AddMissingFolders(expected, key);
        return expected;
    }

    /// <summary>
    ///     Adds the folders above a key that the tree does not have yet, which a write or a move creates.
    /// </summary>
    /// <param name="tree">The tree to add to.</param>
    /// <param name="key">The key.</param>
    private static void AddMissingFolders(SortedDictionary<string, string> tree, string key)
    {
        for (var slash = key.IndexOf('/'); slash >= 0; slash = key.IndexOf('/', slash + 1))
        {
            tree.TryAdd(key[..slash], "D");
        }
    }
}
