# Glossary

## Manifest

The root configuration file that drives every stage of a ReleaseGen run.

## Stage

One named phase of a ReleaseGen run, such as build, test, packaging, or publish.

## Chained run

A single ReleaseGen command that executes the stages named by the manifest in manifest order.

## Test gate

The rule that publishing blocks when the manifest carries a test section and that section's stage fails.

## Build preset

A named set of build settings (aot, trimming, ready-to-run, self-contained, and the single-file rules) applied to a RID's publish when the manifest or the user selects it.

## RID subset

A per-invocation comma-separated narrowing of the manifest's runtimeIdentifiers, chosen with build's --rids flag. It can only leave out RIDs, never add one, and the manifest's spelling wins for output paths.

## RID OS family

The operating-system grouping a runtime identifier belongs to: Windows-family (`win-*`), portable `any-*`, or Unix-based (every other RID). Archive defaults follow this grouping: zip alone for Windows-family and portable `any-*` RIDs, and zip and tar.gz for Unix-based RIDs. Single-file defaults follow the host OS in `BuildSwitchResolver`; on a Windows host they also require the resolved archive format to be zip.

## Target

A manifest entry naming one project and the artifacts it produces.

## Release artifact

Something a target produces: release binaries, lib package, or dotnet tool package.

## Archive format

The packaging ReleaseGen produces for a target's release binaries; zip, tar.gz, and tar.xz
are members of this set.

## Dry run

A mode in which every Stage runs its planning and read-only steps and reports what it would have done, with writes and outward effects suppressed.

## Package kind

What a target's package output is: a `nupkg` library package or a dotnet tool package. The kind drives the packaging stage's switches.

## Duplicate push

A push that the package source declares as an already-present package id and version; the source is the judge of duplicates and ReleaseGen performs no pre-check.

## Stage timeout

The bound on how long a Stage's child process may run before ReleaseGen ends it. Resolved per Stage from a command-line override, the Manifest, or the default (specified in code), in precedence order.

## Archive compression timeout

The bound on the system `xz` child the build Stage spawns for `tar.xz` archives. Declared by `build.archiveTimeout`, defaulting to 600 seconds and capped at 3600, or overridden by the build command's `--archive-timeout` CLI argument, which takes precedence over `build.archiveTimeout` when both are supplied. Separate from a Stage timeout because it bounds one child, not every child the Stage spawns.

## Timeout override

A command-line argument that sets a Stage's timeout, taking precedence over the Manifest and the default (specified in code).

## Timeout default

The per-Stage default (specified in code) used when neither the override nor the Manifest specifies one.

## Packaging stage

The Stage that produces a target's package artifacts, a `nupkg` library package or a dotnet tool package, by spawning the pack command once per target. Distinct from the build Stage's archive creation, which packages release binaries into an archive format. The package command runs the packaging Stage.
