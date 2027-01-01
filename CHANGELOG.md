# Changelog
Notable changes to ReleaseGen, newest first. Package versions come from the static
`<Version>` property in each packable `.csproj`, bumped by hand before each release (see AGENTS.md). Git tags do not drive them.

## 0.6.0 - Unreleased

### Added
- **Configurable per-Stage timeouts**: `build`, `test`, and `publish` gain a `timeout` key (whole seconds), and a root `packaging` section bounds the packaging Stage. The bound is per child process, not per Stage. Values run 0–43200 seconds (twelve hours); `0` leaves children unbounded and warns, while out-of-range values fail validation. Nonzero values below 60 seconds or at or above 3600 seconds also warn. Precedence: command-line override, then Manifest key, then defaults (build and test 600, packaging and publish 300 seconds). Only an explicit `0` removes the bound; an absent key never does. A fired bound kills the child and fails its Stage, including the Test gate's consult, so `publish` stays blocked before the first push. This replaces the 5-minute stopgap from 0.5.0.
- **`--timeout` override**: every stage command takes `--timeout <seconds>`; the chained run takes repeatable `--timeout <stage>=<seconds>` with tokens `build`, `test`, `package`, `publish` (plus `packaging`). It beats the Manifest key for that invocation only and never writes the Manifest. Invalid values and unknown tokens fail before any Stage starts.
- **`build.archiveTimeout` and `--archive-timeout`**: a separate 1–3600 second bound (default 600) for the system `xz` child that writes `tar.xz`; the flag overrides the Manifest key for one invocation. Unlike a Stage timeout it cannot be unbounded. The `xz` child previously ran unbounded, so a stall now fails the build Stage. `build.timeout` bounds the `dotnet publish` children separately.
- **Per-RID `archiveFormats` maps**: `archiveFormats` gains an object form keyed by RID, e.g. `{"win-x64": "zip", "linux-x64": ["zip", "tar.gz"]}`. Keys must match `build.runtimeIdentifiers` exactly; partial maps are valid and missing RIDs use their OS-family defaults (`zip` for Windows-family and portable `any-*` RIDs, `zip` plus `tar.gz` for Unix-based RIDs). String and list manifests are unchanged, and `init` still writes the flat spelling. `tar.xz` rules apply per RID: declaring it alone fails for Windows-family or portable RIDs, and with another format present it is skipped for them.
- **`build.debug`**: an opt-in Debug publish pass. When `true`, the build stage republishes each (target, rid) with `-c Debug` after the Release publish and its archives, writing to `release/debug/<rid>/<project-name>/` with no archives or packages. A later Release-only build removes that Debug output.
- **`archiveName` and `extraFiles`**: a target can set `archiveName`, a stem template with `{project}` and `{rid}` tokens (default `{project}-{rid}`; the format still supplies the extension), and `extraFiles` adds `source` entries with an optional `destination` to its archives. Sources resolve from the Manifest directory; destinations are archive-root-relative and default to the source file name. Stems and destinations are validated, and extras reach archives only; the publish folder and package-kind targets are unchanged.
- **Security policy**: `SECURITY.md` routes reports to GitHub private vulnerability reporting and states that fixes cover the last two minor releases. In scope: Manifest parse failures that lead to unexpected command execution, archive paths outside `release/`, output exposing NuGet API keys, Test gate bypasses, and the build and publish workflows. `CONTRIBUTING.md` states that security vulnerabilities do not go in GitHub Issues.

### Changed
- The test stage now passes `-c Release` to `dotnet test`, so the gate runs the Release configuration instead of the SDK's Debug default.
- Dependencies: CliInvoke (and CliInvoke.Core) to 3.2.1, Meziantou.Analyzer to 3.0.354, Microsoft.Build to 18.13.1 on net11.0 (the net10.0 flavor stays pinned at 18.9.6), Microsoft.Extensions.DependencyInjection (and Abstractions) to 11.0.1, System.CommandLine to 3.0.1, TUnit to 1.92.1.
- Documentation now covers Stage timeouts, the `packaging` section, the archive compression timeout, the per-RID `archiveFormats` map, `archiveName`, and `extraFiles`. The tool's documentation calls the Stage `packaging`, but the command remains `releasegen package`.
- Repository: added `TODO.md` tracking the remaining dotnet-releaser parity work (a Debug test pass, `deb` and `rpm` packages, systemd service packaging, Homebrew tap and Scoop bucket publishing, and glob patterns in `extraFiles`).

### Fixed
- **Null manifest values**: an explicit JSON `null` for `build`, `targets`, `publish`, a target entry, a target's `kinds`, `build.runtimeIdentifiers`, `test.projects`, `publish.sources`, or a target's `archiveFormats` now fails parse or validation with a `ManifestException` instead of throwing `NullReferenceException`. The manifest parser and validator are also covered by FsCheck property-based tests over arbitrary JSON trees.

## 0.5.0 - 2026-12-01

### Added
- **`net11.0` target**: `ReleaseGenLib`, the ReleaseGen CLI, and the test suite now multi-target `net10.0` and `net11.0`. The library is not published directly. The `ReleaseGen` CLI tool package is the only published artefact, and it now targets both the .NET 10 and .NET 11 TFMs.

### Changed
- `Microsoft.Build` is versioned per TFM in `src/Directory.Packages.props`: 18.9.6 on `net10.0` and 18.12.2 on `net11.0`. The net10.0 pin is the newest published net10.0 build, because from 18.10.1 the package ships only `net11.0` and `net472` assets.
- CI and publish workflows now install both the .NET 10 and .NET 11 SDKs (`10.0.x` and `11.0.x`): the .NET 11 SDK is needed to build the `net11.0` target, and both SDKs are needed to run the test suite on both TFMs. Contributors need both SDKs to build from source, while consumers of the tool need either.
- Dependencies: CliInvoke to 3.2.0 (from 3.2.0 Beta 1), Meziantou.Analyzer to 3.0.343, TUnit to 1.90.1.
- Repository: pinned `actions/checkout` and `actions/setup-dotnet` to full-length commit SHAs with version-tag comments in `ci.yml` and `publish.yml`, resolving OpenSSF Scorecard Pinned-Dependencies alerts.

### Fixed
- **Stage command timeout**: every spawned Stage child now runs under a 5-minute timeout instead of CliInvoke's 2-minute `ProcessExitConfiguration.Default`. A build, test, pack, or push command that ran longer than 2 minutes was killed by the library default. `PlannedCommandRunner` exposes the new policy as `StopgapExitConfiguration`, and the build Stage's buffered-output configuration derives from it, so the 2-minute value cannot return through a derivation. The 5-minute timeout is a stopgap; the deliberate per-Stage timeout policy is tracked in issue #16.
- **`init` manifest string escaping**: `InitCommand.Json` now quotes and escapes manifest string literals through a source-generated `CliJsonContext` (`JsonTypeInfo<string>`) instead of the reflection-based `JsonSerializer.Serialize`, which carries `RequiresUnreferencedCode` and raised IL2026, breaking the trimming path. The generated context keeps the trim/AOT path open and produces the same escaped output. The remaining IL2104 warning from `Microsoft.Build.Locator` is external and still blocks a fully trimmed publish at runtime.

## 0.4.1 - 2026-11-23

### Changed
- Dependencies: CliInvoke to 3.2.0 Beta 1, Meziantou.Analyzer to 3.0.342, Microsoft.Extensions.DependencyInjection (and Abstractions) to 11.0.0, System.CommandLine to 3.0.0, TUnit to 1.87.12.
- Documentation: condensed the command, manifest, preset, single-file, stage-handoff, and trusted-publishing docs; removed the redundant agent issue-tracker and triage-labels docs; applied an unslop sweep across docs/.
- Repository: added an OpenSSF Scorecard workflow and reduced the Dependabot cooldown to 3 days.

## 0.4.0 - 2026-11-09

### Added
- **NuGet API key via environment on SDK 10.0.300+**: `publish` probes the installed SDK (`dotnet --version`). On 10.0.300 or newer (NuGet 7.6), it passes the API key to each spawned `dotnet nuget push` through the `NUGET_API_KEY` environment variable; the key never appears on the command line or in the process listing. On older SDKs, or when the probe cannot answer, it falls back to `--api-key`, which every SDK accepts. The probe runs only after every refused condition (missing key, blocked test gate, empty push list); a stage that stops early never spawns it. Printed push lines name the channel instead of an argument and never show the key value in either mode. `PlannedCommand` gains an optional `EnvironmentVariables` dictionary, applied by the runner through the init-only initializer; a null value keeps the inherited environment.
- **`dotnet-releaser` migration skill**: `skills/dotnet-releaser-to-releasegen-migration/` guides migrating a dotnet-releaser (TOML) pipeline to ReleaseGen. It covers TOML config inventory, manifest translation, a coverage report, a dry-run validation gate, and a CI rewrite, backed by a mapping table that classifies each dotnet-releaser feature as Mapped, Manual action required, or No ReleaseGen equivalent.
  - **`releasegen build --rids <rids>`**: a comma-separated subset of the Manifest's `runtimeIdentifiers` for this invocation only (for example `--rids win-x64,win-arm64`), the same invocation-only override as `--preset`. The flag never writes the Manifest, and it can only narrow what the Manifest declares, never add a RID the Manifest does not name. Entries match case-insensitively, de-duplicate, and output paths use the Manifest's spelling. An empty value, a blank entry (naming its position), or a value outside the Manifest's set is refused before any publish is planned, with exit code 1 and an error naming the value and the Manifest's set. Combined with a per-OS CI matrix (Windows for `win-*`, Linux for `linux-*`, macOS for `osx-*`) it builds a self-contained NativeAOT RID matrix that one runner cannot build on its own.

### Changed
- Dependencies: Meziantou.Analyzer to 3.0.320.
- Documentation for commands, stage handoff, and trusted publishing now describes how the API key reaches the spawned push (environment on SDK 10.0.300+, `--api-key` argument otherwise).

## 0.3.0 - 2026-11-04

### Added
- **`--skip-duplicate` on `publish`**: when skipping is enabled, publish passes the flag to every `dotnet nuget push`. ReleaseGen performs no pre-check. The package source alone decides what counts as a duplicate. A push that exits 0 with the skip marker in its output counts as skipped instead of pushed. ReleaseGen reports the marker line as a stage note naming the package and the source, and the closing summary gives pushed and skipped as two totals while the stage still exits 0. A push that exits nonzero still fails the stage as before. A `--dry-run` plan shows the resolved skip mode once per source (only for manifests with package kinds to publish) along with the flag in the planned command line.
- **`skipDuplicates` manifest key**: the publish section gains a nullable bool, letting a manifest state its default for duplicate pushes. The strict parser matches the key with exact casing; a wrong-cased key fails naming the property, and an absent key keeps the fail-fast behavior. When the manifest and the command line both state a value and the two differ, `--skip-duplicate` wins and one conflict line goes to standard error, at most once per run. A dry-run plan prints the same line a real run would.
- **`--skip-duplicate` forwarded from the chained run**: `releasegen run` accepts the same flag and passes it to publish; a chained run and a standalone `releasegen publish` resolve one skip decision. The value reaches publish intact in all three states; a plain `releasegen run` can never conflict with the manifest. The flag on its own or with `true` turns skipping on, and `--skip-duplicate false` forwards an explicit "off" instead of counting as unset.

### Changed
- Dependencies: System.CommandLine to 2.0.14, Microsoft.Extensions.DependencyInjection (and Abstractions) to 10.0.14, Meziantou.Analyzer to 3.0.318.
- Documentation for commands, manifest schema, and the glossary now covers duplicate pushes: the `skipDuplicates` key, the `--skip-duplicate` flag on `publish` and `run`, how the manifest key and the flag resolve into one decision per run, and the pushed/skipped two-total summary.

## 0.2.0 - 2026-11-01

### Breaking changes
- **Build preset rename**: `aot-plus-trimming` is now `aot`. The old name is neither
  aliased nor normalized, so a manifest (or `--preset`) carrying it fails with the usual unknown-preset error, whose known set reads `aot`, `ready-to-run`, `trimming-only`, `framework-dependent`, `none`. Rename the preset before upgrading.
- **Manifest key rename**: each target's `archive` key is now `archiveFormats`. It accepts a string or a list (`"zip"` or `["zip", "tar.gz"]`), both normalizing to one list at parse time, and each format may appear at most once. A duplicate fails validation naming the target and the format. Manifests are parsed strictly, so a leftover `archive` key fails as an unknown field. Rename it to `archiveFormats`.
- **Unix archive defaults**: an absent `archiveFormats` key used to mean zip everywhere. It now resolves to zip plus tar.gz for Unix-based RIDs (`linux-*`, `osx-*`), while Windows-class (`win-*`) and portable (`any-*`) RIDs keep zip alone. `tar.xz` is never a default on any platform. Declare the key explicitly to pin the previous behavior.

### Added
- **`--dry-run`** on every stage command and on the chained run: full planning with zero writes. Nothing under `release/` or `TestResults/` is written. The publish stage prints the test projects its gate would have run instead of running them, and the exit code reflects manifest validation alone. A zero-exit dry run is a plan, not a release.
- **`--verbose`** on the same commands: each spawned command line with its raw output and a `cause:` line explaining it, reading the same plan the dry-run report prints. Every default (non-verbose) failure gains a `hint: run with --verbose for full detail` line, and passing `--quiet` together with `--verbose` fails with a one-line conflict message rather than silently picking an output mode.
- **`tar.xz` archives**: each target produces one archive per declared format per (target, rid). `tar.xz` is opt-in, is written through the system `xz` binary, and is skipped for Windows-class and portable RIDs with a warning, or fails validation when no format remains for those RIDs. A missing `xz` on PATH fails the stage naming the tool to install.
- **`releasegen init --interactive`**: a five-question questionnaire (build preset, projects, runtime identifiers, archive formats, test projects) that writes a tailored manifest, with defaults read from repo detection. It needs a console on stdin; piped input fails with an error pointing at plain `releasegen init`. A lone `tar.xz` answer is refused at the prompt when the chosen RIDs include RIDs tar.xz cannot be produced for.
- **Detection-seeded `init`**: the default non-interactive path scans the repository for .NET projects, seeds executable targets, test projects, and package kinds it can classify with certainty, warns once for each classification it cannot make, and falls back to the minimal skeleton when detection fails. Both init write paths validate the composed manifest through the strict loader before writing; a validation failure writes nothing. Detection skips junctions and symlinked directories, so a link cycle cannot make the scan recurse forever.
- **`tool-package` validation**: a target declaring the `tool-package` kind is checked
  against the project's evaluated `PackAsTool` property and fails the build naming the csproj fix when it is not `true`.

### Changed
- `init` writes a richer skeleton: executable targets carry an explicit `archiveFormats` list (`zip`, `tar.gz`) so the default is visible in the file, and a successful write ends with a note covering next steps, single-file rules, and archive defaults.
- Documentation for commands, manifest schema, presets, single-file rules, and stage handoff now describes one consistent set of rules: the `archiveFormats` list semantics, the per-RID default table, the `--dry-run` / `--verbose` conflict rule, and the `aot` preset name.