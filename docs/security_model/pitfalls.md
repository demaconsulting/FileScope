# Common Pitfalls

These are the mistakes that callers and tool authors make most often with a scope. Each one is a place where the model
holds and the caller's assumption does not. They are grouped by what the caller was trying to do.

## Choosing and Using a Level

- **Treating `Follow` as a boundary.** `Follow` has no roots and promises nothing about where a program reaches. A write
  to `linked-folder/out.pdf` lands wherever the link on the way leads. A tool that runs on content it does not trust,
  for example a pull request checked out by a CI job, selects `Within` or `Block`.
- **Expecting `Within` to refuse all links.** `Within` follows a link whose final target is under a root of the same
  scope, and a write at such a link replaces the *target*. A host that wants no link at all selects `Block`.
- **Expecting a contained write at a link to behave like a trusted one.** At `Follow` a write replaces the link as a
  name; at `Within` it writes the target in a root and leaves the link; at `Block` it is refused. A tool that moves
  between levels sees the same call do different things, and that difference is by design.
- **Forgetting to dispose a contained scope.** A contained scope holds its roots open, and on Windows a held folder
  cannot be renamed or deleted by another process until the scope is disposed. A trusted scope holds nothing.
- **Setting a mode that the scope refuses.** Roots and deny patterns at `Follow` are `InvalidOption`. Set them only when
  the level is contained.

## Paths and Spellings

- **Treating `Scope.Check` as a promise.** `Scope.Check` is the lexical pre-filter: it refuses a path that is under no
  root as written. A link, a hard link, a mount, or a deny pattern is found only when the entry is opened, so an allowed
  check can still be followed by a refusal.
- **Reusing a path after checking it.** A file system changes while a program runs. Do not check, then open by the same
  text: call the operation, use its result (the opened file, the listing), and handle the refusal.
- **Mixing host paths and content paths.** A path typed on the command line is trusted and belongs to a trusted scope. A
  path named by a document or a configuration file is not, and belongs to the scope that the user's `--file-access`
  selects. A host path read through a contained scope is refused when it lies outside the roots, and a content path read
  through a trusted scope is not judged.
- **Comparing paths as text.** Two roots, or a path and a root, can name the same place with different spellings.
  Compare identities (`FileId`, `IsSameFile`), not real paths, because on macOS two hard links of one file may report
  the same real path.
- **Expecting a case-only rename.** A rename that changes only the case of a name is refused (`Exists`, the destination
  being the source by identity). Rename through a temporary name.

## Roots

- **Granting a file as a file root and writing it through a folder root.** A change to the file of a file root is
  `Denied` by identity even when a folder root of the same scope also contains it. Drop the file root.
- **Naming a root that is a link to a share.** Naming a root authorizes opening it as written, so a root that is a link
  to a network share contacts the share, and the scope then refuses it with `NetworkRefused` unless it accepts reduced
  guarantees. The contact has already happened. Write the real path, or the UNC form, if that is not wanted.
- **Naming a nested root through a link.** `--allow-root docs --allow-root docs/shared` is refused when the scope is
  created if `docs/shared` is reached through a link that the level refuses. Name the real path of the folder that the
  link leads to as its own root, or name no nested root.
- **Expecting a mount to be part of a root.** Another file system mounted inside a root is `MountCrossing`. Grant the
  mounted folder as a root of its own, outside the other root.
- **Granting a folder that holds secrets.** A root grants everything below it. Keep a secret outside every root, because
  a deny pattern is a narrowing rule and not a vault.

## Deny Patterns and Diagnostics

- **Writing a pattern as a name.** A deny pattern is a path relative to a root, not a single name: `.git` denies only a
  `.git` at the root, and `**/.git` denies one at any depth. With nested roots a pattern is written for the deepest root
  that contains the entry, so a pattern written for the outer root does not withhold an entry reached below a nested
  root.
- **Forgetting that a name has other names.** A deny pattern denies a *name*. A hard link to a denied file, made with
  `AllowHardLinks`, is another name whose content is the denied content (on macOS such an allowed name is `Denied`
  instead, because the real path of a hard-linked file cannot be matched, and so is any other hard-linked file when
  deny patterns are set).
- **Reading `LinkRefused` as the only answer for a link.** A link whose own name a deny pattern refuses is `Denied`, not
  `LinkRefused`, at `Block` (and a change at `Within`), because a denied name is decided first. A link whose own name is
  allowed and whose target is denied is `LinkRefused` at `Block` and `Denied` at `Within`.
- **Forwarding diagnostics.** A listing or a glob names the denied entries that it left out. A host that must not
  disclose those names must not pass the diagnostics on. A refusal also confirms that an entry exists: `Denied` is the
  same for a path that exists and one that does not, but a read of a missing name below a denied folder is `NotFound`,
  because only the end of a walk is decided on its real path.
- **Expecting a pattern to match a name that is not valid Unicode.** A name with an unpaired surrogate or U+FFFE (NTFS
  can store one) has no normalized form, so no pattern can be proved not to match it. Where deny patterns are set it is
  `Denied` instead of matched (as a final name, as a real entry, and as an entry that a move or a tree deletion meets),
  a listing leaves it out and reports it, and a pattern that contains such a code point is `InvalidPattern`. Where no
  deny pattern is set it is an ordinary name that matches no pattern.

## Deletion, Moves, and Opt-Ins

- **Expecting `Block` to remove a link.** `Block` never touches a link: `Delete` of a link, a `Move` of a link or onto a
  link, and `DeleteTree` of a path that is itself a link are `LinkRefused`. **`DeleteTree` of a tree that holds a link,
  at any depth, is `LinkRefused` too, before anything is removed**, so a tool that cleans a tree through a `Block` scope
  and meets a link gets a refusal and a tree that is intact. Remove the link by other means or use a lower level.
- **Expecting a move to copy.** A move between mounted file systems is `MountCrossing` and never copies. The caller
  copies and deletes.
- **Moving or deleting a root.** A root, the file of a file root, or a folder that holds a root is never deleted,
  replaced, or moved by an operation of the scope, whatever the spelling.
- **Opting in casually.** `AllowHardLinks` lets a hard-linked name that an operation names directly (a read, a write,
  a deletion, a move, or the top name of a `DeleteTree`) be used, although it may name a file outside every root, and
  `AcceptReducedGuarantees` uses a root that FileScope cannot verify. A host should not accept reduced guarantees for
  untrusted content that relies on the guarantees that are lost. At `Follow` neither opt-in decides anything, and both
  are ignored.
- **Expecting `DeleteTree` to look for hard links.** A hard-linked file *inside* a tree that `DeleteTree` removes is
  removed as a name, without `AllowHardLinks`: removing a name changes nothing of the file's other names, and no check
  of every file of the tree could be complete. Only a hard-linked name at the top of the call is refused. A host that
  must not remove such names keeps them out of the trees it deletes.

## Tests

- **A test that skips quietly.** A test that needs a symbolic link or a hard link skips on a machine that cannot make
  one, and that is right locally. In CI the same test must fail instead, so the build sets `FILESCOPE_REQUIRE_LINKS=1`
  and a missing capability is a failure, not a skip (section 8).
