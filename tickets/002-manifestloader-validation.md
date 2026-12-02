---
title: ManifestLoader validation for Stage timeouts
classification: Independent
blocked_by: ["001-manifest-timeout-model"]
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Make the ManifestLoader enforce the 43200-second cap and warn on risky bounds without ever blocking the run. Validation turns the manifest's raw seconds into checked, advisory-or-fatal input for the resolver.

## What to build

After a successful parse, validate every declared Stage timeout (build, test, packaging, publish):

- Negative or above 43200: a `ManifestException` naming the section and the offending value.
- `0`: legal, emits a warning naming the section; the run proceeds with no bound on that Stage's children.
- `1` through `59`: warning naming the section.
- `3600` through `43200`: warning naming the section.
- All warnings are advisory and never block the run.

The existing test gate validation is untouched: a timed-out test Stage is a failed test Stage.

## Size

- **Files** - 2 edited (`ManifestLoader.cs`, possibly `Exceptions/ManifestException.cs` if the message shape needs it)

## Recommended Workflow

### Step 1 - Add the fatal validation rules

Where: `src/ReleaseGenLib/ManifestLoader.cs`

- For each section's `Timeout`, throw `ManifestException` naming the section when the value is negative or above 43200.

Verify: a manifest with `"timeout": 43201` fails validation naming the section.

### Step 2 - Add the advisory warnings

Where: `src/ReleaseGenLib/ManifestLoader.cs`

- Emit a warning naming the section for `0`, for values under 60, and for values at or above 3600.
- Keep warnings on the warning sink; they must not fail or block the load.

Verify: a manifest with `"timeout": 0` loads with a warning naming the section.

### Step 3 - Confirm the test gate path is untouched

Where: `src/ReleaseGenLib/ManifestLoader.cs`

- Read the existing test-section validation and confirm no change was needed or made.

Verify: the build succeeds and existing tests still pass (`dotnet test --project src/ReleaseGen.Tests/ReleaseGen.Tests.csproj`).

## Context pointers

##### Files

- `src/ReleaseGenLib/ManifestLoader.cs` - the validation home
- `src/ReleaseGenLib/Exceptions/ManifestException.cs` - the failure type
- `src/ReleaseGenLib/Models/ManifestTestSection.cs` - the test gate's section

##### ADRs

None in the repository.

##### Domain terms

Stage timeout, Stage, Test gate, Manifest

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T008` - cap, warnings, unknown-key rejection
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T010` - Target-level keys fail strict parse, so validation need not re-check them
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T006` - a timed-out test Stage counts as a failed test Stage

## Acceptance criteria

- [ ] A value above 43200 seconds fails validation naming the section.
- [ ] A value of `0` produces a warning naming the section and does not block the run.
- [ ] Values under 60 seconds and at or above 3600 seconds each produce a warning.
- [ ] Warnings never block the run.
- [ ] The test gate still treats a timed-out test Stage as a failed test Stage.

## Dependencies

**Blocked by** - 001-manifest-timeout-model (the properties this validation reads)
