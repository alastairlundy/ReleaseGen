---
title: Stage timeout resolver and stage request threading
classification: Independent
blocked_by: ["001-manifest-timeout-model"]
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Create the one resolver in ReleaseGenLib that every stage command and the chained run call, applying argument over Manifest over the default (specified in code) and returning the effective `ProcessExitConfiguration` per Stage. One precedence implementation replaces five copies of the same rule.

## What to build

A per-Stage timeout resolver. Inputs per Stage: the Manifest's nullable seconds value, the command-line override (per-Stage on the chained run, whole-command on a stage command), and the Stage's default constant. Output: the effective `ProcessExitConfiguration`, built with `ProcessTimeoutPolicy.FromTimeSpan(TimeSpan.FromSeconds(n))` for a bound, and `ProcessTimeoutPolicy.None` only when the user's Manifest or argument explicitly set `0`. `None` is never a fallback. Default constants: build 600 seconds, test 600 seconds, packaging 300 seconds, publish 300 seconds. The resolver's raw inputs thread through the stage request models so the stage runners receive the resolved configuration.

## Size

- **Files** - approximately 5 (1 new resolver, plus `BuildStageRequest.cs` and the test, packaging, and publish stage request models edited)

## Recommended Workflow

### Step 1 - Create the resolver with the default constants

Where: `src/ReleaseGenLib/StageTimeoutResolver.cs`

- Create the resolver class with per-Stage default constants: build 600, test 600, packaging 300, publish 300.
- Each default is bounded; no default resolves to `ProcessTimeoutPolicy.None`.

Verify: the project builds.

### Step 2 - Implement the precedence rule

Where: `src/ReleaseGenLib/StageTimeoutResolver.cs`

- Apply argument over Manifest over default.
- An explicit `0` from Manifest or argument resolves to the `None` policy.
- A missing Manifest value and no argument fall to the default.

Verify: hand-check the three branches against the acceptance criteria.

### Step 3 - Thread the inputs through the stage request models

Where: `src/ReleaseGenLib/Models/BuildStageRequest.cs` and the test, packaging, and publish stage request models

- Add the resolver's raw inputs (per-Stage Manifest value, command-line override) to each request model so the runner receives the resolved configuration.

Verify: the project builds and every request model carries the inputs.

### Step 4 - Confirm the resolver is the only precedence implementation

Where: the whole `src/ReleaseGenLib` tree

- Search for any other timeout precedence logic; none should exist outside the resolver.

Verify: a search for `ProcessTimeoutPolicy` outside the resolver and the runner returns no precedence logic.

## Context pointers

##### Files

- `src/ReleaseGenLib/StageTimeoutResolver.cs` - new, the single precedence home
- `src/ReleaseGenLib/Models/BuildStageRequest.cs` - request threading
- `src/ReleaseGenLib/Models/` - the other stage request models

##### ADRs

None in the repository.

##### Domain terms

Stage timeout, Timeout override, Timeout default, Stage, Manifest

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T004` - one resolver, precedence, request threading
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T005` - the four default constants
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#D001` - precedence order and per-child bounds
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#D002` - Stage timeout semantics
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#D004` - Timeout default semantics

## Acceptance criteria

- [ ] Precedence is argument over Manifest over the default (specified in code).
- [ ] An explicit `0` resolves to the `None` policy; nothing resolves to `None` implicitly.
- [ ] The defaults are build 600 seconds, test 600 seconds, packaging 300 seconds, publish 300 seconds.
- [ ] The resolver is the only precedence implementation in the library.

## Dependencies

**Blocked by** - 001-manifest-timeout-model (the manifest properties the resolver reads)
