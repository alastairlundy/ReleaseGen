---
title: Documentation for Stage timeouts
classification: Independent
blocked_by: ["001-manifest-timeout-model", "006-timeout-override"]
parent: IMPLEMENTATION-releasegen-stage-timeout-policy.md
---

## Goal

Document the shipped surface so a user can configure Stage timeouts from the docs alone. `docs/manifest-schema.md` gains the four `timeout` keys and the packaging section; `docs/commands.md` gains the two override forms and the dry-run line.

## What to build

In `docs/manifest-schema.md`: document the `timeout` keys on the build, test, packaging, and publish sections, naming whole seconds; the `0`-with-warning rule; the 43200 cap; the advisory under-60 and at-or-above-3600 warnings; and a Target carrying no `timeout` key. Name the Stage `packaging` in prose while the command stays `releasegen package`.

In `docs/commands.md`: document `--timeout <stage>=<seconds>` on the chained run and `--timeout <seconds>` on each stage command, plus the resolved `timeout:` line the dry run prints.

## Size

- **Files** - 2 edited

## Recommended Workflow

### Step 1 - Update the manifest schema document

Where: `docs/manifest-schema.md`

- Add the four keys, their unit, the cap, the `0` rule, and the two warning classes.

Verify: every rule matches `ManifestLoader`'s implemented behavior.

### Step 2 - Update the commands document

Where: `docs/commands.md`

- Add both override forms per command and the dry-run `timeout:` line.

Verify: each form matches the registered options.

### Step 3 - Cross-check naming against the glossary

Where: both documents

- Name the Stage `packaging` in prose; keep the command name `releasegen package`.

Verify: no document calls the Stage `package`.

## Context pointers

##### Files

- `docs/manifest-schema.md` - the manifest surface
- `docs/commands.md` - the command surface

##### ADRs

None in the repository.

##### Domain terms

Stage timeout, Timeout override, Timeout default, Packaging stage, Manifest

##### Ledger records

- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T008` - the documented rules
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T003` - the documented forms
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T009` - the naming rule
- `docs/decisions/DECISIONS-releasegen-stage-timeout-policy.md#T004` - the dry-run line

## Acceptance criteria

- [ ] `docs/manifest-schema.md` documents the four keys, the unit, the cap, the `0` rule, and both warning classes.
- [ ] `docs/commands.md` documents both override forms and the dry-run `timeout:` line.
- [ ] The docs name the Stage `packaging` and keep the command name `releasegen package`.

## Dependencies

**Blocked by** - 001-manifest-timeout-model (documents the manifest surface), 006-timeout-override (documents the command surface)
