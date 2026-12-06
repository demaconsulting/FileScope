// Interface (port) definitions of the FileScope systems. This file is a small cohesive namespace of
// port definitions shared by the system, subsystem, and unit files; it is not a software item.
package FileScope_Interfaces {
    doc /* Port definitions for the public and internal interfaces of FileScope and FileScope.Testing. */

    port def PathApi {
        doc /* Public static path operations: FsPath, PathIdentity, PortableName, ConfigLocator, VariableExpander. */
    }

    port def ScopeApi {
        doc /* Public scope operations: Scope, ScopeOptions, LinkMode, and FileAccessCommandLine. */
    }

    port def GlobApi {
        doc /* Public pattern operations: GlobPattern, PatternList, GlobOptions, and, through Scope.Glob, GlobResult, GlobMatch, PathDiagnostic, and PathDiagnosticKind. */
    }

    port def OutputApi {
        doc /* Public writing operations reached through Scope, plus ScratchDirectory. */
    }

    port def PrimitivesApi {
        doc /* Internal handle-based operating-system interface; substitutable in tests to inject races. */
    }

    port def TestingApi {
        doc /* Public helpers of the FileScope.Testing package. */
    }
}
