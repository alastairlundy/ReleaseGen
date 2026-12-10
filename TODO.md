# TODO

Work items for reaching dotnet-releaser parity on packaging formats, binary formats, and archive naming. Each item is a separate branch per CONTRIBUTING.md (one major change or feature per branch).

## Build stage

- [x] **Debug-configuration builds (resolved).** `build.debug` opts into a Debug publish pass after the Release pass, per (target, rid), with the configuration name fixed as `Debug`. Debug writes binaries only to `release/debug/<rid>/<project-name>/`; archives and packages stay Release-only, and the stage handoff is unchanged. The manifest schema, command reference, stage handoff contract, and migration mapping describe the flag. The test stage stays single-configuration (Release), with the Debug test pass tracked below.
- [ ] **Debug test pass.** Add an opt-in Debug-configuration test pass to cover dotnet-releaser's `run_tests_for_debug` and custom `[[test.runs]]` entries. The test stage and test gate stay single-configuration (Release) until this lands; multi-config and filtered runs stay in the repo's own `dotnet test` tooling.

## Packaging formats

- [ ] **deb and rpm packages.** Add a manifest representation for Linux distro packages: a new kind (for example `deb-package` and `rpm-package`) or a per-target key. Wire the new field into `ManifestJsonContext` and add strict validation in `ManifestLoader` that names the target, the field, and the fix, per the manifest-field rule in AGENTS.md. dotnet-releaser produces deb and rpm packages; ReleaseGen has no equivalent today.
- [ ] **Package metadata model.** The Manifest has no section for package metadata. Add schema surface for the package name, maintainer, and description, and a home for the deb/rpm dependency lists (dotnet-releaser's `[[deb.depends]]` and `[[rpm.depends]]`). This is new schema, not a flag, so it needs the same `ManifestJsonContext` and `ManifestLoader` treatment as any new field.
- [ ] **systemd service packaging.** dotnet-releaser's `[service.systemd]` section writes service files into deb and rpm packages. Without it, deb/rpm support only covers non-service apps. Decide whether to ship this with the deb/rpm work or as a follow-up.
- [ ] **Homebrew tap publishing.** dotnet-releaser creates and publishes a tap (`user_or_org/homebrew-<app>`) with a formula for each tar archive. ReleaseGen would need git publishing machinery, which it does not have today; it writes to `release/` and uploads nothing.
- [ ] **Scoop bucket publishing.** dotnet-releaser's `[scoop]` section publishes a Scoop bucket manifest. It has the same machinery gap as the Homebrew tap.

## Binary formats and archives

- [ ] **Configurable archive naming and extra-file packing.** Archive names are fixed today (`<project-name>-<rid>.<fmt>`), so dotnet-releaser's `[[pack]] renamer` has no counterpart. dotnet-releaser can also pack extra files or extra executables into one package; a ReleaseGen Target archives one project's publish output as a whole, and the Manifest has no mechanism for adding extra files.
- [ ] **Glob patterns in `extraFiles`.** `extraFiles` takes explicit source paths. Add path patterns so one entry can pack a group of files, with parse-time rules for unsupported characters and a build-time expansion that fails when a pattern matches no file. Keep the destination and collision checks that the explicit form applies.
- [ ] **Extra executables from a second project.** dotnet-releaser packs binaries from more than one project into one package. Two blockers shape this work: a ReleaseGen Target archives one project's publish output as a whole, and ReleaseGen has no cross-project publish orchestration. Both a manifest shape for extra projects and a build stage that publishes them before archiving are needed.
