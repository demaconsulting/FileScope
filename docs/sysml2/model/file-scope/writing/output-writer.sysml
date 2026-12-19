package FileScope_OutputWriter {
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_PathWalker::PathWalker;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FsPath::FsPath;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import SoftwareItemMetadata::*;

    part def OutputWriter {
        doc /* Writes outputs by temporary file and one-step replace (whole, streamed through an AtomicWriteStream that it opens, publishes, and discards, or as a write-only replace-at-open stream that renames the new file over the destination when it is opened), creates new files exclusively, and deletes single entries (a file or link; an empty folder that is not a link, decided on the entry by the operating system; or a regular file only when the caller's predicate, reading it through a read-only stream over the opened handle, accepts it and it is unchanged and still at its name), and removes the stale temporary files of killed writes (only direct entries that are regular files of the stable .fs-<12 lowercase hex>.tmp pattern it generates and recognizes, old enough, decided on handles opened without following a link, and still at their names, skipping an entry the operating system refuses to open, read, or remove), all relative to the verified folder handle; a durable atomic write flushes its content before and its folder after the replacement, a durable replacement at open or exclusive creation flushes its folder after its change (the content is the caller's), and a relaxed scope flushes nothing. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Writing/OutputWriter.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/OutputWriterTests.cs");
            designFiles = ("docs/design/file-scope/writing/output-writer.md");
            verificationFiles = ("docs/verification/file-scope/writing/output-writer.md");
            requirementFiles = ("docs/reqstream/file-scope/writing/output-writer.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency OutputWriter to ParentWalker;
    dependency OutputWriter to PathWalker;
    dependency OutputWriter to FileSystemPrimitives;
    dependency OutputWriter to PathErrors;

    // The path of a cleanup candidate as reported.
    dependency OutputWriter to FsPath;

    // The Durability of the scope, which decides whether a write flushes its content and its folder.
    dependency OutputWriter to ScopeOptions;
}