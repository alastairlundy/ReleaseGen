# Implementation Blueprint: ReleaseGen stage timeout policy

## Scope Binding

- Linked Spec: GitHub issue `alastairlundy/ReleaseGen#16` ("[BUG] Every Stage process runs under CliInvoke's 2-minute timeout") together with the session goal recorded as D001 in the Decision Ledger. No separate spec file exists.
- Decision Ledger: `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md`
- This blueprint is a context pointer valid ONLY for the linked spec and must not be applied to other specifications without explicit authorization.

> Citations to `Dxxx`/`Txxx` records appear only in this blueprint and in the Decision Ledger. Do not write them into source code, code comments, docstrings, commit messages, PR descriptions, README files, or any other repository file. When code or docs need the rationale inline, name the decision's topic instead of its ID.

Foundation: C# 14, net10.0 and net11.0, CliInvoke 3.2.0 as shipped, the existing three-project layout, System.CommandLine per-command option instances. No dependency changes for this fix.

## `src/ReleaseGenLib/Models/Manifest.cs`

Add a `Packaging` property, `[JsonPropertyName("packaging")]`, of a new `ManifestPackagingSection`, defaulting to `new()`, alongside the existing `build`, `test`, and `publish` sections. Update the class doc comment's stage list. [`DECISIONS-releasegen-stage-timeout-policy.md#T008`, `DECISIONS-releasegen-stage-timeout-policy.md#T009`]

## `src/ReleaseGenLib/Models/ManifestPackagingSection.cs` (new)

The root packaging section. Carries one property, `Timeout` (`timeout`), a nullable int naming whole seconds. Tri-state: absent means the Manifest does not override; `0` means no bound and produces a warning; `1` through `43200` is a bound in seconds. [`DECISIONS-releasegen-stage-timeout-policy.md#T008`, `DECISIONS-releasegen-stage-timeout-policy.md#T010`]

## `src/ReleaseGenLib/Models/ManifestBuildSection.cs`, `ManifestTestSection.cs`, `ManifestPublishSection.cs`

Each gains the same `Timeout` (`timeout`, nullable int, whole seconds, tri-state) property with the same semantics as the packaging section. Package-level settings stay on `ManifestTarget`; a target carries no `timeout` key. [`DECISIONS-releasegen-stage-timeout-policy.md#T008`, `DECISIONS-releasegen-stage-timeout-policy.md#T010`]

## `src/ReleaseGenLib/Contexts/ManifestJsonContext.cs`

Register `ManifestPackagingSection` and the new `Timeout` properties so the source-generated context reaches them. Strict `UnmappedMemberHandling.Disallow` stays unchanged: a target-level `timeout` key therefore fails parse because `ManifestTarget` carries no such property. [`DECISIONS-releasegen-stage-timeout-policy.md#T008`, `DECISIONS-releasegen-stage-timeout-policy.md#T010`]

## `src/ReleaseGenLib/ManifestLoader.cs`

After a successful parse, validate every declared Stage timeout (build, test, packaging, publish):

- Negative or above 43200: a `ManifestException` naming the section and the offending value.
- `0`: legal, emits a warning naming the section; the run proceeds with no bound on that Stage's children.
- `1` through `59`: warning naming the section.
- `3600` through `43200`: warning naming the section.
- All warnings are advisory and never block the run.

The existing test-gate validation is untouched: a timed-out test Stage is a failed test Stage. [`DECISIONS-releasegen-stage-timeout-policy.md#T008`, `DECISIONS-releasegen-stage-timeout-policy.md#T006`]

## `src/ReleaseGenLib/StageTimeoutResolver.cs` (new)

One resolver for every stage command and the chained run. Inputs per Stage: the Manifest's nullable seconds value, the command-line override (per-Stage on the chained run, whole-command on a stage command), and the Stage's default constant. Precedence: argument, then Manifest, then the default (specified in code). Output: the effective `ProcessExitConfiguration` for the Stage, `ProcessTimeoutPolicy.FromTimeSpan(TimeSpan.FromSeconds(n))` for a bound, and `ProcessTimeoutPolicy.None` only when the user's Manifest or argument explicitly set `0`. Never `None` as a fallback. Default constants: build 600 seconds, test 600 seconds, packaging 300 seconds, publish 300 seconds. [`DECISIONS-releasegen-stage-timeout-policy.md#T004`, `DECISIONS-releasegen-stage-timeout-policy.md#T005`, `DECISIONS-releasegen-stage-timeout-policy.md#D001`]

## `src/ReleaseGenLib/PlannedCommandRunner.cs`

Delete `StopgapExitConfiguration` and its doc comment. `ExitConfiguration` is set per Stage by the caller from the resolver; the runner no longer defaults to any library or stopgap configuration. The shared print (both modes) adds one line per record's Stage, `timeout: <n>s`, or `timeout: none` when the resolved policy is `None`. [`DECISIONS-releasegen-stage-timeout-policy.md#T007`, `DECISIONS-releasegen-stage-timeout-policy.md#T004`]

## `src/ReleaseGenLib/BuildStageRunner.cs`

Derive the buffered-output configuration explicitly from the build default (600 seconds) through `ProcessExitConfiguration.WithMaxBufferedOutputBytes`; no derivation from a stopgap field or `ProcessExitConfiguration.Default`. [`DECISIONS-releasegen-stage-timeout-policy.md#T007`]

## Stage boundary catch (`BuildStageRunner`, `TestCommand`, `PackageCommand`/`PackageKindRunner`, `PublishCommand.PushAsync`)

At each stage boundary, catch `CliInvokeTimeoutException` before `OperationCanceledException`. The failure message names the Stage, the child process, and the bound that fired, then fails through the Stage's existing nonzero-exit path; no new exit code. A user cancellation keeps its existing path and never reads as a timeout. The publish Stage's configured bound applies to each individual push child; the packaging Stage's bound applies to each target's pack child. [`DECISIONS-releasegen-stage-timeout-policy.md#T006`, `DECISIONS-releasegen-stage-timeout-policy.md#D001`, `DECISIONS-releasegen-stage-timeout-policy.md#T010`]

## `src/ReleaseGenCli/CliOptions.cs`

Add a `CreateTimeout` factory next to `CreateDryRun` and `CreateVerbose`. The chained run command registers the repeatable form `--timeout <stage>=<seconds>`; each stage command registers the single form `--timeout <seconds>`, which applies to the Stage that command runs. Values are whole seconds, matching the Manifest. Help text for `releasegen package` may name the packaging Stage. [`DECISIONS-releasegen-stage-timeout-policy.md#T003`, `DECISIONS-releasegen-stage-timeout-policy.md#D003`, `DECISIONS-releasegen-stage-timeout-policy.md#T009`]

## `src/ReleaseGenCli/Commands/RunCommand.cs`, `BuildCommand.cs`, `TestCommand.cs`, `PackageCommand.cs`, `PublishCommand.cs`

Wire the registered option into each stage request and call the resolver before the stage runs. The chained run parses `--timeout stage=seconds` per Stage; stage commands parse the single value. Resolver inputs thread through the stage request models. [`DECISIONS-releasegen-stage-timeout-policy.md#T003`, `DECISIONS-releasegen-stage-timeout-policy.md#T004`]

## `docs/manifest-schema.md`

Document the four `timeout` keys (build, test, packaging sections), whole seconds, the `0`-with-warning rule, the 43200 cap, and the advisory under-60 and at-or-above-3600 warnings. Name the Stage `packaging` in prose. [`DECISIONS-releasegen-stage-timeout-policy.md#T008`, `DECISIONS-releasegen-stage-timeout-policy.md#T009`]

## `docs/commands.md`

Document `--timeout <stage>=<seconds>` on the chained run and `--timeout <seconds>` on each stage command, and the resolved-timeout line the dry run prints. Keep the command name `package` while naming its Stage `packaging`. [`DECISIONS-releasegen-stage-timeout-policy.md#T003`, `DECISIONS-releasegen-stage-timeout-policy.md#T004`, `DECISIONS-releasegen-stage-timeout-policy.md#T009`]

## `src/ReleaseGen.Tests/`

- Precedence unit tests for the resolver: argument over Manifest over default; an explicit `0` resolves to the `None` policy; a missing Manifest key falls to the default.
- `ManifestLoader` validation tests: cap rejection, the three warning classes, and rejection of a target-level `timeout` key through strict parsing.
- Extend `RecordingProcessInvoker` to throw `CliInvokeTimeoutException`; assert the boundary catch fires before cancellation handling and the failure names the Stage, the child, and the bound.
- Dry-run print assertions: the `timeout:` line per Stage in both modes.
- One real-timing test through `TestWorkspace.InDirectoryAsync`: a Stage child is killed at its configured bound; the assertion allows the bound plus a grace period, 3 seconds for a bound at or under 30 seconds and 5 seconds for a bound above 30 seconds. Timing tests run with the rest of the suite. [`DECISIONS-releasegen-stage-timeout-policy.md#T011`, `DECISIONS-releasegen-stage-timeout-policy.md#T006`, `DECISIONS-releasegen-stage-timeout-policy.md#T004`, `DECISIONS-releasegen-stage-timeout-policy.md#T008`]

## Validation order

Match CI before opening a PR: `dotnet build src/ReleaseGen.slnx` (restore first when needed), then `dotnet test --project src/ReleaseGen.Tests/ReleaseGen.Tests.csproj`. [`DECISIONS-releasegen-stage-timeout-policy.md#T001`]

## Ledger Reference

Records cited by this blueprint:

- D001 (session goal), D002 (Stage timeout), D003 (Timeout override), D006 (Packaging stage)
- T001 (foundation), T003 (override argument surface), T004 (resolution and precedence), T005 (default durations), T006 (timeout failure reporting), T007 (stopgap disposition), T008 (manifest schema), T009 (naming alignment), T010 (target override), T011 (testing strategy)

Superseded and not cited: D005 (superseded by D006), T002 (superseded by T008).

## Deferrals and Defaults

No DEFERRED records and no DECLINED branches exist in the ledger, so this section carries no agent-applied defaults. The fix's exclusions (the `xz` child's `None` policy, `None` as a default, per-target packaging timeouts, and the persistence, identity, deployment, data-lifecycle, and security surfaces) are recorded as out-of-scope entries in the goal record's Constraints and in T010's Constraints; they are exclusions, not defaults.
