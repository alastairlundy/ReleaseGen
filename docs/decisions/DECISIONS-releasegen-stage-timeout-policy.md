# Decision Ledger: ReleaseGen stage timeout policy

Session on issue #16 ([BUG] Every Stage process runs under CliInvoke's 2-minute timeout).
The stopgap (a uniform 5-minute `StopgapExitConfiguration` in `PlannedCommandRunner`)
is tracked separately; this session decides the permanent fix.

### [D001] - session goal

- **Driver**: the stopgap's uniform 5-minute timeout is code-only, so a Stage's legitimate work cannot be tuned by the user, and a fired timeout currently reads like a cancellation.
- **Resolved Answer**: users can configure per-Stage timeout values in the manifest or override them through a timeout argument; the default values (specified in code), potentially raised above 5 minutes for some Stages, become the program-wide fallback when the manifest and arguments specify nothing; the publish stage's NuGet push children receive whatever timeout is configured or set; a fired timeout is reported as a timeout naming the Stage and the child, never as a cancellation.
- **Normalized Requirement**: Each Stage child runs under an explicit timeout that resolves by precedence, command-line argument over Manifest over the default (specified in code), where the defaults (specified in code) are bounded per-Stage values; a `CliInvokeTimeoutException` surfaces as a Stage timeout failure naming the Stage and the child process, and never as a cancellation.
- **Constraints**: `ProcessTimeoutPolicy.None` remains unacceptable as a Stage child default (locked by the issue); the `xz` child's `None` policy and its rationale comment remain the documented exception; precedence confirmed: the argument wins over the Manifest, the Manifest wins over the default (specified in code); the publish stage's timeout applies to each individual push child (confirmed), not to the publish stage as a whole. Out of scope for this fix: any persistence, identity and access, deployment or hosting, data lifecycle, or security surface; the manifest stays secret-free; the fix introduces no parallel execution of Stage children.

### [D002] - Stage timeout

- **Driver**: a Stage's legitimate work varies, from NativeAOT publishes to slow pushes, so the bound on a child process must be a first-class domain concept rather than an unchosen library default.
- **Resolved Answer**: "Stage timeout: the bound on how long a Stage's child process may run before ReleaseGen ends it. Resolved per Stage from a command-line override, the Manifest, or the default (specified in code), in precedence order."
- **Normalized Requirement**: `GLOSSARY.md` defines Stage timeout as the bound on how long a Stage's child process may run before ReleaseGen ends it, resolved per Stage from a command-line override, the Manifest, or the default (specified in code), in precedence order, with the entry matching this record's Resolved Answer wording.
- **Constraints**: The glossary entry stays free of implementation details; no class names, type names, or CLI flag spellings in the entry.

### [D003] - Timeout override

- **Driver**: users need to change a Stage's bound for a single run without editing the manifest.
- **Resolved Answer**: "Timeout override: a command-line argument that sets a Stage's timeout, taking precedence over the Manifest and the default (specified in code)."
- **Normalized Requirement**: `GLOSSARY.md` defines Timeout override as a command-line argument that sets a Stage's timeout, taking precedence over the Manifest and the default (specified in code), with the entry matching this record's Resolved Answer wording.
- **Constraints**: The override argument's exact name and per-Stage scoping are implementation decisions outside the glossary entry.

### [D004] - Timeout default

- **Driver**: users need a resting bound that exists without manifest or argument input, so every Stage child is bounded even on a bare manifest.
- **Resolved Answer**: "Timeout default: the per-Stage default (specified in code) used when neither the override nor the Manifest specifies one; the stopgap values today, raised per Stage where the permanent fix raises them."
- **Normalized Requirement**: `GLOSSARY.md` defines Timeout default as the per-Stage default (specified in code) used when neither the override nor the Manifest specifies one; the glossary entry carries that sentence, and the record's Resolved Answer tail (the stopgap values today, raised per Stage) is session context, not glossary text.
- **Constraints**: Whether a Stage's default rises above the stopgap's 5 minutes is settled in the default-durations branch; the defaults remain bounded, never `ProcessTimeoutPolicy.None`.
- **Cites**: D001, D002.

### [T001] - foundation pinned to the repository

- **Driver**: the fix must ship from this repository without waiting on another project's release cycle.
- **Resolved Answer**: Option A, pin the repo foundation as-is: C# 14 on net10.0 and net11.0, CliInvoke 3.2.0, the existing three-project layout.
- **Normalized Requirement**: The permanent fix builds inside the existing three-project layout on C# 14, net10.0 and net11.0, and CliInvoke 3.2.0 as shipped, with no dependency changes for this fix.
- **Constraints**: A reporting gap beyond 3.2.0's `CliInvokeTimeoutException` is handled by filing an upstream issue, not by a dependency change in this fix; System.CommandLine per-command option instances stay the CLI pattern.
- **Cites**: D001.

### [T002] - manifest schema for Stage timeouts

- **Driver**: a Stage's timeout belongs beside that Stage's other manifest settings, and a user who wants no bound should state it explicitly and be warned about the risk.
- **Resolved Answer**: Option B with none-via-0, whole seconds, capped at 43200: the build, test, and publish sections each gain a `timeout` key naming whole seconds; the package Stage reads its timeout from the target; a manifest may set 0 to represent none, and ReleaseGen warns when a manifest specifies 0; a value above 43200 seconds fails validation.
- **Normalized Requirement**: Each Stage's manifest home is that Stage's section, with `build`, `test`, and `publish` gaining `timeout` naming whole seconds and package reading `timeout` from the target; 0 is the legal spelling for no bound and produces a warning; a value under 60 seconds and a value at or above 3600 seconds each produce a warning; a value above 43200 seconds fails manifest validation; unknown or invalid values fail validation.
- **Constraints**: The CLI duration spelling is whole seconds, matching the manifest; the under-60 and at-or-above-3600 warnings are advisory and never block the run; strict parsing (`ManifestJsonContext`) must be updated for every new key.
- **Cites**: D001, D002, D004.

### [T003] - Timeout override argument surface

- **Driver**: one override flag should behave the way a user expects on the command they are running, without per-Stage flag sprawl.
- **Resolved Answer**: Option A hybridized: the chained run command takes the repeatable `--timeout <stage>=<duration>`; every other stage command takes `--timeout <duration>` applying to the Stage it runs.
- **Normalized Requirement**: `releasegen run` accepts repeatable `--timeout stage=duration` overrides; each individual stage command accepts a single `--timeout duration` that applies to the Stage that command runs; the duration format follows the T002 unit pick.
- **Constraints**: No per-Stage flags such as `--build-timeout` are added; a stage command's `--timeout` cannot target a different Stage; the textual format is whatever T002 resolves for the manifest key.
- **Cites**: D001, D003.

### [T004] - resolution and precedence

- **Driver**: one precedence implementation beats five copies of the same rule.
- **Resolved Answer**: Option A, one resolver in ReleaseGenLib: a single per-Stage timeout resolver that every stage command and the chained run call, returning the effective `ProcessExitConfiguration` per Stage.
- **Normalized Requirement**: A single per-Stage timeout resolver lives in ReleaseGenLib; every stage command and the chained run call it; it applies precedence, argument over Manifest over the default (specified in code), and returns the effective `ProcessExitConfiguration` per Stage; the dry run prints each Stage's resolved timeout in its plan output.
- **Constraints**: The resolver's raw inputs thread through the stage request models.
- **Cites**: D001, D003.

### [T005] - per-Stage default durations

- **Driver**: defaults should match each Stage's documented legitimate work, not one number for everything.
- **Resolved Answer**: Package and publish stay at 300; build and test change to 600.
- **Normalized Requirement**: The defaults (specified in code) are build 600 seconds, test 600 seconds, package 300 seconds, and publish 300 seconds, each bounded, never `ProcessTimeoutPolicy.None`.
- **Constraints**: `None.`
- **Cites**: D001, D004, T001.

### [T006] - timeout failure reporting

- **Driver**: a timer firing is not the user cancelling, and the two must never share a failure surface.
- **Resolved Answer**: Option A, stage boundary catch through the existing failure path.
- **Normalized Requirement**: Each stage boundary catches `CliInvokeTimeoutException` before `OperationCanceledException` and fails the Stage through its existing nonzero-exit path with a message naming the Stage, the child process, and the bound that fired; the test gate treats a timed-out test Stage as a failed test Stage.
- **Constraints**: No distinct timeout exit code; the message wording is a blueprint detail.
- **Cites**: D001, T001.

### [T007] - stopgap disposition

- **Driver**: one home for timeout values beats two, and the stopgap was never meant to be permanent.
- **Resolved Answer**: Option A, delete StopgapExitConfiguration; per-Stage default constants replace it and each stage sets its `ExitConfiguration` from the resolver.
- **Normalized Requirement**: `StopgapExitConfiguration` is deleted; per-Stage default constants, build 600, test 600, package 300, publish 300, are the only defaults (specified in code), and each Stage's `ExitConfiguration` comes from the resolver rather than the stopgap field.
- **Constraints**: `BuildStageRunner` derives its buffered-output configuration from the build default explicitly; the `xz` child's `None` configuration is untouched.
- **Cites**: D001, D004, T005.

### [D005] - Package stage

- **Driver**: the package Stage and the build Stage's archive creation share the word packaging, and the collision caused confusion in this session.
- **Resolved Answer**: "Package stage: the Stage that produces a target's package artifacts, a `nupkg` library package or a dotnet tool package, by spawning the pack command once per target. Distinct from the build Stage's archive creation, which packages release binaries into an archive format."
- **Normalized Requirement**: `GLOSSARY.md` defines Package stage with that wording, and the entry distinguishes the package Stage from the build Stage's archive creation.
- **Constraints**: The entry stays free of implementation details beyond the artifact kinds the glossary already names.
- **Cites**: D002.

### [T008] - manifest schema for Stage timeouts

- **Driver**: the package Stage deserves the same manifest treatment as the other Stages, under the name packaging.
- **Resolved Answer**: Option B with the section named `packaging`: the build, test, and publish sections each gain a `timeout` key naming whole seconds; a new root `packaging` section carries the package Stage's `timeout`, covering every target's pack child; a manifest may set 0 to represent none, and ReleaseGen warns when a manifest specifies 0; a value above 43200 seconds fails validation.
- **Normalized Requirement**: The `build`, `test`, and `publish` sections gain in-section `timeout` keys naming whole seconds; a new root `packaging` section carries the package Stage's `timeout` covering every target's pack child; 0 is the legal spelling for no bound and produces a warning; a value under 60 seconds and a value at or above 3600 seconds each produce a warning; a value above 43200 seconds fails manifest validation; unknown or invalid values fail validation.
- **Constraints**: Supersedes: T002, replacing its target-home pick for the package Stage while carrying its build, test, and publish, unit, cap, and warning content forward; the Stage-name and key-name alignment is open, settled by T009; the target-override question is open, settled by T010; the CLI spelling stays whole seconds; strict parsing (`ManifestJsonContext`) must be updated for every new key.
- **Cites**: D001, D002, D004.

### [T009] - packaging naming alignment

- **Driver**: the manifest and docs should use the Stage's real name, while the command users already type keeps its spelling.
- **Resolved Answer**: Option C: docs, the glossary, and the manifest say `packaging`; the command stays `releasegen package`; the package command runs the packaging Stage.
- **Normalized Requirement**: Docs, the glossary, and the manifest name the Stage `packaging`; the CLI command stays `releasegen package` and runs the packaging Stage; no other Stage renames.
- **Constraints**: The CLI command name is frozen for this fix; help text for `releasegen package` may name the packaging Stage; the glossary term rename is recorded as D006.
- **Cites**: D005, T008.

### [T010] - target override for the packaging timeout

- **Driver**: one precedence chain per Stage keeps the timeout rule legible.
- **Resolved Answer**: Option A, section only, no target key.
- **Normalized Requirement**: The root `packaging` section's `timeout` covers every target's pack child; targets carry no `timeout` key; the resolver's precedence chain stays argument over Manifest over the default (specified in code) for every Stage.
- **Constraints**: A per-target timeout bound is future surface, not this fix; `ManifestLoader` validation treats a target-level `timeout` key as unknown and rejects it.
- **Cites**: D001, T004, T008.

### [D006] - Packaging stage

- **Driver**: the Stage's name in the manifest and docs is packaging, and the glossary must match.
- **Resolved Answer**: "Packaging stage: the Stage that produces a target's package artifacts, a `nupkg` library package or a dotnet tool package, by spawning the pack command once per target. Distinct from the build Stage's archive creation, which packages release binaries into an archive format. The package command runs the packaging Stage."
- **Normalized Requirement**: `GLOSSARY.md` defines the Packaging stage under that heading with the Resolved Answer wording, replacing the Package stage entry.
- **Constraints**: Supersedes: D005, renaming the term while carrying its definition; the command mapping sentence stays in the entry.
- **Cites**: D005.

### [T011] - testing strategy

- **Driver**: the real kill path deserves proof in the default suite, with a stated margin instead of hidden flakiness.
- **Resolved Answer**: Options A and B combined: fakes and unit tests for precedence, validation, the boundary catch, and the dry-run print, plus a real-timing test that runs with all other tests; the timing test carries a grace period of 3 seconds for a bound at or under 30 seconds and 5 seconds for a bound above 30 seconds.
- **Normalized Requirement**: The suite covers resolver precedence, `ManifestLoader` validation, the boundary catch through a recording invoker that throws `CliInvokeTimeoutException`, the dry-run print, and at least one real-timing test in which a Stage child is killed at its bound; the timing test asserts the kill within the bound plus its grace period, 3 seconds for a bound at or under 30 seconds and 5 seconds for a bound above 30 seconds; timing tests run with the rest of the suite, not excluded.
- **Constraints**: The grace period is assertion margin, not an extension of the child's configured bound; timing tests go through `TestWorkspace.InDirectoryAsync` per the repo's command-level test rule; a kill later than bound plus grace fails the suite.
- **Cites**: D001, T001, T006.

<!-- next-d: D007 -->
<!-- next-t: T012 -->
