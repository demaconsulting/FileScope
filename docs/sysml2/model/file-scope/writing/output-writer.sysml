package FileScope_OutputWriter {
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_PathWalker::PathWalker;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FsPath::FsPath;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import SoftwareItemMetadata::*;

    part def OutputWriter {
        doc /* Writes outputs by temporary file and one-step replace (whole, streamed through an AtomicWriteStream that it opens, publishes, and discards, or as a write-only replace-at-open stream that renames the new file over the destination when it is opened) at the folder and name that the ParentWalker reaches for a write (a link at the written name decided by the link mode: refused at Block, the target replaced at Within with the link kept, the name replaced at Follow; a hard-linked name refused unless hard links are allowed and then only its name replaced; never written in place), creates new files exclusively (never following anything: any existing entry, a link of any kind or a hard-linked file included, is Exists, and only after the walk was clean), and deletes single entries (a file or link, decided from the name's metadata without following it before it is removed, in the order of decision C14, rule G7: a missing name and a folder first, then a link refused at Block and a hard-linked name refused unless hard links are allowed, then the roots by identity (decision C16: the file of a file root is Denied and a root is NotRegularFile, a refusal made before anything is removed or any predicate runs), and the name verified to still hold the entry decided on when it is removed, Changed otherwise; an empty folder that is not a link, decided on the entry by the operating system; or a regular file only when the caller's predicate, reading it through a read-only stream over the opened handle, accepts it and it is unchanged and still at its name, after the same name rules and the roots rule), refuses by identity the replacement of the file of a file root by a write (decision C16, after the rules of the name's entry), creates a folder and its missing parents relative to the verified handle of the parent (a folder that is there or a root spelled directly is a success that creates nothing, a link at the name decided by the link mode as for a write, nothing ever created through a link, decision C15), moves a file, a folder, or a link as a name (never followed, never copied: both folders held and the final names decided from their metadata before anything is created (the name rules of both ends before a missing source, the one exception of rule G7), an existing destination Exists unless the caller asks and it is a file or a link name, which is then replaced as a name in one step, a folder never replaces and is never replaced, a root or a folder holding a root refused by identity, another mounted file system refused with nothing copied, a free destination taken by an exclusive rename so that a name created in between is Exists and the move fails closed where the file system has no exclusive rename, the missing destination folders created only once every decision is made, both folders flushed when durable, and the destination confirmed to hold the decided entry where the system renames by name, both ends verified to still be the entries decided on immediately before the rename, decision C15), and removes the stale temporary files of killed writes (only direct entries that are regular files of the stable .fs-<12 lowercase hex>.tmp pattern it generates and recognizes, old enough, decided on handles opened without following a link, and still at their names, skipping an entry the operating system refuses to open, read, or remove), all relative to the verified folder handle; a durable atomic write flushes its content before and its folder after the replacement, a durable replacement at open or exclusive creation flushes its folder after its change (the content is the caller's), and a relaxed scope flushes nothing; every change of a name that the deny patterns match is refused with Denied before any effect (the final name is decided by the ParentWalker whether or not it exists, the folder to be created is decided again on the real path of the held folder immediately before it is created, both ends of a move and the subtree of a moved folder are decided before anything is created or renamed, and a stale temporary file that a pattern matches is skipped), decision C17. */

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
    dependency OutputWriter to AccessEvaluator;
    dependency OutputWriter to FileSystemPrimitives;
    dependency OutputWriter to PathErrors;

    // The path of a cleanup candidate as reported.
    dependency OutputWriter to FsPath;

    // The Durability of the scope, which decides whether a write flushes its content and its folder.
    dependency OutputWriter to ScopeOptions;
}