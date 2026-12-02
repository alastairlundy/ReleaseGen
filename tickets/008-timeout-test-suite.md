---
title: Test suite for the timeout fix
classification: Independent
blocked_by: ["002-manifestloader-validation", "004-runner-stopgap-removal", "005-timeout-failure-reporting", "006-timeout-override"]
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Prove the timeout fix with deterministic tests plus one real-timing test in the default suite, with a stated margin instead of hidden flakiness. This ticket is the macro-verification of the whole set.

## What to build

In `ReleaseGen.Tests`:

- Precedence unit tests for the resolver: argument over Manifest over default; an explicit `0` resolves to the `None` policy; a missing Manifest key falls to the default.
- `ManifestLoader` validation tests: cap rejection, the three warning classes, and rejection of a Target-level `timeout` key through strict parsing.
- Extend `RecordingProcessInvoker` to throw `CliInvokeTimeoutException`; assert the boundary catch fires before cancellation handling and the failure names the Stage, the child, and the bound.
- Dry-run print assertions: the `timeout:` line per Stage in both modes.
- One real-timing test through `TestWorkspace.InDirectoryAsync`: a Stage child is killed at its configured bound; the assertion allows the bound plus a grace period, 3 seconds for a bound at or under 30 seconds and 5 seconds for a bound above 30 seconds. The grace period is assertion margin, not an extension of the child's bound. Timing tests run with the rest of the suite, not excluded.

## Size

- **Files** - approximately 5 (1 edited, 4 new test files)

## Recommended Workflow

### Step 1 - Extend the recording invoker

Where: `src/ReleaseGen.Tests/RecordingProcessInvoker.cs`

- Add a mode that throws `CliInvokeTimeoutException`, so the boundary catch is testable without real timing.

Verify: the invoker builds and existing recordings still work.

### Step 2 - Write the resolver precedence tests

Where: a new resolver test file under `src/ReleaseGen.Tests/`

- Cover the three branches and the explicit-`0` case.

Verify: the tests fail against a wrong precedence implementation.

### Step 3 - Write the validation tests

Where: a new validation test file under `src/ReleaseGen.Tests/`

- Cover cap rejection, the three warning classes, and Target-level rejection.

Verify: each rule from the manifest loader has an assertion.

### Step 4 - Write the boundary catch and dry-run print tests

Where: a new stage-boundary test file under `src/ReleaseGen.Tests/`

- Assert the timeout catch fires before cancellation handling, names Stage, child, and bound, and exits through the existing failure path.
- Assert the `timeout:` line prints in both modes.

Verify: breaking the catch order fails the test.

### Step 5 - Write the real-timing test

Where: a new timing test file under `src/ReleaseGen.Tests/`

- Route the command-level test through `TestWorkspace.InDirectoryAsync`; assert the kill within bound plus grace (3 seconds for a bound at or under 30 seconds, 5 seconds above).

Verify: the test runs with the rest of the suite and passes.

### Step 6 - Run the suite in CI order

Where: the repository root

- `dotnet build src/ReleaseGen.slnx`, then `dotnet test --project src/ReleaseGen.Tests/ReleaseGen.Tests.csproj`.

Verify: the full suite passes.

## Context pointers

##### Files

- `src/ReleaseGen.Tests/RecordingProcessInvoker.cs` - extend for the timeout throw
- `src/ReleaseGen.Tests/` - new test files per area
- `src/ReleaseGen.Tests/TestWorkspace.cs` - the in-directory helper command-level tests must use

##### ADRs

None in the repository.

##### Domain terms

Stage timeout, Stage, Test gate, Dry run

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T011` - the testing strategy and grace periods
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T006` - what the boundary-catch test asserts
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T004` - the dry-run print assertions
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T008` - the validation assertions

## Acceptance criteria

- [ ] Precedence tests pass, including the explicit-`0` to `None` case.
- [ ] Validation tests cover the cap and all three warning classes.
- [ ] The boundary-catch test proves the catch fires before cancellation handling and names the Stage, the child, and the bound.
- [ ] The dry-run print is asserted in both modes.
- [ ] The real-timing test asserts the kill within the bound plus its grace period, 3 seconds for a bound at or under 30 seconds and 5 seconds above.
- [ ] The timing test runs with the rest of the suite, routed through `TestWorkspace.InDirectoryAsync`.

## Dependencies

**Blocked by** - 002-manifestloader-validation, 004-runner-stopgap-removal, 005-timeout-failure-reporting, 006-timeout-override (the behaviors under test)
