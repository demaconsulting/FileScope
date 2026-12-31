package FileScope_DenyRules {
    private import FileScope_RootSet::RootSet;
    private import FileScope_GlobPattern::GlobPattern;
    private import FileScope_PatternSplitter::PatternSplitter;
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def DenyRules {
        doc /* The deny patterns of a scope, compiled once when the scope is created (case ignored on every platform, brace alternatives expanded, dot entries matched like any other, a pattern that could never match below a root, or that cannot parse, refused before it could silently deny nothing), and the rules that apply them: a path is denied when its key, the segments below the deepest root that grants the access in Unicode normalization form C, or any prefix of it matches a pattern, so a pattern that matches a folder withholds everything inside it, and the root itself is never denied; matches the segments of a real path read from an open handle, or the exact name an operation will use, and never path text (decision C17); recognizes the names shaped like short (8.3) aliases whatever the operating system; and scans the subtree of a folder, bounded in depth and in entries and failing closed, for denied entries as they are now and as they will be after a move (the anchor shift), checking a link by its own name and never entering it or a folder on another mount. A deny pattern can only refuse, never allow. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/DenyRules.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/DenyRulesTests.cs");
            designFiles = ("docs/design/file-scope/policy/deny-rules.md");
            verificationFiles = ("docs/verification/file-scope/policy/deny-rules.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/deny-rules.yaml");
        }
    }

    // The key of a real path is its segments below a held root.
    dependency DenyRules to RootSet;
    // The pattern language: the patterns are split and compiled into matchers that match the segments of a key.
    dependency DenyRules to GlobPattern;
    dependency DenyRules to PatternSplitter;
    // Parsing a real path into segments, collapsing them, and the short-name shape.
    dependency DenyRules to PathSyntax;
    dependency DenyRules to PathNormalizer;
    // The refusals (Denied and InvalidPattern) and their hints.
    dependency DenyRules to PathErrors;
    // The subtree scan opens folders without following links and lists them through the primitives.
    dependency DenyRules to FileSystemPrimitives;
}
