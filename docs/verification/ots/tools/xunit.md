## xUnit Verification

This document provides the verification evidence for the xUnit OTS software item. Requirements
for this OTS item are defined in the xUnit OTS Software Requirements document.

### Required Functionality

xUnit v3 (xunit.v3 and xunit.runner.visualstudio) is the unit-testing framework used by the
project. It discovers and runs all test methods and writes TRX result files that feed into coverage
reporting and requirements traceability. Passing tests confirm the framework is functioning
correctly.

### Verification Approach

xUnit is verified by self-validation evidence from the CI pipeline. Each scenario names a specific
test method that xUnit must discover, execute, and record in a TRX result file. A passing pipeline
run for all scenarios constitutes evidence that both requirements are satisfied.

### Test Scenarios

The scenarios use lexical unit tests that run on every platform and target framework, so the evidence does not
depend on file-system capabilities.

#### PathSyntax_Parse_WindowsForms_ClassifiedInOrder

**Scenario**: xUnit discovers and runs this test; the test verifies that the PathSyntax unit classifies every Windows
path form.

**Expected**: xUnit executes the test, the test passes, and the result appears in the TRX output.

**Requirement coverage**: `FileScope-OTS-xUnit-Execute`, `FileScope-OTS-xUnit-Report`.

#### PathSyntax_Parse_PosixForms_LeadingSlashIsFullyQualified

**Scenario**: xUnit discovers and runs this test; the test verifies that the PathSyntax unit classifies POSIX path
forms.

**Expected**: xUnit executes the test, the test passes, and the result appears in the TRX output.

**Requirement coverage**: `FileScope-OTS-xUnit-Execute`, `FileScope-OTS-xUnit-Report`.

#### PathNormalizer_Normalize_DotAndDotDot_Collapsed

**Scenario**: xUnit discovers and runs this test; the test verifies that the PathNormalizer unit collapses '.' and '..'
segments.

**Expected**: xUnit executes the test, the test passes, and the result appears in the TRX output.

**Requirement coverage**: `FileScope-OTS-xUnit-Execute`, `FileScope-OTS-xUnit-Report`.

#### FsPath_Join_RootedSegment_ThrowsRooted

**Scenario**: xUnit discovers and runs this test; the test verifies that FsPath.Join refuses a rooted later segment.

**Expected**: xUnit executes the test, the test passes, and the result appears in the TRX output.

**Requirement coverage**: `FileScope-OTS-xUnit-Execute`, `FileScope-OTS-xUnit-Report`.

#### PortableName_IsValid_ReservedWithExtension_ReservedName

**Scenario**: xUnit discovers and runs this test; the test verifies that PortableName refuses a reserved device name
with an extension.

**Expected**: xUnit executes the test, the test passes, and the result appears in the TRX output.

**Requirement coverage**: `FileScope-OTS-xUnit-Execute`, `FileScope-OTS-xUnit-Report`.

#### PathErrors_Message_EveryFault_OneLineQuotedWithPeriod

**Scenario**: xUnit discovers and runs this test; the test verifies that every fault message is one line that quotes the
input.

**Expected**: xUnit executes the test, the test passes, and the result appears in the TRX output.

**Requirement coverage**: `FileScope-OTS-xUnit-Execute`, `FileScope-OTS-xUnit-Report`.

### Requirements Coverage

- **`FileScope-OTS-xUnit-Execute`**: PathSyntax_Parse_WindowsForms_ClassifiedInOrder,
  PathSyntax_Parse_PosixForms_LeadingSlashIsFullyQualified, PathNormalizer_Normalize_DotAndDotDot_Collapsed,
  FsPath_Join_RootedSegment_ThrowsRooted, PortableName_IsValid_ReservedWithExtension_ReservedName,
  PathErrors_Message_EveryFault_OneLineQuotedWithPeriod
- **`FileScope-OTS-xUnit-Report`**: PathSyntax_Parse_WindowsForms_ClassifiedInOrder,
  PathSyntax_Parse_PosixForms_LeadingSlashIsFullyQualified, PathNormalizer_Normalize_DotAndDotDot_Collapsed,
  FsPath_Join_RootedSegment_ThrowsRooted, PortableName_IsValid_ReservedWithExtension_ReservedName,
  PathErrors_Message_EveryFault_OneLineQuotedWithPeriod
