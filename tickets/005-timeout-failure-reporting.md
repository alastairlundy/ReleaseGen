---
title: Timeout failure reporting at stage boundaries
classification: Independent
blocked_by: ["004-runner-stopgap-removal"]
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Make a fired timeout read as a timeout, never as a cancellation. Each stage boundary catches `CliInvokeTimeoutException` before `OperationCanceledException`, names the Stage, the child process, and the bound that fired, and fails through the Stage's existing nonzero-exit path.

## What to build

At each stage boundary (`BuildStageRunner` for the build Stage, `TestCommand` for the test Stage, `PackageCommand` and `PackageKindRunner` for the packaging Stage, `PublishCommand.PushAsync` for the publish Stage), catch `CliInvokeTimeoutException` ahead of any cancellation handling. The failure message names the Stage, the child process, and the bound that fired, then fails through the Stage's existing nonzero-exit path; no new exit code is added. A user cancellation keeps its existing path and never reads as a timeout. The publish Stage's configured bound applies to each individual push child; the packaging Stage's bound applies to each Target's pack child.

## Size

- **Files** - 5 edited

## Recommended Workflow

### Step 1 - Add the catch ordering at each boundary

Where: `src/ReleaseGenLib/BuildStageRunner.cs`, `src/ReleaseGenCli/Commands/TestCommand.cs`, `PackageCommand.cs`, `PackageKindRunner.cs`, `PublishCommand.cs`

- Catch `CliInvokeTimeoutException` before any `OperationCanceledException` handling in each boundary.

Verify: each boundary's catch order places the timeout type first.

### Step 2 - Craft the failure message

Where: the same five files

- The message names the Stage, the child process, and the bound that fired, then routes through the Stage's existing failure path (nonzero exit, error line). No new exit code.

Verify: the message text contains all three facts; the failure path is the Stage's existing one.

### Step 3 - Apply the per-child bounds

Where: `PublishCommand.cs`, `PackageKindRunner.cs`

- The publish Stage applies its configured bound to each push child individually.
- The packaging Stage applies its bound to each Target's pack child.

Verify: both loops pass the per-child configuration to each child's invocation.

### Step 4 - Confirm cancellations still read as cancellations

Where: the same five files

- Trace a user cancellation through each boundary and confirm it never lands in the timeout catch.

Verify: the catch for `OperationCanceledException` remains after (or beside) the timeout catch, unreachable by a timer-driven exception.

## Context pointers

##### Files

- `src/ReleaseGenLib/BuildStageRunner.cs` - build Stage boundary
- `src/ReleaseGenCli/Commands/TestCommand.cs`, `PackageCommand.cs`, `PackageKindRunner.cs`, `PublishCommand.cs` - the other boundaries

##### ADRs

None in the repository.

##### Domain terms

Stage, Stage timeout, Packaging stage, Test gate

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T006` - catch order, message naming, existing failure path
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#D001` - a timeout never reads as a cancellation; per-child publish bound
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T008` - the packaging Stage's per-pack-child bound

## Acceptance criteria

- [ ] `CliInvokeTimeoutException` is caught before `OperationCanceledException` at every Stage boundary.
- [ ] The failure message names the Stage, the child process, and the bound that fired.
- [ ] The failure exits through the existing nonzero-exit path; no new exit code exists.
- [ ] A user cancellation never reads as a timeout.
- [ ] The publish bound applies to each push child; the packaging bound applies to each Target's pack child.

## Dependencies

**Blocked by** - 004-runner-stopgap-removal (the per-Stage configuration this ticket's boundaries consume)
