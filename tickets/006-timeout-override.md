---
title: Timeout override on the command line
classification: Independent
blocked_by: ["003-timeout-resolver", "005-timeout-failure-reporting"]
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Let users change a Stage's bound for a single run without editing the Manifest. The chained run takes a repeatable per-Stage form; each stage command takes a single value that applies to the Stage it runs.

## What to build

Add a `CreateTimeout` factory to `CliOptions`, next to `CreateDryRun` and `CreateVerbose`, following the same per-command-instance pattern. The chained run command (`releasegen run`) registers the repeatable form `--timeout <stage>=<seconds>`; each individual stage command registers the single form `--timeout <seconds>`, which applies to the Stage that command runs. No per-Stage flags such as `--build-timeout` are added, and a stage command's `--timeout` cannot target a different Stage. Values are whole seconds, matching the Manifest. Help text for `releasegen package` may name the packaging Stage. Wire the values into the stage request models and call the resolver before each Stage runs.

## Size

- **Files** - 6 edited

## Recommended Workflow

### Step 1 - Add the factory

Where: `src/ReleaseGenCli/CliOptions.cs`

- Add `CreateTimeout` returning an option instance; keep the spelling and description shared so the flag cannot drift between commands, in the style of `CreateDryRun`.

Verify: the factory builds and its description names whole seconds.

### Step 2 - Register the repeatable form on the chained run

Where: `src/ReleaseGenCli/Commands/RunCommand.cs`

- Accept repeatable `--timeout <stage>=<seconds>` values.

Verify: `releasegen run --help` lists the repeatable form.

### Step 3 - Register the single form on each stage command

Where: `src/ReleaseGenCli/Commands/BuildCommand.cs`, `TestCommand.cs`, `PackageCommand.cs`, `PublishCommand.cs`

- Accept a single `--timeout <seconds>` applying to that command's Stage.
- The packaging Stage's help text may name the Stage packaging while the command stays `releasegen package`.

Verify: each stage command's help lists the single form.

### Step 4 - Wire values into the requests and the resolver

Where: the same five command files

- Parse the values (per-Stage on the chained run, single elsewhere) and pass them through the stage request models to the resolver before each Stage runs.

Verify: an override reaches the resolver and beats the Manifest and the default.

## Context pointers

##### Files

- `src/ReleaseGenCli/CliOptions.cs` - the factory
- `src/ReleaseGenCli/Commands/RunCommand.cs`, `BuildCommand.cs`, `TestCommand.cs`, `PackageCommand.cs`, `PublishCommand.cs` - registration and wiring

##### ADRs

None in the repository.

##### Domain terms

Timeout override, Stage timeout, Packaging stage, Stage, Manifest

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T003` - the two override forms and their constraints
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T009` - the command stays `releasegen package`
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T004` - the resolver call sites
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#D003` - the Timeout override term
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#D006` - the Packaging stage term

## Acceptance criteria

- [ ] `releasegen run` accepts repeatable `--timeout <stage>=<seconds>` overrides.
- [ ] Each individual stage command accepts a single `--timeout <seconds>` applying to its own Stage.
- [ ] No per-Stage flags such as `--build-timeout` exist.
- [ ] Values are whole seconds, matching the Manifest.
- [ ] Overrides reach the resolver and take precedence over the Manifest and the default.

## Dependencies

**Blocked by** - 003-timeout-resolver (the resolver receiving the overrides), 005-timeout-failure-reporting (shares `TestCommand.cs`, `PackageCommand.cs`, and `PublishCommand.cs` with this ticket)
