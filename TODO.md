# TODO

Work items adopted from the dotnet-releaser feature-parity review, plus related ReleaseGen changes. Each item is a separate branch per CONTRIBUTING.md (one major change or feature per branch). Adopted features are open checkboxes; declined features are recorded below with their reasons.

## Build stage

- [ ] **Custom MSBuild configuration names.** Accept manifest-configured MSBuild configuration names instead of hard-coding them across the stages. Default to `Release` for the main configuration and `Debug` for the opt-in debug configuration. Wire the new fields into `ManifestJsonContext` and strict `ManifestLoader` validation. The main configuration governs build, test, packaging, and test-gate runs; the debug configuration governs the opt-in Debug passes. How custom names affect `release/` handoff and Debug output paths is part of the design.
- [ ] **Build-only app-package skip.** Add an opt-in build-only switch that skips archive and application-package creation while still producing the release binaries. Default behavior stays unchanged.
- [ ] **Custom artifacts folder.** Allow configuring the output artifacts folder instead of fixing it at `<cwd>/release/`, with separately invoked stages honoring the configured root. `<cwd>/release/` remains the default output root and the configurable folder is an opt-in override, so existing runs and the stage handoff contract are unchanged when no custom folder is configured. Update the stage handoff contract and docs for the configured root.

## Test stage

- [ ] **Debug test pass.** Add an opt-in Debug-configuration test pass covering dotnet-releaser's `run_tests_for_debug`. It defaults off; the existing Release test pass remains the default and the test gate's standard pass.
- [ ] **Custom test runs.** Support custom test runs equivalent to dotnet-releaser's `[[test.runs]]`: per-run configuration, settings file, arguments, MSBuild properties, and environment variables. The test stage executes them and the test gate counts them. Manifest shape, validation, ordering, and fail-fast semantics are design details for implementation.

## Packaging formats

- [ ] **deb and rpm packages.** Add a manifest representation for Linux distro packages: a new kind (for example `deb-package` and `rpm-package`) or a per-target key. Wire the new field into `ManifestJsonContext` and add strict validation in `ManifestLoader` that names the target, the field, and the fix, per the manifest-field rule in AGENTS.md. dotnet-releaser produces deb and rpm packages; ReleaseGen has no equivalent today.
- [ ] **Linux package metadata and dependency lists.** The Manifest has no section for package metadata. Add schema fields for the package name, maintainer, description, and the deb/rpm dependency lists (dotnet-releaser's `[[deb.depends]]` and `[[rpm.depends]]`). This is new schema, so it needs the same `ManifestJsonContext` and `ManifestLoader` treatment as any new field.
- [ ] **systemd service packaging.** dotnet-releaser's `[service.systemd]` section writes service files into deb and rpm packages. Ship this as a follow-up branch after the deb/rpm work, including service arguments, user, user creation, and unit sections/overrides.

## Binary formats and archives

- [ ] **Optional version token for `archiveName`.** Add an optional version token (for example `{version}`) to the `archiveName` template so archive stems can include the project version. Keep existing token behavior and the `{project}-{rid}` default unchanged when the token is omitted. Validate the token under the existing template rules and document it in the manifest schema.
- [ ] **Extra executables from a second project.** A ReleaseGen-specific feature: pack extra executables produced by a second project into a target's release. Two blockers remain: a ReleaseGen Target archives one project's publish output as a whole, and ReleaseGen has no cross-project publish orchestration. The work needs a manifest shape for extra projects and a build stage that publishes them before archiving.

## Publishing

- [ ] **Manifest publish opt-outs.** Add strict Manifest keys to opt out of publishing: the equivalent of a global NuGet publish disable and per-target or per-pack publish exclusion, while still building and packaging. Exact key shape and interaction with stage commands are design details.
- [ ] **Configurable NuGet push request timeout.** Allow configuring the `dotnet nuget push` request timeout explicitly and pass it to the push command, separately from the publish Stage's child-process timeout. Define how it composes with `publish.timeout` and document the Manifest and CLI surface.

## Changelog

- [ ] **Changelog and release-notes generation.** Add an optional, git-host-agnostic changelog/release-notes generator. Initially derive content from local git history and manual changelog files with no host API calls, and write local output only (no Git-host publishing). Design an extension point for pluggable host metadata providers to be added later.

## Deferred

- **Changelog host metadata providers.** Deferred to a later date: add pluggable Git-host metadata providers (GitHub, GitLab, etc.) after the host-agnostic changelog core lands. Fallback default until then: local git history and manual changelog files only.

## Declined

- **Coverage collection and reporting.** ReleaseGen is not a test coverage checker; coverage stays in repository `dotnet test` tooling.
- **Coverage badge publishing to GitHub Gist.** Depends on the declined coverage feature and adds a GitHub Gist upload path outside ReleaseGen's scope.
- **GitHub release publishing and asset upload.** ReleaseGen is not an artifact uploader and its only network destination is NuGet publishing; no GitHub releases, drafts, tags, release assets, or GitHub tokens.
- **In-tool NuGet trusted-publishing OIDC token exchange.** ReleaseGen is not a token broker; CI obtains the short-lived key and exports `NUGET_API_KEY` before invoking ReleaseGen.
- **Arbitrary MSBuild properties in the Manifest.** Project files remain authoritative and are evaluated expanded; the strict Manifest keeps only the preset and fixed override keys.
- **Solution files as target inputs.** Targets stay explicit per-project entries; solutions expand to per-project targets through `init` and migration tooling.
- **Homebrew tap publishing.** Requires Git-host publishing machinery ReleaseGen does not have; falls outside the artifact-uploader boundary.
- **Scoop bucket publishing.** Same Git-host publishing machinery gap and artifact-uploader boundary as Homebrew.
- **Regex archive renamers.** Archive naming stays with the `{project}` and `{rid}` token template in `archiveName`; other naming rules remain repository tooling.
- **GitHub-event-aware `run` behavior and NuGet draft publishing.** `releasegen run` stays deterministic and event-agnostic; branch and tag dispatch belongs to CI workflow conditions.
- **Default packaging profile expansion.** The Manifest stays explicit; `init` and documentation supply common defaults instead of an implicit profile layer.
