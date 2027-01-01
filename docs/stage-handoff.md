# Stage handoff contract

This contract is the artifact-location story behind separately invocable stage commands and the two-job trusted-publishing CI procedure. It is referenced by the chained run (`releasegen run`), which writes the identical tree in one process.

## The invocation-directory rule

Every stage:

- discovers `releasegen.json` by walking up from the **current directory** to the repository root, and
- reads and writes its artifacts under `<current directory>/release/` (local output only; nothing uploads from the build, test, or packaging stages).

Separately invoked stages therefore hand artifacts to each other by running from the same directory. A pipeline that splits stages across processes or jobs must either keep the working directory or move the `release/` tree intact between them, preserving the layout below.

## Per-stage inputs and outputs

| Stage | Inputs | Outputs (under the invocation directory) |
|-------|--------|------------------------------------------|
| `init` | None; `--preset` seeds the manifest. Not part of the chained run. | `releasegen.json` in the current directory. |
| `build` | Manifest targets and build section; `--preset` overrides `build.preset` per invocation. | `release/<rid>/<project-name>/` holds one target's Release publish binaries for that RID; `release/<project-name>-<rid>.zip` (or `.tar.gz`/`.tar.xz`) sits beside the per-RID folders for executables-kind targets. The default archive stem is `<project-name>-<rid>`; a target's `archiveName` overrides it, using the resolved custom stem for the archive path. One archive per format the target resolves for that RID (absent `archiveFormats` resolves per RID OS family: zip for Windows-family and portable `any-*` RIDs, zip plus tar.gz for Unix-based RIDs). A RID-map form names exact RIDs; declared RIDs missing from it use those defaults. Package-kind-only targets produce no archives. When `build.debug` is true, a second publish writes Debug binaries to `release/debug/<rid>/<project-name>/` with no archives. |
| `test` | The manifest's test section projects, or the current directory when none are listed. | None on disk. The test gate outcome is in-process state: a separately invoked `publish` consults the gate by running the test stage itself. |
| `package` | Each target's declared package kinds. | `release/packages/lib/<project-name>/*.nupkg` for `lib-package`, `release/packages/tool/<project-name>/*.nupkg` for `tool-package`, plus any `.snupkg` pack emits beside them. The `executables` kind is the build stage's product and produces no package. |
| `publish` | The `.nupkg` files under `release/packages/…` (the packaging stage's output), the manifest's `publish.sources` or the nuget.org default, and the API key from `--api-key` or the `NUGET_API_KEY` environment variable, delivered to the spawned push in its environment on SDKs from 10.0.300, as a `--api-key` argument on older ones. | None on disk. Push results are textual. The push list is collected from the artifact tree before the first push, so `publish` needs the tree present, not the stages re-run. |

The `release/debug/` subtree carries Debug publish binaries only. No archive or package is written under it. The packaging stage packs from source, and the publish stage reads `release/packages/…`, so no later stage consumes the debug subtree. A build run with `build.debug` absent or `false` removes the Debug output folder for each (target, rid) it publishes. Debug output for a pair the run does not publish stays in the tree.

## One archive per declared format, per (target, rid)

A (target, rid) pair hands off a **set** of archives, not a single file: each resolved format writes its own file beside the per-RID folders, so a consumer of the tree reads them all.

| Format | Written by | Reachable for |
|--------|-----------|---------------|
| `zip` | `System.IO.Compression.ZipFile` (in-box) | every RID OS family; the default for Windows-family and portable `any-*` RIDs |
| `tar.gz` | `System.Formats.Tar` + `GZipStream` (in-box) | every RID OS family; part of the Unix-based RID default |
| `tar.xz` | `System.Formats.Tar` staged through the system `xz` binary | Unix-based RIDs only, opt-in |

`tar.xz` is the one format that adds an environment dependency to the build stage: the machine
running it needs `xz` on PATH, because the compression is that binary's rather than a managed
stream. When `xz` is missing, the stage fails before producing anything and names the tool:

```
error: build: cannot create archive '<release>/<project-name>-<rid>.tar.xz': the 'xz' binary was not found on PATH. Install xz (for example 'apt-get install xz-utils', 'brew install xz', or 'pacman -S xz') to produce 'tar.xz' archives, or declare 'zip' or 'tar.gz' instead.
```

An `xz` run that exits nonzero fails in the same shape, naming the tool and its exit code, and neither failure leaves a staging file or a partial archive in the tree. A pipeline that moves the `release/` tree between jobs (below) therefore needs `xz` on whichever job declares `tar.xz`; jobs that never declare it are unaffected.

## Stage order and the test gate

The stages form one pipeline in manifest order: `build` → `test` → `packaging` → `publish` (the packaging stage runs through the `package` command). The packaging stage depends only on the manifest (it packs from source), not on `build` output; `publish` depends only on the package tree. The test gate blocks `publish` when the manifest declares a test section and the test stage exits nonzero; a manifest with no test section publishes with a warning. `run` aborts at the first failed stage, so a failed test stage stops the chain before `publish`.

## Two-job CI procedure

NuGet's trusted-publishing posture puts credential acquisition with the CI platform, not the release tool; ReleaseGen performs no OIDC token acquisition. The safe pattern is two jobs:

1. **Job 1, build through packaging**: check out the repository and run `releasegen run`'s stages up to packaging (`releasegen build`, `releasegen test`, `releasegen package`), then upload the `release/` tree as a pipeline artifact.
2. **Job 2, publish**: download the `release/` tree into the same directory layout, exchange the CI credentials for a fresh short-lived nuget.org key (valid about one hour), deliver it through the `NUGET_API_KEY` environment channel, and run `releasegen publish`. When the manifest declares a test section, this consults the test gate by running the test stage in the publish job, so the gate holds even across the job boundary.

Trusted publishing is preferred in CI; the API key path documented above remains the local and manual route.

**Per-OS build matrices.** NativeAOT compiles release binaries only for the runner's own OS family; a manifest whose `runtimeIdentifiers` span `win-*`, `linux-*`, and `osx-*` with the `aot` preset needs one build job per OS family. Each job runs the build stage once with `--rids` carrying its own subset (Windows runner for `win-*`, Linux runner for `linux-*`, macOS runner for `osx-*`) and uploads its `release/` tree as its own pipeline artifact; the publish job downloads each job's tree into the same layout, merges them into one `release/` tree (archive and artifact paths are unique per target and RID, so the trees cannot collide), and continues as above. The `test` and `packaging` stages are RID-independent. Run each once, on one matrix job. The gate and artifact-location story above are unchanged: only the build stage splits, and it stays the only stage that cannot cross OS families.

## What is not part of the contract

- In-process state (`StageContext`) is never shared across processes; only the `release/` tree and `releasegen.json` cross process boundaries.
- No stage uploads build binaries or archives anywhere; the only network destination in v1 is the publish stage's NuGet source.