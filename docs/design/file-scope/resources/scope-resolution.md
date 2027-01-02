### ScopeResolution

#### Purpose

`ScopeResolution` (internal static class, `src/DemaConsulting.FileScope/Resources/ScopeResolution.cs`) resolves a
reference against a `Scope`: it classifies the reference, maps it to the path the scope understands, and opens it
through the scope's own handle-based read. `Scope.TryOpen` (Policy, `Scope : IResourceResolver`) is a one-line call to
`ScopeResolution.TryOpen`. It holds no state and no policy of its own, so the resolver is exactly as safe as
`Scope.TryOpenRead`: every decision about roots, links, hard links, mounts, and network or unknown file systems is the
scope's, made on the opened handle.

#### Data Model

N/A - the unit is a stateless static class; it holds no fields. Its result is a `Resource` whose `Location` is the
resolved logical location as written (relative to the base folder, or anchored at its drive for a file on another
volume than the base folder), whose `Identity` is `ScopedFile.FinalPath` (the real path of the opened handle),
whose length and reduced-guarantee marker are the scope's, and whose owner is the `ScopedFile`, so disposing the
resource releases the file.

#### Key Methods

**`TryOpen(scope, reference, referrer, out resource, out decision)`**:

1. Classify the reference with `ReferenceSyntax`; a refusal ends here, before any file-system access.
2. On Windows, refuse text that contains `<`, `>`, `"`, `|`, `?`, or `*` with `InvalidName`: Windows cannot name such a
   file, and the operating system would report the attempt as an I/O error rather than a decision. On other platforms
   such a name is an ordinary name, so the same reference is a miss.
3. A relative reference is resolved lexically against the folder of `referrer` (`ContentLocation.TryResolve`) and the
   scope path is the location (`.` for the root), which the scope reads relative to its base folder as it does a
   relative path of `TryOpenRead`; a referrer `docs/doc.md` means `BaseDirectory/docs/doc.md` whether or not that file
   exists, and the process working directory is never read. A reference that leaves the base folder with `..` is allowed
   in the follow mode and refused with `OutsideRoots` in the within and block modes by the scope.
4. A rooted reference ignores the referrer (`TryLocateRooted`): it is resolved with `Scope.Resolve` and expressed
   relative to the base folder with `Path.GetRelativePath`, which is its location; a `PathException` of the resolution
   is returned as a refusal. When the file is on another volume than the base folder (on Windows, another drive),
   `GetRelativePath` has no relative form and returns the absolute path, and the location is then **anchored**: the
   resolved path itself, with `/` separators and its drive, made by `ContentLocation.TryAnchor` (see *ContentLocation*).
   Nothing is decided here: the scope's roots decide whether the rooted reference is allowed at all, by identity, so a
   file on another volume gets exactly the decision of the same path of `TryOpenRead`. Only a resolved path that is not
   a drive path (not expected of a resolved path on Windows) keeps the old refusal, `Unsupported`. An anchored
   referrer needs no case here: a relative reference resolves against its folder (`ContentLocation.TryResolve`), the
   result is a drive path, and step 3's hand-over to the scope reads it as a rooted path.
5. Hand the scope path to `Scope.TryOpenRead`. A refusal (including `NotFound` and `NotRegularFile` for a folder) is
   the decision. An allowed read becomes the `Resource` described above.

#### Decision Record: a File on Another Volume

**0.2.1 (issue 47), intended then.** The resolver returned a `Resource.Location` relative to the base folder only, so a
rooted reference on another volume than the base folder, which has no such form, was refused with `Unsupported` in every
link mode, before the roots or the links were looked at (`Scope.TryOpen` said so in its documentation). The reason was
the location, not a security rule: a location was a relative logical path and nothing else, and the resolver had no
other thing to return.

**0.4.1 (issue 71), amended.** The refusal was wrong for the one job of the library, safe file access. It made a
consumer whose working folder is on another drive than its document (the usual case on a Windows build agent, where the
checkout is on `D:` and the temporary folder on `C:`) lose every include and picture, while `Scope.TryOpenRead` read the
same paths, and a refusal that names no roots says nothing about safety. The decision is now:

- **Access.** The resolver makes no decision of its own: `TryOpen` and `TryOpenRead` give the same decision for the same
  path on every volume, at every level. A file on another volume is allowed in the follow mode and in the contained
  modes only under a root, by identity (never by comparing path text), with the faults of any other path
  (`OutsideRoots`, `LinkRefused`, `HardLinkRefused`, `MountCrossing`), and never with `Unsupported`.
- **Location.** A file on another volume gets an anchored location (the resolved path as written, `/` separators, with
  its drive) instead of a path relative to the base folder. The alternatives were rejected: the root or an empty
  location is the same for every such file, so a consumer that keys a cache by location, or resolves `../x.png` from it,
  reads the base folder's files, and the callers that turn a location into a full path
  (`Path.GetFullPath(location, base)`) throw; the file name alone has the same faults; and a new public member (a
  separate absolute path on `Resource`) would change the public API in a patch release, when the existing members
  suffice. The real path stays in `Resource.Identity`.
- **What stayed.** The location is still the path as the caller wrote it, never a link target; `ContentLocation.Parse`
  and `TryParse` still refuse a rooted path, so text in a document can never name an anchored location, and no public
  signature changed.
- **Not a Windows-only rule of access.** On Linux and macOS every path has a location relative to the base folder (a
  mount is a folder), so nothing is anchored there and nothing changed there; the tests for a second mount guard that
  the two entry points keep agreeing.

**Where the entry points differ on purpose.** `TryOpen` classifies the text of a *reference*, so it refuses the forms
that are never a reference to a local file (a device path such as `\\?\C:\x`, a network path, a URL, a stream selector)
that `TryOpenRead` takes as host paths; this is the classifier's job and the same on every volume, and it is the only
difference. The security-matrix rows that name a path in the extended-length form are therefore run through the two
host-path entry points only.

#### Error Handling

References and decisions as above: no refusal throws. A null reference throws `ArgumentNullException` and a disposed
scope throws `ObjectDisposedException`; both are raised by `Scope.TryOpen` before this unit is called, so a disposed
scope fails the same way for a reference it would otherwise refuse. Operating-system errors that are not decisions
(`IOException`, `UnauthorizedAccessException` from the operating system) propagate from `Scope.TryOpenRead`, as they do
for a path.

#### Dependencies

- **ReferenceSyntax** and **ContentLocation** - classification and resolution.
- **Resource** - the result.
- **Scope** (Policy) - `TryOpenRead`, `Resolve`, `BaseDirectory`, and `ScopedFile`; the scope makes every decision.
- **PathErrors** - faults and decisions.

#### Callers

`Scope.TryOpen` (the Policy subsystem), and through it every consumer of a scope as an `IResourceResolver` and every
decorator of *ResourceResolvers* that wraps one.
