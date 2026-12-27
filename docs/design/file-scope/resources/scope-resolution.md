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
resolved logical location as written, whose `Identity` is `ScopedFile.FinalPath` (the real path of the opened handle),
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
4. A rooted reference ignores the referrer (`TryLocateRooted`): it is resolved with `Scope.Resolve`, expressed relative
   to the base folder with `Path.GetRelativePath`, and parsed as a location. A path on another volume than the base
   folder has no location relative to it and is `Unsupported`; a `PathException` of the resolution is returned as a
   refusal. The scope's roots decide whether the rooted reference is allowed at all. A scope whose root is a single file
   (a file root) therefore resolves only the one reference that names that file; every other reference is
   `OutsideRoots`.
5. Hand the scope path to `Scope.TryOpenRead`. A refusal (including `NotFound` and `NotRegularFile` for a folder) is
   the decision. An allowed read becomes the `Resource` described above.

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
