# Mapping table from dotnet-releaser to ReleaseGen

Load this file when translation (SKILL.md Step 4) is about to begin. It is the
skill's fixed mapping from dotnet-releaser's `dotnet-releaser.toml` (TOML) and
CLI to ReleaseGen's `releasegen.json` Manifest and stage commands. The latest
installed `releasegen` CLI is authoritative over every row here when they
conflict (SKILL.md Gotchas); record any conflict in the migration report.

## Source config sections → Manifest / report buckets

| dotnet-releaser.toml | ReleaseGen destination | Bucket |
|---|---|---|
| `[msbuild].project` (list of csproj/fsproj/vbproj, sln, slnx) | `targets[].project`, one target per release project; expand listed solutions to their projects. Test projects go to `test.projects` instead. Never target a project with `IsPackable=false`. | Mapped |
| `[msbuild].configuration` | The build stage publishes `Release` and, when `build.debug` is true, `Debug` per (target, rid). Both names are fixed; the Manifest has no general configuration key. | Mapped (fixed) |
| `[msbuild].properties` `PublishAot`, `PublishTrimmed`, `PublishReadyToRun`, `SelfContained` | The selected `build.preset` (`aot`, `ready-to-run`, `trimming-only`, `framework-dependent`) or preset `none` plus explicit `publishAot` / `publishTrimmed` / `readyToRun` / `selfContained` keys. If the resolved set equals one shipped preset, write that preset name; otherwise write preset `none` plus the explicit per-key bools. No shipped preset combines ready-to-run with trimming, and dotnet-releaser's default property set (trimmed + single-file + self-contained + ready-to-run) resolves to preset `none` plus explicit keys. | Mapped |
| `[msbuild].properties` (any other MSBuild property, e.g. `PublishSingleFile` nuances) | Not manifest-representable; declare it alongside the project's MSBuild properties, in the project file or an imported props file such as `Directory.Build.props`. ReleaseGen reads expanded properties and never passes switches itself. | Manual action required |
| `[msbuild].build_debug` | Set `build.debug` to the source boolean. `true` adds a Debug publish pass after the Release pass per (target, rid); `false` keeps the Release-only pass and adds no Debug publish. Debug output is publish binaries only under `release/debug/<rid>/<project-name>/`, with no archives and no Debug packaging. | Mapped |
| `[msbuild].configuration_debug` (value `Debug`) | No separate Manifest key; the Debug pass uses the fixed name `Debug` through `build.debug: true`. | Mapped |
| `[msbuild].configuration_debug` (custom name) | The Manifest has no configuration-name key. Keep the custom configuration in the repo's own build tooling and flag the required manual action in the migration report. | Manual action required |
| `[test]` section absent (dotnet-releaser default) | `test.projects` naming the discovered test projects (e.g. names ending `.Tests` / `.Test`). dotnet-releaser defaults `enable` and `run_tests` to `true`, so it tests even with no `[test]` section; declare the section to preserve that, which arms the test gate. When no test projects are discovered, omit the section (dotnet-releaser would run none either). | Mapped |
| `[test].enable = true` / `run_tests = true` | `test.projects` naming the test projects (e.g. names ending `.Tests` / `.Test`). Declaring this section arms the test gate. | Mapped |
| `[test].run_tests = false` | Omit the `test` section. The Release-config test pass is off, so the test gate is not armed and passes with a warning; any remaining debug or custom runs map per the `run_tests_for_debug` / `[[test.runs]]` row. | Mapped |
| `[test].enable = false` | Omit the `test` section; the gate passes by default with a warning. | Mapped |
| `[test].run_tests_for_debug`, `[[test.runs]]` (custom configurations/settings/envs) | One Release-configuration test pass exists; the test stage and test gate stay single-configuration. Multi-config or filtered runs belong in the repo's own `dotnet test` tooling, not the Manifest. A Debug test pass is a named follow-up in `TODO.md`. | No ReleaseGen equivalent |
| `[coverage]` (all keys, badge-to-gist) | ReleaseGen has no coverage stage; keep coverage in the repo's `dotnet test` setup (e.g. coverlet.collector) if wanted. | No ReleaseGen equivalent |
| `[github]` `user`, `repo`, `base`, `version_prefix`, `branches` | ReleaseGen does not create releases, changelogs, or tags, and git tags do not drive versions; the `<Version>` property in each packable `.csproj` is authoritative. | No ReleaseGen equivalent |
| `[[pack]]` `rid` values (union across packs, ignoring `publish = false` packs) | `build.runtimeIdentifiers` (keep every declared RID; a `rhel-x64` RID commonly maps to `linux-x64`, so preserve it as declared and let Manifest validation arbitrate). The list is global; the build stage publishes every target once per RID in it, so a RID cannot be scoped to one target. | Mapped |
| `[[pack]]` `kinds = ["zip"]` / `["tar"]` identical across every pack | The target's `archiveFormats` includes `zip` / `tar.gz` (dotnet-releaser's `tar` means tar.gz; `tar.xz` is not offered by dotnet-releaser, so do not introduce it). Declare `archiveFormats` only when one format set covers every RID of the build. | Mapped |
| `[[pack]]` `kinds` that differ per RID (e.g. `win-x64` → zip, `linux-x64` → tar) | A RID-keyed `archiveFormats` object, for example `{"win-x64": "zip", "linux-x64": "tar.gz"}`. Each key must spell an exact RID in `build.runtimeIdentifiers`; map values use the string-or-list rule of the flat spelling. A declared RID missing from the map falls back to the absent-key RID OS family defaults. dotnet-releaser's `tar` means `tar.gz`, so a format outside a RID's default set no longer needs a workaround. | Mapped |
| `[[pack]]` `kinds = ["deb"]`, `["rpm"]` | ReleaseGen has no deb/rpm packaging. Suggested next action: distribute via NuGet (`tool-package`), zip/tar.gz archives, or both, or keep deb/rpm production out-of-band. | No ReleaseGen equivalent |
| `[[pack]]` `renamer` (name expressible with `{project}` / `{rid}`) | Map the custom stem to `targets[].archiveName`. Its tokens are `{project}` for the project file name without its extension and `{rid}` for the runtime identifier; the resolved archive format supplies the extension. | Mapped |
| `[[pack]]` `renamer` (other naming rules) | Requirements the two tokens cannot express have no Manifest key. Keep that naming in the repo's own tooling and flag it as a manual action in the migration report. | Manual action required |
| `[[pack]]` `publish = false` | Contributes nothing to the Manifest (no RIDs, no formats). | Mapped |
| Global `profile = "default"` | Expand dotnet-releaser's documented default packs first, then apply the rows above: `win-x64`+`win-arm64` → zip; `linux-x64`+`linux-arm64` → tar (+ deb = no equivalent); `rhel-x64` → tar (+ rpm = no equivalent); `osx-x64`+`osx-arm64` → tar. The formats differ per RID OS family, so use the RID-keyed `archiveFormats` map (per the per-RID row above) instead of declaring a union; the `deb` and `rpm` entries still need the no-equivalent handling below. | Manual action required |
| Global `profile = "custom"` | No default expansion; map only the explicitly declared `[[pack]]` entries. | Mapped |
| Global `artifacts_folder` | Stages read and write only under `<cwd>/release/`. | Mapped (fixed) |
| `[nuget].source` | `publish.sources` (the source URL; omit/empty → nuget.org default). | Mapped |
| `[nuget].publish = false` (key defaults to true) | There is no manifest key for this. `publish.sources` maps the source URL only and never turns the push off. ReleaseGen always adds a publish stage for package-kind targets, so `releasegen run` publishes unconditionally (strict parse would reject an invented enable key). Preserve `publish = false` by keeping packaging and publishing as separate stage invocations (`releasegen build` / `releasegen package`, omitting `releasegen publish`) instead of the chained run, or by an explicit CI guard before any `releasegen run`. | Manual action required |
| `[nuget].trusted_publishing`, `user`, token-service/audience keys | No manifest key holds API keys; they go through `NUGET_API_KEY` or `--api-key`, never the Manifest. In CI prefer a short-lived key from the OIDC token exchange (see SKILL.md Gotchas). | Mapped (key handling) |
| `[brew]` (Homebrew tap/formula) | Nothing. Suggested next action: publish a Homebrew tap out-of-band or drop it. | No ReleaseGen equivalent |
| `[scoop]` (Scoop bucket/manifest) | Nothing. Suggested next action: publish a Scoop bucket out-of-band or drop it. | No ReleaseGen equivalent |
| `[changelog]` | ReleaseGen has no changelog generation or GitHub release notes. | No ReleaseGen equivalent |
| `[service]`, `[service.systemd]` (service packaging) | ReleaseGen has no service packaging; deb/rpm packaging has no equivalent either. | No ReleaseGen equivalent |
| `[[deb.depends]]`, `[[rpm.depends]]` | Nothing (it depends on the deb/rpm rows above). | No ReleaseGen equivalent |

## CI command mapping → releasegen invocations

| dotnet-releaser CLI use | releasegen equivalent |
|---|---|
| `dotnet tool install --global dotnet-releaser` (or `-g`) | `dotnet tool install -g ReleaseGen` (long form `--global`); the skill never runs it itself and only points the user at it |
| `dotnet-releaser new [--project <p>]` | `releasegen init` (non-interactive detection; `--interactive` exists but needs a console on stdin) |
| `dotnet-releaser build <toml> [--force]` | `releasegen build` (run from the directory containing the Manifest; `--force` has no equivalent because the build stage manages its `release/` output itself) |
| `dotnet-releaser publish <toml> [--force-upload]` | `releasegen run` (chains build, package, and publish; whether it matches the original's `--force-upload` idempotency is out of scope) |
| `dotnet-releaser run <toml>` (GitHub-Action auto mode) | `releasegen run` (the chained run; branch/tag-conditional behavior needs CI-level conditions, see below) |
| `dotnet-releaser changelog …` | No equivalent; flag the invocation line, add the manual-action comment, and do not rewrite |
| `--github-token`, `--nuget-token`, `--github-token-extra` | ReleaseGen has no equivalent flags; the NuGet key goes to `NUGET_API_KEY`/`--api-key` per the gotcha, and GitHub upload needs no token because ReleaseGen does not upload to GitHub |
| `permissions: id-token: write` (NuGet trusted publishing) | Keep the permission key when the OIDC short-lived key exchange is still used for the NuGet push |
| `permissions: contents: write` (release/changelog/asset upload) | No longer required by the migrated release command; leave existing permissions edits to the user unless they ask |

## Flagging rules (applied during CI rewrite, SKILL.md Step 7)

- Rewrite an invocation line only when a `releasegen` equivalent exists in the CI
  command mapping above.
- Any invocation whose behavior depends on a `No ReleaseGen equivalent` row keeps
  its line unchanged, gains the
  `# MIGRATION: manual action pending (see releasegen-migration-report.md)`
  comment, and is logged under the report's `Manual action required` heading.
- `dotnet-releaser run` (GitHub-Action auto mode) decides publish vs
  build-only from the GitHub event inside the tool; `releasegen run` publishes
  whenever CI invokes it. Before rewriting such a line, require CI conditions
  (workflow event filters or step/job conditions) that keep package and publish
  off ordinary branch pushes and on version-tag pushes, or split the
  invocations so branch pushes run `releasegen build` and version-tag pushes
  run `releasegen run` (or, in stage order, `releasegen build` then
  `releasegen package` plus `releasegen publish`, since the build stage produces
  the release archives that package and publish do not).
  When neither can be applied without restructuring the workflow beyond its
  invocation lines, leave the invocation unchanged, add the
  `# MIGRATION: manual action pending (see releasegen-migration-report.md)`
  comment, and record the required tag-only publish condition under the
  report's `Manual action required` heading.
