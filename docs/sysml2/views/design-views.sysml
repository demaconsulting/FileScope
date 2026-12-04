// Views rendered into docs/design/generated/ for the Design document.
// Per SysML2Tools syntax, 'expose' is only valid inside a named 'view' usage
// (not a 'view def' definition), and it - not 'render' - is what scopes the
// rendered diagram content.
package FileScopeDesignViews {
    private import StandardViewDefinitions::*;
    private import FileScope::*;

    view SoftwareStructureView : InterconnectionView {
        expose FileScope::FileScopeSystem;
    }

    view FileScopeView {
        expose FileScopeSystem;
    }

    view ToolchainView : InterconnectionView {
        expose OtsTools::Toolchain;
        filter not (@SysML::Documentation);
    }
}
