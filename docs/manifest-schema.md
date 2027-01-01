# Manifest schema

The Manifest is the root configuration file that drives every stage of a ReleaseGen run. In v1 it is exactly one JSON file per repository, named `releasegen.json`, parsed with System.Text.Json. There is no per-solution manifest.

## Strictness

- Unknown fields fail parse with an error naming the field. A misspelled key fails loudly rather than silently dropping.
- Optional keys take their documented defaults when omitted, but a key that is present must carry a value: an explicit JSON `null` for `targets`, `build`, `publish`, a target entry, a target's `kinds`, `build.runtimeIdentifiers`, `test.projects`, `publish.sources`, or a target's `archiveFormats` fails parse or validation with a Manifest error instead of throwing `NullReferenceException`.
- No inline comments by design.
- **No secret ever lives here.** The Manifest has no key-bearing field, and a stray one fails the strict parse. API keys travel only through the `--api-key` option or the `NUGET_API_KEY`
  environment variable.
- The file is discovered by walking up from the current directory to the repository root, stopping at the first `releasegen.json`.

## Sections
Keys are organized into one section per stage: `targets`, `build`, `test`, `publish`, and `packaging`.

### Root keys

| Key | Type | Required | Meaning |
|-----|------|----------|---------|
| `targets` | array | No (default `[]`) | The Manifest's targets: projects and their declared artifact kinds. Omit for an empty array; when present, provide an array of target objects (not `null`). |
| `build` | object | No (default `{}`) | The build section: preset, runtime identifiers, per-key flag overrides. Omit for the defaults; when present, provide an object (not `null`). |
| `test` | object | No | The test section. Absent means the test gate passes with a warning. |
| `publish` | object | No (default `{}`) | The publish section: NuGet source URLs and the standing answer for duplicate pushes. Omit for the defaults; when present, provide an object (not `null`). |
| `packaging` | object | No (default `{}`) | The packaging section: the packaging Stage's timeout. Omit for the default; when present, provide an object (not `null`). |

### `targets` entries

Each target is a Manifest entry naming one project and the release artifacts it produces. One project may be named by more than one target, so a single project can produce
multiple artifact kinds.

| Key | Type | Required | Meaning |
|-----|------|----------|---------|
| `project` | string | Yes | Path to the project file or directory. Relative paths resolve from the Manifest's directory. |
| `kinds` | string[] | Yes | The artifact kinds this target declares. Only declared kinds are produced. |
| `archiveFormats` | string, string[], or object | No (default resolves per rid OS family) | The archive formats for this target's executables-kind outputs: `zip`, `tar.gz`, `tar.xz`, or `none`. Accepts a single string, a list, or an object keyed by rid; each declared format produces one archive per (target, rid), and a format may appear at most once per target or rid. A duplicate format fails validation, and a duplicate rid key fails parse. Archiving is opt-out, not opt-in. Package kinds are never archived. |
| `archiveName` | string | No (default `{project}-{rid}`) | The archive stem template for this target's executables-kind outputs. Known tokens: `{project}` and `{rid}`. The extension comes from the resolved `archiveFormats` value, never from the template. One template applies to every (rid, format) pair of the target. |
| `extraFiles` | object[] | No (default `[]`) | Files added to this target's executables-kind archives. Each object has `source`, a path resolved from the Manifest's directory when relative and used as-is when absolute, and an optional `destination`, an archive-root-relative path defaulting to the source file name. Package-kind targets skip packing and source-existence checks for these entries, but every entry still passes parse-time validation, including rejection of an empty `source`. |

`archiveFormats` accepts three JSON spellings:

```json
"archiveFormats": "zip"
```

```json
"archiveFormats": ["zip", "tar.gz"]
```

```json
"archiveFormats": {
  "win-x64": "zip",
  "linux-x64": ["zip", "tar.gz"]
}
```

The string and list spellings declare one format set for every rid of the target. The object spelling, called the rid-map form, keys each entry by a runtime identifier; an entry's value uses the same string-or-list rule. The three spellings are mutually exclusive for one key, and a value that mixes a flat format list with a rid map fails strict parse naming the `archiveFormats` key. A rid key that appears twice in the object fails parse naming the key and the rid. Any other token shape fails parse naming the key: a number, an explicit `null`, a non-string list entry, or a map value that is not a string or a string list.

Every declared format must be known. An unknown value fails validation naming the target, the rid when it came from a map entry, the value, and the known formats. A format declared twice fails naming the target, the rid when applicable, the format, and the fix. Map keys must spell a rid exactly as it appears in `build.runtimeIdentifiers`; globs and prefixes are not keys. A key naming an undeclared rid fails validation naming the target, the key, the rid, the declared rid list, and the fix. A rid entry with an empty list fails validation naming the target, the rid, and the fix. Declare at least one format for the rid, declare `none` to archive nothing for that rid, or remove the entry so the rid uses the defaults below.

A rid declared in `build.runtimeIdentifiers` but absent from a rid map falls back to the absent-key defaults below. The map is an override, not an exhaustive list; a missing key never fails the parse. Two empty shapes also resolve to those defaults. A flat empty list (`"archiveFormats": []`) applies the defaults to every rid, as an absent key does. An empty object (`"archiveFormats": {}`) applies the defaults to every rid. An empty list inside the object is different. It names one rid and declares no formats for it; validation rejects it. Use `none` for that rid to archive nothing, or omit the rid to keep the defaults. The key was named `archive` (single string only) in earlier releases. That name is a breaking rename and now fails strict parse like any unknown field.

`archiveName` names the archive stem, without the extension. `{project}` becomes the target project's file name without its extension, and `{rid}` becomes each runtime identifier. For example, `{rid}-{project}-release` with project `MyCli` and rid `linux-x64` writes `linux-x64-MyCli-release.zip`, or `.tar.gz` when that format produces the archive. An absent key keeps `{project}-{rid}`; existing archive names do not change. Only `{project}` and `{rid}` are known. An unknown token fails validation naming the `archiveName` key and the token. The template must be a plain file name: non-empty, with no directory separators or rooted paths and no invalid file-name characters (`<`, `>`, `:`, `"`, `|`, `?`, `*`). The same rule applies to the resolved stem; a runtime identifier carrying a separator fails validation too. When the Manifest declares more than one runtime identifier, a template without `{rid}` fails validation naming the target, the key, and the fix, because those rids would collide on one archive path. A single-rid target may omit `{rid}`. Two executables targets also may not resolve to the same stem for one runtime identifier; that fails validation naming both targets and the fix (include `{project}` or give each target a distinct template). Stale cleanup sweeps every archive extension under the resolved stem; switching formats replaces the previous archives under that stem. Changing the template itself does not remove archives written under the previous stem: they remain in `release/` until removed by hand. Default-named archives keep the same behavior.

### `extraFiles`

`extraFiles` adds files to every archive of an executables-kind target. Each entry declares `source`, a path resolved from the Manifest's directory when relative and used as-is when absolute, and may declare `destination`, an archive-root-relative path that defaults to the source file name:

```json
"extraFiles": [
  { "source": "docs/LICENSE.txt", "destination": "LICENSE.txt" },
  { "source": "config/app.json" }
]
```

The second entry lands at `app.json` in the archive root. A destination uses forward slashes and stays relative: no rooted path, no `.` or `..` segments, no segment ending in a period or space, no NUL character, and no trailing slash. Two entries on one target cannot claim the same destination, including destinations defaulted from the source file name. One destination also cannot pass through another as a folder, because a path cannot be both a file and a directory in one archive. Destination comparison follows the target's archives: a target that produces an archive for a Windows rid compares destinations case-insensitively, and a target producing only non-Windows archives compares them exactly. An empty `source`, a source with no file name, or an invalid, repeated, or conflicting destination fails parse naming the target, the `extraFiles` key, and the offending value.

The build stage checks each source both in a real run and in a dry run, for each rid that produces an archive; a rid resolving to `none` (or only to formats it cannot produce) has no archive and its extras are not checked. A missing source fails naming the target, the rid, the source path, and the fix. A destination that equals or passes through a publish-output file or another extra file's destination fails with the same error shape, under the rid's case policy. A destination equal to an empty publish-output directory, or above one, fails too; a destination beneath an empty directory is allowed. Empty publish-output directories travel into the archives as directory records; a folder a publish creates to hold runtime state is not lost. Extra files go into the archives only. The per-rid folder at `release/<rid>/<project-name>/` keeps publish output alone; the [stage handoff contract](stage-handoff.md) stays unchanged. Package-kind targets skip packing and source-existence checks for `extraFiles`, but parse-time validation still applies to every entry, including rejection of an empty `source`.

### Absent-key defaults

When a target declares no `archiveFormats` key, or when a rid is missing from a rid-map form, the default set resolves from the rid OS family. Archiving stays opt-out, and `tar.xz` is never a default in any family:

| RID OS family | Example rids | Default `archiveFormats` |
|---------------|--------------|--------------------------|
| Windows-family | `win-x64`, `win-arm64` | `zip` |
| Portable `any-*` (carve-out) | `any-x64`, `any-arm64` | `zip`; the portable rids follow the Windows rule regardless of host OS |
| Unix-based | `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64` | `zip`, `tar.gz` |

A flat `archiveFormats` value overrides this table for every rid of the target. A rid-map form overrides only the rids it names; the remaining declared rids resolve from this table. Each resolved format produces one archive per (target, rid).

`releasegen init` seeds the full default set explicitly for a target whose project is an executable, `"archiveFormats": ["zip", "tar.gz"]`, so the default is visible in the written file instead of hiding behind an absent key; trim the list to the rid OS family you declare. `tar.xz` is never seeded. See the [command reference](commands.md#init).

### `tar.xz` and Windows-family or portable rids

`tar.xz` is opt-in only. Neither Windows-family (`win-*`) nor portable (`any-*`) rids produce it. Two outcomes follow when a manifest declares it:

- A target declaring `tar.xz` as its **only** flat format fails validation when the Manifest names a Windows-family or portable rid: the error names the target, the conflicting rids, and the fix. Declare another format such as `zip`, or remove those runtime identifiers. A rid-map entry declaring `tar.xz` alone for a rid that cannot produce it fails with an error naming the target, the rid, and the fix.
- A target declaring `tar.xz` **alongside** another format (for example `["zip", "tar.xz"]`) validates; the build stage skips `tar.xz` for each Windows-family or portable rid and prints one warning per skipped (target, rid) pair. See the [command reference](commands.md#build). Unix-based rids in the same target are unaffected by the skip.

The artifact kind vocabulary is exactly:

| Kind | Produced by |
|------|-------------|
| `executables` | The build stage: release binaries and their archives. |
| `lib-package` | The packaging Stage: a library NuGet package. |
| `tool-package` | The packaging Stage: a dotnet tool NuGet package. |

ReleaseGen evaluates each target's project file with MSBuild to read its **expanded** properties, never raw project text, and cross-checks them against the declared kinds:

- A target declaring `executables` whose project evaluates to a library output fails Manifest validation, naming the target and the mismatch.
- A target declaring `tool-package` whose project does not evaluate to `PackAsTool=true` fails Manifest validation, naming the fix. The property is read expanded, so a declaration in a `Directory.Build.props` or any other imported props file counts exactly like one in the project file, and the message names the declaration site generically rather than assuming the project file:

```
error: Manifest validation failed: the target 'src/MyCli/MyCli.csproj' declares the 'tool-package' kind but MSBuild evaluation of '...MyCli.csproj' reports PackAsTool '(unset)' (expected 'true'). Fix: set PackAsTool to true where the project's MSBuild properties are declared - the project file or an imported props file such as Directory.Build.props. ReleaseGen reads the expanded property and never passes the switch itself.
```

ReleaseGen never passes `PackAsTool` as a build switch. The project file stays authoritative, and a project not configured as a dotnet tool can only be fixed there.

### `build` section

| Key | Type | Required | Meaning |
|-----|------|----------|---------|
| `preset` | string | No | The global build preset key. One of the four [preset names](presets.md); absent or `none` means preset none. |
| `runtimeIdentifiers` | string[] | No (default `[]`) | The rid list: the build stage publishes once per rid with the Release configuration, and again per rid with Debug when `build.debug` is true. Omit for an empty list; when present, provide an array of non-null strings (not `null`). |
| `publishAot` | bool | No | Per-key override: publish AOT. |
| `publishTrimmed` | bool | No | Per-key override: publish trimmed. |
| `readyToRun` | bool | No | Per-key override: publish ready-to-run. |
| `selfContained` | bool | No | Per-key override: self-contained deployment. |
| `singleFile` | bool | No | The single-file opt-out key: `false` disables the single-file defaults; absent leaves the OS rules in force. |
| `debug` | bool | No (default `false`) | Opt-in Debug publish pass: after the Release pass, publish each (target, rid) with `-c Debug` to `release/debug/<rid>/<project-name>/`. Debug writes binaries only, with no archives or packages. |
| `timeout` | int | No | The build Stage's timeout in whole seconds. See [Stage timeouts](#stage-timeouts). |
| `archiveTimeout` | int | No | The bound for the `tar.xz` compression child in whole seconds, 1 through 3600; absent uses 600. See [Archive compression timeout](#archive-compression-timeout). |

The nullable bool keys are tri-state. Absent means the Manifest does not override the preset default. An explicit key always beats the selected preset. See [build presets](presets.md) and [single-file rules](single-file-rules.md).

`debug` is a plain boolean, not a preset override. Absent or `false` leaves a Release-only build. `true` adds one Debug pass per (target, rid) after the Release pass. The Debug configuration name is fixed as `Debug`, and the Manifest has no general configuration-name key. Debug publishes write binaries only to `release/debug/<rid>/<project-name>/`. Release output, archives, and packages stay where they are, and the [stage handoff contract](stage-handoff.md) still describes what later stages consume. A later run with `debug` absent or `false` removes the Debug output folder for each (target, rid) it publishes. The test stage stays single-configuration (Release).

### `test` section

| Key | Type | Required | Meaning |
|-----|------|----------|---------|
| `projects` | string[] | No (default `[]`) | The named test projects. Omitted or empty means the test stage runs `dotnet test -c Release` from the current directory. When present, provide an array of strings (not `null`). |
| `timeout` | int | No | The test Stage's timeout in whole seconds. See [Stage timeouts](#stage-timeouts). |

Declaring this section arms the test gate. Publishing blocks when the test stage exits nonzero. Omitting it makes the gate pass by default with a warning.

### `publish` section

| Key | Type | Required | Meaning |
|-----|------|----------|---------|
| `sources` | string[] | No (default `[]`) | The NuGet source URLs to publish to. Omitted or empty means the nuget.org default. When present, provide an array of strings (not `null`). A blank entry fails with an error naming its position. |
| `skipDuplicates` | bool | No (default `false`) | The standing answer for duplicate pushes: `true` skips a push the source declares a duplicate instead of failing the stage. |
| `timeout` | int | No | The publish Stage's timeout in whole seconds. See [Stage timeouts](#stage-timeouts). |

The section lists sources only; credentials never live on disk.

**`skipDuplicates`**

- **Name and casing.** The key is `skipDuplicates` in exactly that spelling, matching the publish command's `--skip-duplicate` switch. Casing is part of the contract: the strict parse rejects `SkipDuplicates` or `skipDuplicate` with an error naming the offending property, and the key joins the strict parse like every other field. Declaring it opens no exception for unknown members beside it.
- **Boolean, default false.** The value is a JSON boolean and the default is `false`. A manifest without the key behaves exactly as before the key existed: a duplicate push fails the stage, and no `--skip-duplicate` is passed.
- **Absent key.** An absent key is not an explicit `false`. It reads as "the Manifest never
  declared an answer", so the publish command's switch alone decides for that invocation and an ordinary `--skip-duplicate` run against a keyless manifest reports no conflict.
- **Conflict semantics.** The Manifest key and the `--skip-duplicate` switch are two channels for one decision. When both channels carry explicit, differing values the switch wins for that invocation and one line is written to standard error, at most once per run. A dry-run plan prints the same line a real run would:

  ```
  error: skipDuplicates conflict: --skip-duplicate (command line) wins over publish.skipDuplicates
  ```

  Equal explicit values never conflict, and an absent channel on either side is never a conflict. See the [command reference](commands.md#publish).

### `packaging` section

| Key | Type | Required | Meaning |
|-----|------|----------|---------|
| `timeout` | int | No | The packaging Stage's timeout in whole seconds, covering every target's pack child. See [Stage timeouts](#stage-timeouts). |

The section is optional, and `timeout` is its only key: any other member fails strict parse like any unknown field. The packaging Stage is the Stage `releasegen package` runs; the Manifest and these docs name the Stage `packaging` while the command keeps its `package` spelling.

### Stage timeouts

The `build`, `test`, `packaging`, and `publish` sections each carry one optional `timeout` key naming that Stage's bound in whole seconds - the same unit the command line uses. The bound applies to every child process the Stage spawns, not to the Stage as a whole, and a dry run prints the resolved bound with each planned command (see the [command reference](commands.md#dry-run)). Archive compression is the one child with a separate bound: the system `xz` child launched for `tar.xz` runs under `build.archiveTimeout`, not `build.timeout`, and an archive command's `timeout:` line prints that archive bound (see [Archive compression timeout](#archive-compression-timeout)).

- **Absent key.** the Manifest does not override that Stage: the bound then comes from the command line when an override was given, and otherwise from the Stage's Timeout default. An absent key is never read as `0`.
- **`0` means no bound.** `0` is the legal spelling for an unbounded Stage. It leaves that Stage's children unbounded and prints one warning naming the section, for example `warning: the 'build' section sets 'timeout' to 0, leaving that Stage's children unbounded.`
- **Allowed range.** a declared value must be `0` through `43200` (twelve hours). A negative value or one above the cap fails Manifest validation naming the section, the value, and the allowed range:

  ```
  error: Manifest validation failed: the 'test' section declares 'timeout' of 43201 seconds, which is outside the allowed 0 through 43200 range.
  ```

- **Override ceiling.** a command-line override above `43200` whole seconds (twelve hours) is refused before any Stage starts, the same cap declared values obey.
- **Advisory warnings.** a nonzero value under `60` seconds and a value at or above `3600` seconds each print one warning naming the section, the value, and the threshold, for example `warning: the 'publish' section sets 'timeout' to 30 seconds, under the 60-second advisory threshold.` All three warning classes are advisory: none blocks the load or the run.
- **Precedence.** a Stage's bound resolves once per Stage, in this order: the command line's Timeout override, then the Manifest's `timeout` key, then the Stage's Timeout default (specified in code). An explicit `0` from any channel means no bound. The override forms are documented in the [command reference](commands.md).
- **Targets carry no `timeout` key.** a `timeout` inside a `targets` entry fails strict parse naming the key. The bound lives in the Stage's section only, and the packaging section's value covers every target's pack child.

The Timeout defaults, used only when neither the command line nor the Manifest names a bound:

| Stage | Timeout default (seconds) |
|-------|---------------------------|
| build | 600 |
| test | 600 |
| packaging | 300 |
| publish | 300 |

### Archive compression timeout

The build section's `archiveTimeout` bounds the system `xz` child the build Stage launches for `tar.xz` archives. It is separate from `build.timeout`, which bounds the `dotnet publish` children: raising one does not raise the other. A stalled `xz` therefore fails the build Stage instead of holding it indefinitely.

- **Default.** absent uses 600 seconds (ten minutes).
- **Allowed range.** a declared value must be 1 through 3600 seconds (one hour). `0`, a negative value, or a value above 3600 fails Manifest validation naming the key and the range. There is deliberately no no-bound spelling for this child.
- **Precedence.** the `--archive-timeout <seconds>` flag on `build`, or forwarded by `run`, wins over the Manifest key, which wins over the 600-second default. The flag is refused outside the same range before any Stage starts.
- **Dry run.** an archive command's `timeout:` line prints the resolved archive bound; a publish command's line prints the build Stage's bound.

## Example

```json
{
  "targets": [
    {
      "project": "src/MyLib/MyLib.csproj",
      "kinds": ["lib-package"]
    },
    {
      "project": "src/MyCli/MyCli.csproj",
      "kinds": ["executables", "tool-package"],
      "archiveFormats": ["zip", "tar.gz"]
    }
  ],
  "build": {
    "preset": "trimming-only",
    "runtimeIdentifiers": ["win-x64", "linux-x64", "osx-arm64"],
    "singleFile": true
  },
  "test": {
    "projects": ["src/MyLib.Tests/MyLib.Tests.csproj"]
  },
  "publish": {
    "sources": []
  }
}
```

`releasegen init` writes a minimal valid skeleton in exactly this shape.

## See also

- [Build presets](presets.md)
- [Single-file rules](single-file-rules.md)
- [Command reference](commands.md)
- [Stage handoff contract](stage-handoff.md)