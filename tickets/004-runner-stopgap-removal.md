---
title: Stopgap removal and per-Stage configuration in the runner
classification: Independent
blocked_by: ["003-timeout-resolver"]
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Delete `StopgapExitConfiguration` and make every Stage's `ExitConfiguration` come from the resolver, so one home holds the timeout values. The dry-run print gains the resolved `timeout:` line so the plan shows each Stage's bound before any child runs.

## What to build

In `PlannedCommandRunner`, delete the `StopgapExitConfiguration` field and its doc comment; `ExitConfiguration` is set per Stage by the caller from the resolver, with no library or stopgap default left behind. In `BuildStageRunner`, derive the buffered-output configuration explicitly from the build default (600 seconds) through `ProcessExitConfiguration.WithMaxBufferedOutputBytes`. In the runner's shared print (used by both real and dry-run modes), add one line per record's Stage: `timeout: <n>s`, or `timeout: none` when the resolved policy is `None`. The `xz` child's `None` configuration in `BuildArchiver` is untouched.

## Size

- **Files** - 2 edited

## Recommended Workflow

### Step 1 - Delete the stopgap

Where: `src/ReleaseGenLib/PlannedCommandRunner.cs`

- Remove `StopgapExitConfiguration`, its doc comment, and the default assignment that references it.
- Make `ExitConfiguration` a settable per-Stage value with no implicit default.

Verify: a search for `StopgapExitConfiguration` across the repository returns nothing.

### Step 2 - Wire the resolver's output into each stage

Where: `src/ReleaseGenLib/BuildStageRunner.cs` and the stage runners behind the other Stages

- Set each Stage's `ExitConfiguration` from the resolver before running that Stage's records.

Verify: no call site assigns `ProcessExitConfiguration.Default` or a stopgap value.

### Step 3 - Derive the build stage's buffered configuration explicitly

Where: `src/ReleaseGenLib/BuildStageRunner.cs`

- Replace the stopgap-based derivation with one from the build default (600 seconds).

Verify: the derivation cites the build default, not a shared field.

### Step 4 - Add the resolved-timeout line to the shared print

Where: `src/ReleaseGenLib/PlannedCommandRunner.cs`

- Print `timeout: <n>s` (or `timeout: none`) per record's Stage in both real and dry-run modes, after the artifact lines.

Verify: a dry run's printed plan contains the `timeout:` line for each Stage.

## Context pointers

##### Files

- `src/ReleaseGenLib/PlannedCommandRunner.cs` - stopgap deletion, print, configuration
- `src/ReleaseGenLib/BuildStageRunner.cs` - explicit buffered derivation
- `src/ReleaseGenLib/BuildArchiver.cs` - the `xz` child, read only

##### ADRs

None in the repository.

##### Domain terms

Stage timeout, Timeout default, Stage, Dry run

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T007` - stopgap deletion and explicit derivation
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T004` - the dry-run print
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T005` - the build default the derivation cites

## Acceptance criteria

- [ ] `StopgapExitConfiguration` is deleted; no library default remains in the runner.
- [ ] `BuildStageRunner` derives its buffered-output configuration from the build default (600 seconds) explicitly.
- [ ] The `xz` child's `None` configuration is untouched.
- [ ] The dry run prints `timeout: <n>s` or `timeout: none` per Stage in its plan output.

## Dependencies

**Blocked by** - 003-timeout-resolver (the resolver this ticket wires in)
