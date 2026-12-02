---
title: Manifest model and strict parsing for Stage timeouts
classification: Independent
blocked_by: []
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Give every Stage's timeout a first-class home in the Manifest and strict parsing, so the four `timeout` keys and the new `packaging` section exist as typed configuration. This is the foundation the resolver, validation, and the command-line override all read from.

## What to build

The `build`, `test`, and `publish` sections each gain a `timeout` property: a nullable integer naming whole seconds. A new root `packaging` section carries the packaging Stage's `timeout`, covering every Target's pack child. `Manifest` gains the `Packaging` property. The source-generated `ManifestJsonContext` reaches every new property. Strict `UnmappedMemberHandling.Disallow` stays unchanged, so a Target carrying a `timeout` key fails parse (a Target has no such property), and unknown fields still fail with an error naming the field.

## Size

- **Files** - 6 (5 edited, 1 created)

## Recommended Workflow

### Step 1 - Add timeout properties to the existing sections

Where: `src/ReleaseGenLib/Models/ManifestBuildSection.cs`, `ManifestTestSection.cs`, `ManifestPublishSection.cs`

- Add a nullable integer `Timeout` property with `[JsonPropertyName("timeout")]` to each section.
- Write the doc comment in the sections' tri-state style: absent means no Manifest override, `0` means no bound and produces a warning, `1` through `43200` is a bound in seconds.

Verify: `dotnet build src/ReleaseGen.slnx` succeeds.

### Step 2 - Create the packaging section

Where: `src/ReleaseGenLib/Models/ManifestPackagingSection.cs`

- Create `ManifestPackagingSection` with the same `Timeout` property and tri-state doc comment.

Verify: the project builds with the new class.

### Step 3 - Add the packaging section to the root manifest

Where: `src/ReleaseGenLib/Models/Manifest.cs`

- Add `Packaging` with `[JsonPropertyName("packaging")]`, defaulting to `new()`.
- Update the class doc comment's Stage list.

Verify: the project builds.

### Step 4 - Register everything in the strict parsing context

Where: `src/ReleaseGenLib/Contexts/ManifestJsonContext.cs`

- Ensure the context reaches `ManifestPackagingSection` and each new `Timeout` property.
- Do not weaken `UnmappedMemberHandling.Disallow`.

Verify: parsing a manifest containing a `packaging` section succeeds; parsing a Target with a `timeout` key fails naming the field.

## Context pointers

##### Files

- `src/ReleaseGenLib/Models/Manifest.cs` - root object, gains `Packaging`
- `src/ReleaseGenLib/Models/ManifestBuildSection.cs`, `ManifestTestSection.cs`, `ManifestPublishSection.cs` - gain `Timeout`
- `src/ReleaseGenLib/Contexts/ManifestJsonContext.cs` - strict source-generated parsing
- `src/ReleaseGenLib/Models/ManifestTarget.cs` - must gain no `timeout` property

##### ADRs

None in the repository.

##### Domain terms

Manifest, Stage, Stage timeout, Packaging stage, Target

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T008` - schema shape, units, packaging section
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T009` - the Stage is named packaging in the manifest
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T010` - no Target-level key
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T001` - no dependency changes

## Acceptance criteria

- [ ] The `build`, `test`, and `publish` sections parse a `timeout` key naming whole seconds.
- [ ] A root `packaging` section parses, and its `timeout` covers every Target's pack child.
- [ ] A Target carrying a `timeout` key fails strict parse.
- [ ] Unknown fields still fail with an error naming the field.
- [ ] No dependency changes accompany the change.

## Dependencies

**Blocked by** - None - can start immediately
