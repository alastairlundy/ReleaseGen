# Command reference

ReleaseGen ships six commands: the one-shot `init` command, four stage commands (`build`, `test`, `package`, `publish`), and the chained run `run`. The tool command name is `releasegen`. Every command shares the global `--quiet` option, every stage command and the chained run also accept `--verbose`, and running `releasegen` with no arguments prints command help. No stage executes without an explicit verb.

## Global behavior

- **Manifest discovery.** every stage command (except `init`) discovers `releasegen.json` by walking up from the current directory to the repository root, stopping at the first manifest found. When none is found, the error names every searched directory.
- **`--quiet`.** suppresses stage notes and progress while warnings and errors stay visible. It composes with every flag except `--verbose`, which contradicts it (see below).
- **`--verbose`.** accepted by every stage command and the chained run (not by `init`). A real run shows each spawned command line, its raw output, and a ReleaseGen cause line; see [Verbose](#verbose).
- **`--quiet` with `--verbose`.** an error, not an ambiguity. The command fails with one line naming the conflict plus the hint line, and exits 1 before any stage work starts rather than silently choosing an output mode.
- **The hint line.** every failure outside `--verbose` gains one `hint:` line, "run with --verbose for full detail", naming the flag at the point of failure. Under `--verbose` the hint is dropped, and the run is already in full detail. `init` registers no `--verbose`, so its errors carry their own next step instead.
- **`--dry-run`.** accepted by every stage command and the chained run (not by `init`). The stage prints its would-be actions and writes nothing anywhere; see [Dry run](#dry-run).
- **`--timeout`.** accepted by every stage command and the chained run (not by `init`), in two forms: `--timeout <seconds>` on a stage command sets the bound for the Stage it runs, and the repeatable `--timeout <stage>=<seconds>` on the chained run sets one bound per named Stage. Both take whole seconds, with `0` meaning no bound, and both override the Manifest for that invocation only. Values above `43200` seconds (twelve hours) are refused before any Stage starts, matching the Manifest's cap; see [Stage timeouts](manifest-schema.md#stage-timeouts).
- **`--archive-timeout`.** accepted by `build` and by the chained run (not by the other stage commands or `init`). It sets the `tar.xz` compression bound in whole seconds, 1 through 3600; when the flag is absent, the Manifest's `build.archiveTimeout` supplies the bound, and 600 seconds applies only when both the flag and the Manifest value are absent. It is separate from `--timeout` and overrides `build.archiveTimeout` for that invocation only. See [Archive compression timeout](manifest-schema.md#archive-compression-timeout).
- **Exit codes.** `0` on success, `1` on any failure. Errors are one-line messages naming the offending thing.
- **Output routing.** MSBuild diagnostic lines (the shape the SDK's IL3000-family analyzer warnings arrive in) and all stderr lines surface as warnings so they survive `--quiet`.

## Dry run

`--dry-run` turns any stage command, or the chained run, into a rehearsal. The stage runs its full planning and read-only steps and prints what a real run would have done, stage by stage, while every write and outward side effect is suppressed. It composes with `--quiet`.

- **Zero writes.** nothing is written anywhere, including the `release/` tree (no stale-output cleanup, no publish folders, no archives, no packages) and `TestResults/`. Archives and package contents stay invisible. The report describes them instead of producing them.
- **One plan, both modes.** each spawned command appears as the exact command line a real run would execute, with one `  artifact: <path>` line under it for each artifact the command writes or pushes. Side effects a real run guards at run time (for example archiving a publish output folder) print as `(<command line>) (conditional: <guard>)`, so the report may describe work a real run would later skip.
- **The resolved timeout prints.** each planned command's entry ends with the Stage's resolved bound as one `timeout: <seconds>s` line, for example `timeout: 600s`, or `timeout: none` when the resolved bound is no bound, so the plan states the bound each Stage's children would run under before any of them starts. A real run prints the same line. An archive command's line prints the archive compression bound, which is separate from the Stage's publish bound. See [Stage timeouts](manifest-schema.md#stage-timeouts) and [Archive compression timeout](manifest-schema.md#archive-compression-timeout).
- **Publish prints the gate consult.** instead of running tests, publish prints the would-be gate consult (`tests would run for: …`) naming the test projects a real run's gate would execute, then the would-be pushes with the API key redacted. A dry run needs no API key.
- **Publish mirrors the skip decision.** each source prints the resolved skip mode a real run would push under (with `--skip-duplicate` shown in the planned command line when skipping is enabled), and conflicting skip channels print the same conflict line a real run would. See [Duplicate pushes](#publish).
- **Exit code reflects validation, not execution.** a valid manifest with valid command-line options exits `0`; a manifest that fails validation, an unknown preset, or a refused command-line option (such as an invalid `--timeout` or the `--quiet`/`--verbose` conflict) exits `1`. No execution failure can fail a dry run, because nothing executes.
- **A plan, not a certification.** a zero-exit dry run proves the manifest is valid and the plan reads as expected. It is not a test result and not a release. Run the stages for real before pushing anything.

```
releasegen build --dry-run
releasegen run --dry-run
```

## Verbose

`--verbose` is what the default errors point at. It turns a real run's terse report into the full detail behind each spawned command. It reads the same planned record the dry-run report prints, so neither flag can show a stale picture of what ReleaseGen runs. It composes with `--dry-run` (nothing runs either way) but never with `--quiet`.

- **Command line.** every spawned command prints its full command line and its artifact paths before it runs: the exact lines a dry run would print, read from the one shared record.
- **Raw output.** the spawned command's captured stdout and stderr replay line by line as the tool emitted them, with no content filtering. MSBuild diagnostic lines and stderr keep their warning styling so nothing is dropped.
- **Cause line.** a `cause:` line adds ReleaseGen's diagnosis of what the command means, for example why a `dotnet test` run produced "Specify a project or solution file". A cause line only ever follows an executed command; the dry-run report never prints one, because nothing has been verified.
- **No hint.** errors under `--verbose` print without the `hint:` line naming the flag. The run is already in full detail.

```
releasegen test --verbose
releasegen run --verbose
```

Passing `--quiet` and `--verbose` together fails before any stage work starts:

```
error: --quiet and --verbose conflict; pass only one of them. Run with --verbose for full detail.
```

## `init`

Writes a valid `releasegen.json` Manifest to the current directory. Init is a one-shot command and takes no part in the chained run. The default invocation stays non-interactive: it scans the current directory for .NET projects (skipping `bin`, `obj`, and dot-directories), seeds what it can classify with certainty, and warns once for every classification it cannot make. `--interactive` opts into a five-question questionnaire that writes the tailored Manifest instead.

```
releasegen init [--preset <name>] [--overwrite] [--interactive]
```

| Flag | Effect |
|------|--------|
| `--preset <name>` | Seeds the Manifest's `build.preset` key with a known preset name. `none`, or omitting the flag, seeds no key (absence means preset none). An unknown name fails with an error listing the known set. Under `--interactive` it also becomes the first question's default. |
| `--overwrite` | Replace `releasegen.json` when it already exists in the current directory. Without it, an existing file is refused with exit code 1. |
| `--interactive` | Ask five questions and write the tailored Manifest instead of the detected skeleton. Needs a console on stdin: piped or redirected input fails with an error naming the flag and pointing at plain `releasegen init`. |

**What gets seeded**

| Detected | Seeded as |
|----------|-----------|
| Project whose evaluated `OutputType` is `Exe` or `WinExe` | a `targets` entry with the `executables` kind, plus `tool-package` when the expanded `PackAsTool` is `true`, and an explicit `archiveFormats` list of `zip` and `tar.gz`, the absent-key default set made visible in the file (`tar.xz` stays opt-in) |
| Project name ending `.Tests` or `.Test` | a `test.projects` entry |
| Library-shaped project with expanded `PackAsTool=true` | a `targets` entry with the `tool-package` kind |
| Packable library (the SDK's default `IsPackable`) | a `targets` entry with the `lib-package` kind |

Package-kind-only targets are seeded without an `archiveFormats` key. The packaging Stage's product is never archived. Every seeded project path is relative to the Manifest's directory and uses forward slashes, so the file reads the same on any machine.

**Warnings and fallback**

Each uncertain classification emits exactly one warning and seeds nothing for it:

- a project that cannot be evaluated (`warning: init: could not evaluate '<path>' …`);
- a project that is not an executable, not packable, and not a test project;
- a `.Tests`/`.Test` project that also declares package metadata, which is ambiguous between a test project and a package.

When detection fails outright (or finds no projects at all), init writes today's minimal skeleton: an empty `targets` array, an empty RID list, and an empty publish source list. The `test` section is omitted unless test projects were detected. An absent section keeps the [test gate](manifest-schema.md#test-section) warn-and-pass, while an empty one would run `dotnet test` from the current directory.

**The `--interactive` questionnaire**

`--interactive` replaces the detected skeleton with five questions, asked in this fixed order, each showing the detected default in brackets and accepting it on Enter:

1. **build preset.** the known preset set (`aot`, `ready-to-run`, `trimming-only`, `framework-dependent`, `none`), defaulting to `--preset`'s value or `none`. An unknown answer is refused and the question is asked again.
2. **projects to release.** the detected projects, listed and numbered, defaulting to all of them. Enter comma-separated numbers to keep a subset, or `none` to release nothing; a number outside the listing is refused rather than dropped.
3. **runtime identifiers.** written to `build.runtimeIdentifiers`. The default is the RID set below; `none` clears it, except that a selection including an `executables` target must keep at least one RID, and an answer without one is refused at the prompt.
4. **archive formats.** written to each chosen `executables` target's `archiveFormats`. Defaults to `zip, tar.gz` (the absent-key default set made explicit); `tar.xz` is offered but stays opt-in and never a default; `none` means archive nothing and cannot be combined with other formats. The hint notes that RID-map forms exist, with details in the [manifest schema](manifest-schema.md#targets-entries), but the questionnaire always writes the flat list and never a RID map. A lone `tar.xz` answer is refused when the chosen RIDs include RIDs tar.xz cannot be produced for (Windows-family and `any-*`), so the questionnaire never writes a manifest validation would reject. Targets without an `executables` kind get no key, as on the default path.
5. **test projects.** the detected test projects, numbered and defaulting to all of them. `none` omits the `test` section entirely, keeping the gate's warn-and-pass default.

An answer that does not parse prints the reason, and the same question is asked again; stdin ending before the fifth answer aborts with an explanatory error and writes nothing. Both write paths, the detected skeleton and the questionnaire's answers, parse and validate the composed manifest through the same strict loader the stages use before it reaches disk, so a validation failure writes nothing and exits 1. The questions themselves print even under `--quiet`. They are the interaction, while init's notes stay suppressed. Without the flag, no question is ever asked: the default path stays non-interactive.

**The default RID set**

The RID default is where `--interactive` reads the machine. The set always holds `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, and `osx-arm64`, and joins `osx-x64` when either clause of the union rule holds:

- **the TFM clause.** some project under the root declares a TFM that pins a required platform version older than macOS 26 (for example `net10.0-macos.15`); a `-maccatalyst.N` pin is read the same way, with no translation between them. macOS (and iOS) dropped sequential majors at macOS 15, and 26 shipped in late 2025 and 27 in late 2026; every pin below 26 is a pre-jump version and every model year is at or above it. Mac Catalyst versions mirrored iOS before that jump and unified with macOS from 26 on. Only an explicit pin settles the clause. A TFM that names no such platform (`net10.0`, `net10.0-windows`) or names one without a version (`net10.0-macos`, `net10.0-maccatalyst`) states no required version; it never satisfies this clause. The run checks the installed SDK's supported RIDs instead.
- **the installed-SDK clause.** any installed SDK's RID catalog (`sdk/<version>/RuntimeIdentifierGraph.json` under the dotnet root, declared via `DOTNET_ROOT` or derived from the running runtime) still lists `osx-x64`.

The default set therefore depends on the machine. The installed SDK version and the TFMs the repository declares both change what Enter accepts here. `any-x64` and `any-arm64` are always offered but never default. They resolve to the zip-only archive rule everywhere ([absent-key defaults](manifest-schema.md#absent-key-defaults)).

**After a successful write**

A successful write ends with a note naming where the seeded content lives (the `targets` array and the `test.projects` key), the next step (`releasegen run`, with `--dry-run` as the side-effect-free rehearsal), and the two notes that prevent first-run surprises: the [single-file rules](single-file-rules.md) and the per-RID `archiveFormats` defaults.

## `build`

Builds release binaries. The stage runs `dotnet publish -c Release -r <rid>` once per target per declared runtime identifier, writing each (target, rid) publish to `release/<rid>/<project-name>/`, and attaching one archive per (target, rid) for each resolved format (`release/<project-name>-<rid>.zip`,
`.tar.gz`, or `.tar.xz`). With no `archiveFormats` key the default set resolves per RID OS family: zip for Windows-family and portable `any-*` RIDs, zip plus tar.gz for Unix-based RIDs. A RID-map form can set formats for exact RIDs; declared RIDs missing from the map keep the defaults above. `tar.xz` is opt-in and never a default. Output stays local, and nothing is uploaded.

When the Manifest sets `build.debug` to `true`, the stage repeats the publish per (target, rid) with `-c Debug` and writes the binaries to `release/debug/<rid>/<project-name>/`. The Debug name is fixed, and the Manifest has no general configuration-name key or command-line switch for this pass. Debug writes binaries only, with no archives and no packages. The Release tree at `release/<rid>/<project-name>/` keeps only Release output, and the test and packaging stages stay Release-only. A later build with `build.debug` absent or `false` removes the Debug output folder for each (target, rid) it publishes. A dry run prints one publish line per configuration, with `-c Debug` marking the Debug pass.

```
releasegen build [--preset <name>] [--rids <rids>] [--timeout <seconds>] [--archive-timeout <seconds>] [--dry-run] [--verbose]
```

| Flag | Effect |
|------|--------|
| `--preset <name>` | Overrides the Manifest's `build.preset` for this invocation only. Never writes the Manifest. |
| `--rids <rids>` | Builds a comma-separated subset of the Manifest's `runtimeIdentifiers` for this invocation only, for example `--rids win-x64,win-arm64`. Entries are matched case-insensitively and de-duplicated, and output paths use the Manifest's spelling. The subset can only narrow what the Manifest declares. It never adds a RID the Manifest does not name. An empty value, a blank entry, or a value outside the Manifest's set is refused with an error naming the value (blank entries name their position) and the Manifest's set, exit 1, before any publish is planned. Never writes the Manifest. |
| `--timeout <seconds>` | Overrides the build Stage's timeout for this invocation in whole seconds, `0` meaning no bound. It beats the Manifest's `build.timeout` key and the build default, applies only to the build Stage, and never writes the Manifest. A negative value is refused with a one-line error. See [Stage timeouts](manifest-schema.md#stage-timeouts). |
| `--archive-timeout <seconds>` | Overrides the `tar.xz` compression bound for this invocation in whole seconds, 1 through 3600, with 600 as the default. It beats the Manifest's `build.archiveTimeout` key, applies only to the `xz` child, and never writes the Manifest. An out-of-range value is refused with a one-line error. See [Archive compression timeout](manifest-schema.md#archive-compression-timeout). |
| `--dry-run` | Prints each publish and archive the stage would run, writes nothing under `release/`, and exits on Manifest and command-line validation. See [Dry run](#dry-run). |
| `--verbose` | Shows each publish's command line, its raw output, and its cause line during a real run. Errors print without the hint line. Cannot be combined with `--quiet`. See [Verbose](#verbose). |

A `tar.xz` entry never produces an archive for a Windows-family (`win-*`) or portable (`any-*`) RID. When `tar.xz` is declared alongside another format, the stage skips it for each such RID and prints one warning per skipped (target, rid) pair:

```
warning: build: target '<project>' with runtime identifier '<rid>' skips archive format 'tar.xz': tar.xz cannot be produced for Windows-family or portable (any-*) runtime identifiers.
```

A target whose only declared format is `tar.xz` fails manifest validation before any publish runs when the Manifest declares those RIDs. The error names the target, the conflicting RIDs, and the fix. See the [manifest schema](manifest-schema.md).

`tar.xz` is written by piping the tar stream through the system `xz` binary, so the machine running the stage must have `xz` on PATH. A machine without it fails the stage before any archive is produced, naming the missing tool:

```
error: build: cannot create archive '<release>/<project-name>-<rid>.tar.xz': the 'xz' binary was not found on PATH or could not be launched (<OS detail>). Install xz (for example 'apt-get install xz-utils', 'brew install xz', or 'pacman -S xz') to produce 'tar.xz' archives, or declare 'zip' or 'tar.gz' instead.
```

An `xz` run that exits nonzero fails the stage in the same shape, naming the tool and its exit code. A run that reaches the `archiveTimeout` bound fails naming that bound; nothing half-written is left under `release/` in any of these cases.

## `test`

Runs `dotnet test -c Release` on the projects the Manifest's test section names, or once from the current directory when the section lists none. A declared section that exits nonzero fails the stage, so a chained run aborts before publish and the test gate blocks publish. A Manifest with no test section warns and exits 0. The test gate passes by default. Named projects run fail-fast. The first nonzero exit stops the stage.

```
releasegen test [--timeout <seconds>] [--dry-run] [--verbose]
```

| Flag | Effect |
|------|--------|
| `--timeout <seconds>` | Overrides the test Stage's timeout for this invocation in whole seconds, `0` meaning no bound. It beats the Manifest's `test.timeout` key and the test default, applies only to the test Stage, and never writes the Manifest. A negative value is refused with a one-line error. See [Stage timeouts](manifest-schema.md#stage-timeouts). |
| `--dry-run` | Prints the `dotnet test` invocation(s) a real run would start, runs no tests, writes no `TestResults/`, and exits on Manifest validation alone. See [Dry run](#dry-run). |
| `--verbose` | Shows each `dotnet test` command line, its raw output, and its cause line during a real run. Errors print without the hint line. Cannot be combined with `--quiet`. See [Verbose](#verbose). |

## `package`

Runs `dotnet pack -c Release -o <output>` once per declared package kind per target, producing exactly the artifact kinds each target declares and nothing more. No inference from project file type. A kind is produced because the Manifest declares it, never because a csproj looks like one. Output lands under `release/packages/lib/<project-name>/` for `lib-package` and `release/packages/tool/<project-name>/` for `tool-package`. The `executables` kind is the build stage's product and is skipped here, never failed on. This is the packaging Stage; the command name stays `releasegen package`.

Validation before any stage runs converts the broken-tool-package outcome into a named fix. A target declaring `tool-package` whose project does not evaluate to `PackAsTool=true` fails Manifest validation with an error naming the target, the project, and the property to set in the project's MSBuild properties (the `.csproj` or an imported props file such as `Directory.Build.props`). The property is read expanded, and ReleaseGen never passes the switch itself. See the [manifest schema](manifest-schema.md).

```
releasegen package [--timeout <seconds>] [--dry-run] [--verbose]
```

| Flag | Effect |
|------|--------|
| `--timeout <seconds>` | Overrides the packaging Stage's timeout for this invocation in whole seconds, `0` meaning no bound. It beats the Manifest's `packaging.timeout` key and the packaging default, applies only to the packaging Stage, and never writes the Manifest. A negative value is refused with a one-line error. See [Stage timeouts](manifest-schema.md#stage-timeouts). |
| `--dry-run` | Prints the `dotnet pack` invocation(s) a real run would start, writes nothing under `release/packages/`, and exits on Manifest validation alone. See [Dry run](#dry-run). |
| `--verbose` | Shows each `dotnet pack` command line, its raw output, and its cause line during a real run. Errors print without the hint line. Cannot be combined with `--quiet`. See [Verbose](#verbose). |

## `publish`

Pushes each target's declared package kinds with `dotnet nuget push` in Manifest target order to the resolved sources: the Manifest's `publish.sources`, or nuget.org when the list is empty. Before the first push the stage consults the test gate. A blocked outcome stops the stage before any network call, and an absent test section proceeds with a warning. A standalone `publish` consults the gate by running the test stage itself; the gate cannot be bypassed by separate invocations. The full push list is collected before the first push; a missing package fails the stage with no partial upload.

```
releasegen publish [--api-key <key>] [--skip-duplicate] [--timeout <seconds>] [--dry-run] [--verbose]
```

| Flag | Effect |
|------|--------|
| `--api-key <key>` | The NuGet API key. Falls back to the `NUGET_API_KEY` environment variable. The Manifest is never consulted for keys, and no key ever lives on disk. |
| `--skip-duplicate` | Skip a push the source declares a duplicate instead of failing the stage. Overrides `publish.skipDuplicates` for this invocation; a conflict with the Manifest prints one line to standard error and this switch wins. |
| `--timeout <seconds>` | Overrides the publish Stage's timeout for this invocation in whole seconds, `0` meaning no bound. It beats the Manifest's `publish.timeout` key and the publish default, applies only to the publish Stage, and never writes the Manifest. A negative value is refused with a one-line error. See [Stage timeouts](manifest-schema.md#stage-timeouts). |
| `--dry-run` | Prints the would-be gate consult (the test projects the gate would run) and the would-be pushes, runs no tests, writes no `TestResults/`, pushes nothing, and needs no API key. See [Dry run](#dry-run). |
| `--verbose` | Shows each `dotnet nuget push` command line (key redacted), its raw output, and its cause line during a real run, and forwards to the test gate consult. Errors print without the hint line. Cannot be combined with `--quiet`. See [Verbose](#verbose). |

The key is redacted from console output. It reaches the spawned `dotnet nuget push` in the child process's `NUGET_API_KEY` environment variable on SDKs from 10.0.300 (NuGet 7.6 reads it there, so it stays off the command line), and as a `--api-key` argument on older SDKs, visible in the process listing while the push runs, which the environment channel exists to avoid. In CI, prefer trusted publishing; see [trusted publishing](trusted-publishing.md).

**Duplicate pushes**

The skip decision resolves once per invocation, from the Manifest's [`publish.skipDuplicates`](manifest-schema.md#publish-section) key merged with `--skip-duplicate`, and both the dry-run plan and the real run consume that one result:

- **The switch goes on every push.** when the decision enables skipping, every `dotnet nuget push` gains `--skip-duplicate`. ReleaseGen performs no pre-check and never queries a source about an existing package id and version. The source alone judges duplicates, so a local-folder source and nuget.org may judge re-pushes differently.
- **Skipped is not failed, and not pushed.** a push the source declares a duplicate counts as skipped instead of pushed, reports as a stage note naming the package and the source, and never fails the stage:

  ```
  note: publish: skipped package 'MyLib.1.0.0.nupkg' to source 'https://api.nuget.org/v3/index.json'; the source declared it a duplicate.
  ```

- **Two totals, exit 0.** the closing summary reports pushed and skipped separately, and the stage exits `0` when skips were the only outcome. A real nonzero push exit still fails the stage as before:

  ```
  note: publish: pushed 1 package(s) of kind(s) lib-package across 1 target(s) to 1 source(s) in manifest target order; skipped 1 package(s).
  ```

- **A conflict prints once and the switch wins.** when both channels carry explicit,
  differing values, one line goes to standard error before any push, in a real run and in a dry-run plan alike:

  ```
  error: skipDuplicates conflict: --skip-duplicate (command line) wins over publish.skipDuplicates
  ```

Under `--dry-run` the plan mirrors the resolved decision instead of pushing. Each source prints the mode a real run would push under, once per source, and only when some target declares a package kind. The planned command line carries
`--skip-duplicate` exactly when the decision enables it, and a conflicting pair prints the same conflict line a real run would. The plan's exit code stays manifest-validation-only.

```
note: publish: dry run: source 'https://api.nuget.org/v3/index.json': resolved skip mode: duplicates skipped; the push would pass --skip-duplicate. note: publish: dry run: source 'https://api.nuget.org/v3/index.json': resolved skip mode: duplicates fail the stage; no --skip-duplicate would be passed.
```

## `run`

The chained run executes the stages the Manifest names in Manifest order: `build`, `test`, `packaging`, `publish` (the packaging Stage runs through the `package` command), aborting at the first failed stage and reporting each skipped unnamed stage with a console note. Stage selection follows the Manifest. Build always runs; test is named by a declared test section; packaging and publish are named by targets declaring package kinds. The test stage's gate outcome is carried to publish within the chain; tests never run twice. Under `--dry-run` the chain forwards the flag to every named stage; the report walks the whole pipeline stage by stage and writes nothing, printing each Stage's resolved `timeout:` line. Under `--verbose` the chain forwards that flag the same way; every named stage runs in full detail. Stage-specific flags forward the same way: `--preset` and `--archive-timeout` reach build, `--skip-duplicate` reaches publish, and `--timeout` reaches the Stage it names; a chained run and a separate invocation of that stage command resolve the same bound.

```
releasegen run [--preset <name>] [--skip-duplicate] [--timeout <stage>=<seconds>] [--archive-timeout <seconds>] [--dry-run] [--verbose]
```

| Flag | Effect |
|------|--------|
| `--preset <name>` | Overrides the Manifest's `build.preset` for this invocation only, forwarded to the build stage. Never writes the Manifest. |
| `--skip-duplicate` | Forwarded to the publish stage: skip a push the source declares a duplicate instead of failing the stage. Overrides `publish.skipDuplicates` for this invocation; a conflict with the Manifest prints one line to standard error and this switch wins. Reaches only the publish stage, and only when the chain names it. |
| `--timeout <stage>=<seconds>` | Sets one named Stage's timeout for this invocation in whole seconds, `0` meaning no bound, forwarded to that stage command as its own `--timeout <seconds>`. It beats the Manifest's `timeout` key and the Stage's default, and never writes the Manifest. Repeatable to set several Stages in one invocation; a repeated Stage token refreshes that Stage's value. Stage tokens are `build`, `test`, `package`, and `publish`, and `packaging` is accepted as an alias for the packaging Stage. An unknown Stage token or a value that is not whole seconds is refused with a one-line error before any stage starts. See [Stage timeouts](manifest-schema.md#stage-timeouts). |
| `--archive-timeout <seconds>` | Forwarded to the build stage as its own `--archive-timeout <seconds>`, bounding the `tar.xz` compression child in whole seconds, 1 through 3600. It beats the Manifest's `build.archiveTimeout` key and never writes the Manifest. An out-of-range value is refused with a one-line error before the first stage starts. See [Archive compression timeout](manifest-schema.md#archive-compression-timeout). |
| `--dry-run` | Forwards to every named stage: the chain prints each stage's would-be actions and writes nothing anywhere, exiting on Manifest and command-line validation. See [Dry run](#dry-run). |
| `--verbose` | Forwards to every named stage: each stage prints its command lines, raw output, and cause lines as it runs. Errors print without the hint line. Cannot be combined with `--quiet`. See [Verbose](#verbose). |

## See also

- [Manifest schema](manifest-schema.md)
- [Build presets](presets.md)
- [Stage handoff contract](stage-handoff.md), the artifact locations behind separately
  invoked stages