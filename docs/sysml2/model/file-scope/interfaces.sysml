// Interface (port) definitions of the FileScope systems. This file is a small cohesive namespace of
// port definitions shared by the system, subsystem, and unit files; it is not a software item.
package FileScope_Interfaces {
    doc /* Port definitions for the public and internal interfaces of FileScope. */

    port def PathApi {
        doc /* Public static path operations: FsPath, PathIdentity, PortableName, ConfigLocator, VariableExpander. */
    }

    port def ScopeApi {
        doc /* Public scope operations: Scope (including the resolver form TryOpen of IResourceResolver, the replace-at-open stream CreateOrReplace, the non-throwing existence checks TryExists, TryFileExists, and TryFolderExists, the folder creation CreateFolder and TryCreateFolder, the move and rename Move and TryMove, the safe deletions DeleteEmptyFolder and DeleteIf, and the stale-temporary cleanup DeleteStaleTemporaries with their Try forms, and the static IsTemporaryName), ScopeOptions (with the Durability of atomic writes), LinkMode, Durability, and FileAccessCommandLine. */
    }

    port def GlobApi {
        doc /* Public pattern operations: GlobPattern, PatternList, GlobOptions, and, through Scope.Glob, GlobResult, GlobMatch, PathDiagnostic, and PathDiagnosticKind. */
    }

    port def OutputApi {
        doc /* Public writing operations reached through Scope (whole, streamed, and replace-at-open writes, exclusive creation, folder creation, move and rename of a file, a folder, or a link as a name, and deletion of a file, an empty folder, or an inspected file), plus ScratchDirectory with its write and folder helpers, native-name resolution, and link fixtures (LinkKind, TryCreateLink, CanCreateLink, IsLinkRequired, RequireLink, LinkUnavailableException). */
    }

    port def PrimitivesApi {
        doc /* Internal handle-based operating-system interface; substitutable in tests to inject races. */
    }

    port def ResourcesApi {
        doc /* Public resource-resolution operations: IResourceResolver (implemented by Scope, MemoryResources, and a host's own resolvers), ContentLocation, Resource, MemoryResources, the decorators and conveniences of ResourceResolverExtensions (Overlay, WithLimits, Filter, WithSearchFolders, WithCancellation, Recording, TryReadAllBytes, Open), RecordingResources, ResourceLimits, ResourceInfo, and ResourceAccess. */
    }
}
