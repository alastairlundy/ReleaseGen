# Decision Ledger — ReleaseGen dotnet-releaser parity

### [D001] - session goal

- **Driver**: Decide, feature by feature, whether ReleaseGen should adopt the capabilities dotnet-releaser has that ReleaseGen lacks before any implementation work is planned.
- **Resolved Answer**: "Identify features dotnet-releaser supports that ReleaseGen doesn't and interview me about whether to adopt each. No actual implementation will occur in this session. I just want to decide on what features to implement at a later date and document them in the TODO.md file." / "Yes. and README non goals be considered candidates alongside other gaps"
- **Normalized Requirement**: `TODO.md` shall record, for each identified dotnet-releaser feature gap, whether ReleaseGen adopts it for future implementation, declines it, or defers the decision; no feature work is implemented this session.
- **Constraints**: `track: concept-only`; no implementation in this session; README non-goals (changelog/release-notes generation, coverage checking, artifact uploading, OIDC token brokering) are candidates alongside the other gaps; `TODO.md` is the documentation target; existing `TODO.md` open items are not treated as locked; no spec or existing decision ledger was supplied.

### [D002] - coverage reporting

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not provide coverage collection, reporting, or coverlet configuration; coverage remains in repository test tooling.
- **Constraints**: Retain the README non-goal; add no `[coverage]`-equivalent Manifest keys or stage; no implementation this session.

### [D003] - debug test pass

- **Driver**: None.
- **Resolved Answer**: "Adopt and make it opt in."
- **Normalized Requirement**: ReleaseGen shall gain an opt-in Debug-configuration test pass that defaults off, while the existing Release test pass remains the default and the test gate's standard pass.
- **Constraints**: Default off; when off, the Release test pass and gate behavior are unchanged; a future Manifest key governs the opt-in; implementation is deferred to a later date; no implementation this session.

### [D004] - custom test runs

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen shall support custom test runs with per-run configuration, settings file, arguments, MSBuild properties, and environment variables, executed by the test stage and counted by the test gate.
- **Constraints**: Scope matches dotnet-releaser's `[[test.runs]]` surface (optional name, config, settings, args, MSBuild properties, env vars); these runs are no longer delegated to repository tooling; Manifest shape, validation, ordering, and fail-fast semantics are implementation-time details; no implementation this session.

### [D005] - coverage badge publishing

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not publish coverage badges to GitHub Gists or any other badge host; coverage badge publishing stays out of scope.
- **Constraints**: Depends on the declined coverage reporting decision (D002); retains the README non-goal; no implementation this session.

### [D006] - changelog and release-notes generation

- **Driver**: None.
- **Resolved Answer**: "Adopt as an optional feature but preferably without tying it to GitHub specifically and preferably enabling git host agnostic support." / "Host agnostic core from (b) initially but with the pluggable host metadata providers to be added at a later date." / "(a)"
- **Normalized Requirement**: ReleaseGen shall offer an optional git-host-agnostic changelog/release-notes generator that initially derives content from local git history and manual changelog files with no host API calls, writes local output only, and leaves a seam for pluggable host metadata providers to be added later.
- **Constraints**: Optional (opt-in); initially host-agnostic local sources only (git history and manual changelog files); no host API calls in the initial scope; pluggable host metadata providers (GitHub, GitLab, etc.) are deferred to a later date with the host-agnostic core as the fallback default; local artifact output only, no Git-host publishing; no implementation this session.

### [D007] - GitHub release publishing and asset upload

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not create or update GitHub releases or drafts, manage GitHub tags, upload release assets, or handle GitHub release tokens; release-relevant output remains local for other tooling to deliver.
- **Constraints**: Retains the README "not an artifact uploader" non-goal; release-notes/changelog delivery stays outside ReleaseGen; no implementation this session.

### [D008] - trusted-publishing OIDC token exchange

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not perform OIDC token exchange, token refresh, or acquire NuGet API keys; CI supplies the key through `NUGET_API_KEY` or `--api-key`.
- **Constraints**: Retains the README "not a token broker" non-goal; trusted-publishing procedure stays CI-side; no implementation this session.

### [D009] - arbitrary MSBuild properties in the Manifest

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not accept arbitrary MSBuild property values in the Manifest; only the preset and existing fixed override keys are manifest-controlled, with other properties defined in project files.
- **Constraints**: Project files remain authoritative and are evaluated expanded; strict Manifest schema stays unchanged; no implementation this session.

### [D010] - custom MSBuild configuration names

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen shall accept manifest-configured MSBuild configuration names, defaulting to `Release` for the main configuration and `Debug` for the opt-in debug configuration, instead of hard-coding those names across the stages.
- **Constraints**: `Release` and `Debug` remain the defaults; custom names are opt-in; the main configuration governs the build, test, packaging, and test-gate runs, and the debug configuration governs the opt-in Debug passes; how custom configuration names affect `release/` handoff paths and the Debug output path is an implementation-time detail; no implementation this session.

### [D011] - solution files as target inputs

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not accept solution files as Manifest target inputs; targets remain explicit per-project entries, with solutions expanded into per-project targets by `init`/migration tooling.
- **Constraints**: Keeps each target's project, artifact kinds, and archive settings unambiguous; no implementation this session.

### [D012] - deb and rpm packages

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen shall produce Debian `.deb` and RPM packages for Linux targets as first-class package outputs.
- **Constraints**: Package metadata and dependency lists and systemd service packaging are separate decisions; Manifest representation (new artifact kinds or a per-target key), validation, and production mechanics are implementation-time details; no implementation this session.

### [D013] - Homebrew tap publishing

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not create or publish Homebrew tap repositories or formulas.
- **Constraints**: Retains local-only `release/` output and the NuGet-only network destination; adds no Git-host publishing machinery; no implementation this session.

### [D014] - Linux package metadata and dependency lists

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen shall provide strict Manifest schema for Linux package metadata (package name, maintainer, description) and deb/rpm dependency lists, used when producing deb and rpm packages.
- **Constraints**: Companion to adopted deb/rpm production (D012); strict validation with errors naming target/field/fix; Manifest JSON context updated; exact key shapes are implementation-time details; no implementation this session.

### [D015] - systemd service packaging

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen shall support systemd service packaging into deb and rpm packages, including service arguments, user, user creation, and unit sections/overrides.
- **Constraints**: Landed as a follow-up branch after deb/rpm (D012), separate per CONTRIBUTING's one-feature-per-branch rule; exact Manifest schema and unit-generation details are implementation-time; no implementation this session.

### [D016] - Scoop bucket publishing

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not create or publish Scoop buckets or manifests.
- **Constraints**: Same Git-host publishing machinery gap and artifact-uploader non-goal as Homebrew (D013); no implementation this session.

### [D017] - extra executables from a second project

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen shall support packing extra executables produced by a second project into a target's release, backed by a manifest shape for extra projects and cross-project publish orchestration.
- **Constraints**: Retained as a ReleaseGen-specific enhancement, not a dotnet-releaser parity gap; the two stated blockers remain (a Target archives one project's publish output as a whole; no cross-project publish orchestration exists); exact manifest shape and publish ordering are implementation-time; no implementation this session.

### [D018] - glob patterns in `extraFiles`

- **Driver**: None.
- **Resolved Answer**: "Drop it and remove it from TODO.md"
- **Normalized Requirement**: Glob patterns in `extraFiles` are out of scope and removed from `TODO.md`; `extraFiles` continues to accept explicit source paths only.
- **Constraints**: Not a dotnet-releaser feature; was a ReleaseGen-specific enhancement; removed from `TODO.md` this session; no implementation this session.

### [D019] - regex archive renamers

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not add regex-based archive renamers; archive naming remains the `{project}`/`{rid}` token template in `archiveName`.
- **Constraints**: Retains the migration mapping's manual-action classification for non-token naming rules; no implementation this session.

### [D020] - expanded session goal

- **Driver**: Capture deliberate differences and declined features in a durable comparison so future planning and consumers can see where the two tools diverge.
- **Resolved Answer**: "Also let's create a FEATURE_COMPARISON.md or similar to document deliberate differences/declined features, and track features across ReleaseGen and dotnet-releaser."
- **Normalized Requirement**: The session shall also produce a feature-comparison document covering features across both ReleaseGen and dotnet-releaser, recording existing capabilities, deliberate differences, adopted future features, and declined features.
- **Constraints**: `Supersedes: D001`; retains D001's `TODO.md` decision-documentation goal and all prior constraints; adds the comparison-document deliverable; filename and structure will be confirmed separately; no implementation this session.

### [D021] - comparison document filename and location

- **Driver**: None.
- **Resolved Answer**: "(a)"
- **Normalized Requirement**: The comparison document shall live at repository root `FEATURE_COMPARISON.md`.
- **Constraints**: Use exactly that filename at the root; no `docs/` alternative.

### [D022] - comparison document content and structure

- **Driver**: None.
- **Resolved Answer**: "(a)"
- **Normalized Requirement**: `FEATURE_COMPARISON.md` shall present one two-way capability matrix grouped by feature area (Build, Test, Packaging, Publishing/Release automation, Manifest/Configuration), with columns for capability, dotnet-releaser support, ReleaseGen support, status, and notes; statuses cover existing capabilities, ReleaseGen-only capabilities, adopted-for-future, declined, and deliberate differences.
- **Constraints**: Deliberate differences and declined features appear in the status and notes; no decision-ledger IDs or filenames appear in the document; exact row wording is implementation-time.

### [D023] - comparison document discoverability links

- **Driver**: None.
- **Resolved Answer**: "(a)"
- **Normalized Requirement**: `FEATURE_COMPARISON.md` shall be linked from both `README.md` and `docs/README.md` documentation indexes.
- **Constraints**: Add the links in the documentation lists; do not alter unrelated documentation content.

### [D024] - Manifest publish opt-outs

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen's Manifest shall support strict opt-outs from publishing, covering the equivalent of a global NuGet publish disable and per-target or per-pack publish exclusion while still building and packaging.
- **Constraints**: Strict Manifest schema and validation apply; exact key shape and interaction with stage commands are implementation-time details; no implementation this session.

### [D025] - build-only app-package skip

- **Driver**: None.
- **Resolved Answer**: "Yes"
- **Normalized Requirement**: ReleaseGen shall provide an opt-in build-only switch that skips archive and application-package creation while still producing the release binaries; default behavior remains unchanged.
- **Constraints**: Exact switch form (for example a CLI flag) is an implementation-time detail; no implementation this session.

### [D026] - custom artifacts folder

- **Driver**: None.
- **Resolved Answer**: "Adopt"
- **Normalized Requirement**: ReleaseGen shall allow configuring the output artifacts folder instead of fixing it at `<cwd>/release/`; separately invoked stages shall honor the configured location, and `release/` remains the default when unset.
- **Constraints**: Stage handoff contract and documentation must be updated to use the configured root; exact Manifest/CLI key shape is implementation-time; no implementation this session.

### [D027] - GitHub-event-aware `run` and NuGet draft publishing

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not implement GitHub-event-aware `run` dispatch or NuGet draft package publishing from branches; `releasegen run` remains deterministic and event-agnostic, with branch and tag handling left to CI workflow conditions.
- **Constraints**: GitHub release publishing and asset upload were declined separately (D007); no implementation this session.

### [D028] - default packaging profile expansion

- **Driver**: None.
- **Resolved Answer**: "Decline"
- **Normalized Requirement**: ReleaseGen shall not add an implicit default packaging profile; runtime identifiers, artifact kinds, and archive formats remain explicit in the Manifest, with `init` and documentation supplying common defaults.
- **Constraints**: Strict explicit Manifest retained; no implementation this session.

### [D029] - `TODO.md` recording format

- **Driver**: None.
- **Resolved Answer**: "(a)"
- **Normalized Requirement**: `TODO.md` shall use the open-work shape: actionable checkboxes grouped under feature-area headings for adopted future work, a `Declined` section listing declined features with reasons, a `Deferred` section if any deferred work exists, and the existing resolved notes preserved.
- **Constraints**: The custom artifacts folder entry explicitly states that `<cwd>/release/` remains the default output root and the configurable folder is an opt-in override; no decision-ledger IDs or ledger filenames appear in `TODO.md`; no implementation this session.

<!-- next-d: D030 -->
<!-- next-t: T001 -->
