# Feature comparison: ReleaseGen and dotnet-releaser

A two-way feature comparison between [dotnet-releaser](https://github.com/xoofx/dotnet-releaser) and ReleaseGen, grouped by feature area. It tracks capabilities each tool provides, deliberate differences, features adopted for future implementation in ReleaseGen, and features declined for ReleaseGen.

Status values:

- **Supported by both**. Both tools provide the capability, possibly with different syntax or defaults.
- **ReleaseGen only**. The capability exists in ReleaseGen but not in dotnet-releaser.
- **Adopted for future**. dotnet-releaser capability accepted for future ReleaseGen work; tracked in [TODO.md](TODO.md).
- **Declined**. dotnet-releaser capability ReleaseGen will not adopt; recorded with the reason in [TODO.md](TODO.md).
- **Deferred**. Part of an adopted feature whose remaining work is deferred.
- **Deliberate difference**. Both tools address the concern differently by design.

## Build

| Capability | dotnet-releaser | ReleaseGen | Status | Notes |
|---|---|---|---|---|
| Project targets | `[msbuild].project` accepts `.csproj`, `.fsproj`, `.vbproj`, `.sln`, `.slnx`, and multiple entries | `targets[]` names one project or directory per target; multiple targets are allowed | Supported by both | ReleaseGen targets stay explicit per project. |
| Solution files as target inputs | Accepted in `[msbuild].project` and expanded | Not supported as a target input | Declined | Solutions expand to per-project targets through `init` and migration tooling. |
| Custom MSBuild configuration names | `[msbuild].configuration` and `configuration_debug` accept custom names | `Release` and `Debug` are fixed today | Adopted for future | Defaults remain `Release` and `Debug`; custom names become opt-in. |
| Debug build pass | `[msbuild].build_debug` | `build.debug` | Supported by both | ReleaseGen writes Debug binaries only to `release/debug/<rid>/<project-name>/`, with no Debug archives or packages. |
| Build presets | No named presets; publish properties are set through `[msbuild.properties]` | Named presets (`aot`, `ready-to-run`, `trimming-only`, `framework-dependent`, `none`) plus per-key overrides | ReleaseGen only | Presets map common publish flags. |
| Arbitrary MSBuild properties in configuration | `[msbuild.properties]` map | Not accepted; properties live in project files and imported props files | Declined | Project files remain authoritative and are evaluated expanded. |
| Runtime identifiers | `[[pack]].rid` per pack | `build.runtimeIdentifiers` global list | Supported by both | ReleaseGen publishes every target once per listed RID. |
| Per-RID archive formats | Different `[[pack]]` entries per RID and kind | `archiveFormats` string, list, or RID-keyed map; absent keys use RID OS-family defaults | Supported by both | Syntax differs; dotnet-releaser's `tar` means `tar.gz`. |
| Default packaging profile | `profile = "default"` injects a pack matrix; `profile = "custom"` disables it | Manifest is explicit; `init` suggests common defaults | Declined | No implicit profile layer; `init` and documentation supply defaults. |
| Single-file defaults | Default MSBuild properties for self-contained single-file executable publishes | Host-OS and resolved-archive rules in `BuildSwitchResolver`; `build.singleFile` opt-out | Deliberate difference | Different default-selection models. |
| Output artifacts folder | `artifacts_folder` configurable, default `artifacts-dotnet-releaser` | Fixed at `<cwd>/release/` today | Adopted for future | `release/` remains the default; a configured folder is an opt-in override honored by separately invoked stages. |
| Output cleanup | Refuses an existing artifacts folder unless `--force` deletes and recreates it | Build stage manages and cleans its own `release/` tree | Deliberate difference | The build stage handles stale-output cleanup. |
| Build-only app-package skip | `--skip-app-packages-for-build-only` | Build stage always archives today | Adopted for future | Opt-in switch skips archive and application-package creation while still producing release binaries. |
| Per-stage timeouts | No general stage timeout; `[nuget].timeout` applies to each push | `build`, `test`, `packaging`, and `publish` section timeouts, CLI overrides, and a separate `build.archiveTimeout` for `tar.xz` | ReleaseGen only | Bounds every child process spawned by a Stage. |
| RID subset per invocation | No documented per-invocation subset | `build --rids` narrows the Manifest's RIDs for one invocation | ReleaseGen only | Can only narrow, never add, declared RIDs. |

## Test

| Capability | dotnet-releaser | ReleaseGen | Status | Notes |
|---|---|---|---|---|
| Standard test execution | `[test]` with `enable` and `run_tests` (both default `true`), running Release tests | `test.projects`; `dotnet test -c Release`; declared section arms the test gate | Supported by both | An absent `test` section warns and passes the gate. |
| Debug test pass | `[test].run_tests_for_debug` (default `false`) | Not supported today | Adopted for future | Opt-in Debug pass, default off; Release remains the gate's standard pass. |
| Custom test runs | `[[test.runs]]` with `name`, `config`, `settings`, `args`, `properties`, `envs` | Not supported today | Adopted for future | Runs execute in the test stage and count for the test gate. |
| Coverage collection and reporting | `[coverage]` runs coverlet through tests, produces formats, filters, and merges results across runs | Not provided | Declined | Coverage stays in repository `dotnet test` tooling. |
| Coverage badge publishing | `badge_upload_to_gist` with `badge_gist_id` | Not provided | Declined | Depends on declined coverage; adds a GitHub Gist upload path. |
| Test gate | Tests run before publish; failures block publish | Explicit gate: publish blocks when a declared test section's stage fails | Supported by both | ReleaseGen also consults the gate from a standalone `publish`. |

## Packaging

| Capability | dotnet-releaser | ReleaseGen | Status | Notes |
|---|---|---|---|---|
| NuGet library package | Creates NuGet packages for packable libraries | `lib-package` artifact kind | Supported by both | ReleaseGen runs `dotnet pack`. |
| Dotnet tool package | Packs applications as .NET global tools | `tool-package` artifact kind; validates expanded `PackAsTool=true` | Supported by both | ReleaseGen never passes `PackAsTool`; the project stays authoritative. |
| Zip archives | `[[pack]].kinds = ["zip"]` | `zip` archive format | Supported by both | |
| tar.gz archives | `[[pack]].kinds = ["tar"]` produces `.tar.gz` | `tar.gz` archive format | Supported by both | Naming conventions differ. |
| tar.xz archives | Not offered | Opt-in `tar.xz`, Unix-based RIDs only, via system `xz` with its own timeout | ReleaseGen only | Skipped with a warning for Windows-family and `any-*` RIDs. |
| deb packages | `[[pack]].kinds = ["deb"]` | No equivalent today | Adopted for future | Manifest representation is a design detail. |
| rpm packages | `[[pack]].kinds = ["rpm"]` | No equivalent today | Adopted for future | Manifest representation is a design detail. |
| Linux package metadata and dependency lists | Project metadata plus `[[deb.depends]]` and `[[rpm.depends]]` | No Manifest schema today | Adopted for future | Strict schema for package name, maintainer, description, and dependency lists. |
| systemd service packaging | `[service]` / `[service.systemd]` writes unit files into deb and rpm packages | Not supported | Adopted for future | Follow-up branch after deb/rpm, covering arguments, user, user creation, and unit sections. |
| Archive naming | Default filename includes project name, version, and RID; regex `renamer` rules customise it | `archiveName` token template with `{project}` and `{rid}` (default `{project}-{rid}`) | Deliberate difference | ReleaseGen's template has no version token today; an optional version token is adopted for future work. |
| Regex archive renamers | `[[pack]].renamer` with pattern/replacement pairs | Not supported | Declined | Non-token naming rules remain in repository tooling. |
| Extra files in archives | No dedicated configuration; the project's publish items (for example `ResolvedFileToPublish`) supply extra files | `extraFiles` with explicit `source` and optional `destination`, with parse-time and collision validation | ReleaseGen only | Glob patterns are not adopted; explicit paths only. |
| Extra executables from a second project | Packages each project separately; no combined multi-project package | Not supported today | Adopted for future | ReleaseGen-specific feature, not dotnet-releaser parity. |
| Homebrew tap publishing | `[brew]` creates or updates a tap repository and formula | Not supported | Declined | Needs Git-host publishing machinery; artifact-uploader non-goal. |
| Scoop bucket publishing | `[scoop]` creates or updates a bucket and manifest | Not supported | Declined | Same Git-host publishing machinery gap as Homebrew. |

## Publishing and release automation

| Capability | dotnet-releaser | ReleaseGen | Status | Notes |
|---|---|---|---|---|
| NuGet publishing | `[nuget]` enabled by default; `source` overrides the default registry | `publish` section lists `sources`; empty list means nuget.org | Supported by both | ReleaseGen's publish stage pushes each declared package kind. |
| Manifest publish opt-out | `[nuget].publish = false`; `[[pack]].publish = false` | No opt-out today; separate stage invocations or CI guards required | Adopted for future | Strict Manifest keys for global and per-target/per-pack publish exclusion while still building and packaging. |
| Trusted publishing OIDC token exchange | Exchanges a GitHub OIDC token for a short-lived NuGet key and refreshes it during pushes | Not performed | Declined | CI obtains the key and exports `NUGET_API_KEY`; ReleaseGen is not a token broker. |
| Publish timeout | `[nuget].timeout` passed to `dotnet nuget push --timeout` (default 900s) | `publish.timeout` bounds the push child process (default 300s), including its request, with `--timeout` override | Deliberate difference | dotnet-releaser configures the push command's request timeout; ReleaseGen terminates the whole push child process when its Stage timeout fires. |
| Duplicate push handling | No documented duplicate-skip option | `--skip-duplicate` and `publish.skipDuplicates`; the package source judges duplicates | ReleaseGen only | ReleaseGen performs no pre-check. |
| Secret and token handling | No secret in the TOML; tokens passed by CLI flags (`--nuget-token`, `--github-token`, `--github-token-extra`) plus OIDC exchange | No secret in the Manifest; `--api-key` or `NUGET_API_KEY`; no GitHub token | Deliberate difference | Both keep secrets out of configuration files; ReleaseGen performs no GitHub operations. |
| Changelog and release-notes generation | Automatic from GitHub pull requests and commits (categories, autolabelers, templates); manual changelog extraction; `changelog` command can update release notes | Not supported today | Adopted for future | Optional, git-host-agnostic core: local git history and manual changelog files only, local output artifact, no host API calls or publishing. |
| Changelog host metadata providers | GitHub pull-request metadata and labels via API | None today | Deferred | Pluggable Git-host metadata providers added after the host-agnostic core. |
| GitHub release publishing and asset upload | `[github]` creates or updates releases and drafts, manages tags, uploads release assets and changelogs | Not supported | Declined | ReleaseGen is not an artifact uploader and does not handle GitHub tokens. |
| GitHub-event-aware `run` | `run` inspects GitHub event context (PR, branch push, tag push) to choose build, draft release, or publish | `run` executes the Manifest's stages in manifest order | Declined | Branch and tag dispatch belongs to CI workflow conditions. |
| NuGet draft publishing | `[nuget].publish_draft` publishes packages from release branches without a tag | Not supported | Declined | Tied to event-aware draft-release automation. |
| Version and tag relationship | Release tag must match package version (with optional `version_prefix`); release branches limited by `[github].branches` | Static `<Version>` property in each packable project is authoritative; tags do not drive versions | Deliberate difference | ReleaseGen does not create tags or releases. |

## Manifest, configuration, and tooling

| Capability | dotnet-releaser | ReleaseGen | Status | Notes |
|---|---|---|---|---|
| Configuration format and validation | TOML configuration (`dotnet-releaser.toml`) | Strict JSON Manifest (`releasegen.json`): unknown fields fail naming the field, no comments, no secrets | Deliberate difference | ReleaseGen source-generates its JSON context. |
| Manifest discovery | Configuration file path passed on the command line | Walks up from the current directory to the first `releasegen.json` | Deliberate difference | |
| Configuration generation | `new` detects a solution or project and can infer GitHub user/repo from a git remote | `init` detects projects, package kinds, and test projects; `--interactive` questionnaire; `--overwrite`, `--preset` | Supported by both | Detection scopes differ. |
| Commands | `new`, `build`, `publish`, `run`, `changelog` | `init`, `build`, `test`, `package`, `publish`, `run` | Deliberate difference | ReleaseGen exposes standalone test and packaging stages and a manifest-ordered chained run. |
| Chained run behaviour | `run` is GitHub-Action oriented and event-aware | `run` executes manifest stages in manifest order, aborts on first failure, and carries the test outcome to publish | Deliberate difference | See the event-aware `run` row. |
| Separate stages and handoff | Build and publish are combined per command; artifacts live in an artifacts folder | Standalone `build`, `test`, `package`, and `publish` hand off through the `release/` tree | Deliberate difference | Documented in the stage handoff contract. |
| Dry run | Not documented | `--dry-run` on every stage command and `run`; writes nothing and prints the plan | ReleaseGen only | |
| Output controls | `--table` selects console table styling | `--quiet`, `--verbose`; fixed plain output, mutually exclusive quiet/verbose error | Deliberate difference | Table styling is presentation-only and not tracked as parity work. |

## See also

- [TODO.md](TODO.md), adopted future work and declined features with reasons
- [README.md](README.md), install, quickstart, and scope
- [Manifest schema](docs/manifest-schema.md), command reference, and stage documentation
