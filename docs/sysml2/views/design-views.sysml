// Views rendered into docs/design/generated/ for the Design document.
// Per SysML2Tools syntax, 'expose' is only valid inside a named 'view' usage
// (not a 'view def' definition), and it - not 'render' - is what scopes the
// rendered diagram content.
package FileScopeDesignViews {
    private import StandardViewDefinitions::*;
    private import FileScope::*;
    private import FileScopeTesting::*;

    view SoftwareStructureView : InterconnectionView {
        doc /* Both systems with their direct subsystems and units. */
        expose FileScope::FileScopeSystem;
        expose FileScopeTesting::FileScopeTestingSystem;
        filter not (@SysML::Documentation);
    }

    view FileScopeView {
        expose FileScopeSystem;
    }

    view FileScopeTestingView {
        expose FileScopeTestingSystem;
    }

    view PathsView {
        expose PathsSubsystem;
    }

    view PolicyView {
        expose PolicySubsystem;
    }

    view PrimitivesView {
        expose PrimitivesSubsystem;
    }

    view GlobView {
        expose GlobSubsystem;
    }

    view TraversalView {
        expose TraversalSubsystem;
    }

    view WritingView {
        expose WritingSubsystem;
    }

    view PolicyDecisionView : GeneralView {
        doc /* The access decision and the race-safe operations it relies on. PathErrors, used by most units, is omitted. */
        expose FileScope_AccessEvaluator::AccessEvaluator;
        expose FileScope_RootSet::RootSet;
        expose FileScope_PathWalker::PathWalker;
        expose FileScope_ScopeOptions::ScopeOptions;
        expose FileScope_PatternList::PatternList;
        expose FileScope_TreeWalker::TreeWalker;
        expose FileScope_ParentWalker::ParentWalker;
        expose FileScope_InPlaceRewriter::InPlaceRewriter;
        expose FileScope_FileSystemPrimitives::FileSystemPrimitives;
        filter not (@SysML::Documentation);
    }

    view ToolchainView : InterconnectionView {        expose OtsTools::Toolchain;
        filter not (@SysML::Documentation);
    }
}