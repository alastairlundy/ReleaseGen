# TODO

Work items for reaching dotnet-releaser parity on packaging formats, binary formats, and archive naming. Each item is a separate branch per CONTRIBUTING.md (one major change or feature per branch).

## Build stage

- [ ] **Debug-configuration builds.** The build stage publishes only the Release configuration (`docs/commands.md`), and the migration mapping marks dotnet-releaser's `build_debug` and `[[test.runs]]` rows as no ReleaseGen equivalent. Nothing rules this out permanently: the README's "What ReleaseGen isn't" list does not name debug builds. Decide whether to support a debug configuration pass or write the feature off in the README list.

## Packaging formats

- [ ] **deb and rpm packages.** Add a manifest representation for Linux distro packages: a new kind (for example `deb-package` and `rpm-package`) or a per-target key. Wire the new field into `ManifestJsonContext` and add strict validation in `ManifestLoader` that names the target, the field, and the fix, per the manifest-field rule in AGENTS.md. dotnet-releaser produces deb and rpm packages; ReleaseGen has no equivalent today.
- [ ] **Package metadata model.** The Manifest has no section for package metadata. Add schema surface for the package name, maintainer, and description, and a home for the deb/rpm dependency lists (dotnet-releaser's `[[deb.depends]]` and `[[rpm.depends]]`). This is new schema, not a flag, so it needs the same `ManifestJsonContext` and `ManifestLoader` treatment as any new field.
- [ ] **systemd service packaging.** dotnet-releaser's `[service.systemd]` section writes service files into deb and rpm packages. Without it, deb/rpm support only covers non-service apps. Decide whether to ship this with the deb/rpm work or as a follow-up.
- [ ] **Homebrew tap publishing.** dotnet-releaser creates and publishes a tap (`user_or_org/homebrew-<app>`) with a formula for each tar archive. ReleaseGen would need git publishing machinery, which it does not have today; it writes to `release/` and uploads nothing.
- [ ] **Scoop bucket publishing.** dotnet-releaser's `[scoop]` section publishes a Scoop bucket manifest. It has the same machinery gap as the Homebrew tap.

## Binary formats and archives

- [ ] **Per-RID archive formats.** Let `archiveFormats` declare formats per rid with an object form keyed by rid (for example `{"win-x64": ["zip"], "linux-x64": ["tar.gz"]}`) alongside the existing string and string-list forms. Add the dictionary-shaped model to `ManifestJsonContext`, and validate in `ManifestLoader` that each key names a rid in `build.runtimeIdentifiers` (exact rids only) and that no declared key fails the per-rid class rules. Decide whether a rid missing from the map falls back to the absent-key rid-class defaults or fails the parse. Move format resolution in the build stage from per-target to per-(target, rid); the tar.xz skip logic already keys off rid class and carries over unchanged. Update the `init` questionnaire's archive-formats question, the dry-run plan, and `docs/manifest-schema.md`. This is a prerequisite for the deb and rpm entry, which needs rid-scoped formats.
- [ ] **Configurable archive naming and extra-file packing.** Archive names are fixed today (`<project-name>-<rid>.<fmt>`), so dotnet-releaser's `[[pack]] renamer` has no counterpart. dotnet-releaser can also pack extra files or extra executables into one package; a ReleaseGen Target archives one project's publish output as a whole, and the Manifest has no mechanism for adding extra files.
