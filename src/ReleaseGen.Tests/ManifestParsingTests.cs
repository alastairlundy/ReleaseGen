using ReleaseGenLib.Exceptions;

namespace ReleaseGen.Tests;

using ReleaseGenLib;
using ReleaseGenLib.Abstractions;
using ReleaseGenLib.Models;

/// <summary>
/// The manifest contract: strict System.Text.Json parsing where an unknown field,
/// an inline comment, or a trailing comma fails with an error naming the offender, plus the
/// validation rules that keep targets, artifact kinds, archives, and the executables-kind
/// cross-check honest. The stages' behavior claims rest on this contract. Parsing and the
/// provider-independent validation rules run through the shared DI-resolved loader; the kind
/// cross-check tests below construct their own loader over a counting stub because
/// the stub's configured evaluation and read count are the subject under test.
/// </summary>
[ReleaseGenDi]
public class ManifestParsingTests
{
    private readonly IManifestLoader _loader;

    public ManifestParsingTests(IManifestLoader loader)
    {
        _loader = loader;
    }

    [Test]
    public async Task Unknown_root_field_fails_parse_naming_the_field()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse("""{ "targets": [], "apiKey": "secret-value" }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("apiKey");
    }

    [Test]
    public async Task Unknown_nested_field_fails_parse_naming_the_field()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [], "publish": { "sources": [], "apiKey": "secret-value" } }"""));

        // No key-bearing manifest field can ever load - strict parse rejects it first.
        await Assert.That(exception.Message).Contains("apiKey");
    }

    [Test]
    public async Task An_explicit_null_build_section_fails_parse_with_a_manifest_error()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse("""{ "targets": [], "build": null }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("'build' section");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task An_explicit_null_targets_array_fails_parse_with_a_manifest_error()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse("""{ "targets": null }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("'targets' array");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task A_null_target_entry_fails_parse_with_a_manifest_error()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse("""{ "targets": [ null ] }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("'targets' array");
        await Assert.That(exception.Message).Contains("null entry");
    }

    [Test]
    public async Task An_explicit_null_publish_section_fails_validation_with_a_manifest_error()
    {
        Manifest manifest = _loader.Parse("""{ "targets": [], "publish": null }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("'publish' section");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task An_explicit_null_target_kinds_fails_validation_with_a_manifest_error()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": null } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'kinds'");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task An_explicit_null_publish_sources_field_fails_validation_with_a_manifest_error()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [], "publish": { "sources": null } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("publish.sources");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task An_explicit_null_test_projects_field_fails_validation_with_a_manifest_error()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [], "test": { "projects": null } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("test.projects");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task A_null_runtime_identifiers_field_fails_validation_with_a_manifest_error()
    {
        Manifest manifest = new()
        {
            Build = new ManifestBuildSection { RuntimeIdentifiers = null! },
            Targets =
            [
                new ManifestTarget
                {
                    Project = "src/App/App.csproj",
                    Kinds = [ArtifactKinds.Executables],
                    ArchiveName = "{rid}",
                },
            ],
        };

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("runtimeIdentifiers");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task A_null_runtime_identifiers_entry_fails_validation_with_a_manifest_error()
    {
        Manifest manifest = new()
        {
            Build = new ManifestBuildSection { RuntimeIdentifiers = [null!] },
            Targets =
            [
                new ManifestTarget
                {
                    Project = "src/App/App.csproj",
                    Kinds = [ArtifactKinds.Executables],
                },
            ],
        };

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("runtimeIdentifiers");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task A_null_target_archive_formats_fails_validation_with_a_manifest_error()
    {
        Manifest manifest = new()
        {
            Targets =
            [
                new ManifestTarget
                {
                    Project = "src/App/App.csproj",
                    Kinds = [ArtifactKinds.Executables],
                    ArchiveFormats = null!,
                },
            ],
        };

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("archiveFormats");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task Inline_comment_is_rejected()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """
                {
                  // comments are not part of the format
                  "targets": []
                }
                """));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
    }

    [Test]
    public async Task Trailing_comma_is_rejected()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse("""{ "targets": [], }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
    }

    [Test]
    public async Task Valid_manifest_maps_every_stage_section()
    {
        Manifest manifest = _loader.Parse(
            """
            {
              "targets": [
                { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": "tar.gz" }
              ],
              "build": {
                "preset": "ready-to-run",
                "runtimeIdentifiers": ["linux-x64", "win-x64"],
                "publishAot": false,
                "singleFile": false
              },
              "test": { "projects": ["tests/App.Tests/App.Tests.csproj"] },
              "publish": { "sources": ["https://example.test/v3/index.json"] }
            }
            """);

        await Assert.That(manifest.Targets.Count).IsEqualTo(1);
        await Assert.That(manifest.Targets[0].Project).IsEqualTo("src/App/App.csproj");
        await Assert.That(manifest.Targets[0].Kinds[0]).IsEqualTo(ArtifactKinds.Executables);
        await Assert.That(manifest.Targets[0].ArchiveFormats.Formats).IsEquivalentTo([ArchiveFormats.TarGz]);
        await Assert.That(manifest.Build.Preset).IsEqualTo(BuildPreset.ReadyToRun);
        await Assert.That(string.Join(", ", manifest.Build.RuntimeIdentifiers))
            .IsEqualTo("linux-x64, win-x64");
        await Assert.That(manifest.Build.PublishAot).IsFalse();
        await Assert.That(manifest.Build.SingleFile).IsFalse();

        await Assert.That(manifest.Test).IsNotNull();
        await Assert.That(manifest.Test.Projects[0]).IsEqualTo("tests/App.Tests/App.Tests.csproj");
        await Assert.That(manifest.Publish.Sources[0]).IsEqualTo("https://example.test/v3/index.json");
    }

    [Test]
    public async Task Minimal_manifest_parses_with_documented_defaults()
    {
        Manifest manifest = _loader.Parse("""{ "targets": [] }""");

        await Assert.That(manifest.Build.Preset).IsNull();
        await Assert.That(manifest.Build.RuntimeIdentifiers).Count().IsEqualTo(0);
        await Assert.That(manifest.Test).IsNull(); // An absent test section warns, never fails.
        await Assert.That(manifest.Publish.Sources).Count().IsEqualTo(0);
    }

    [Test]
    public async Task SkipDuplicates_key_parses_to_an_explicit_value()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [], "publish": { "sources": [], "skipDuplicates": true } }""");

        // Boolean-with-default-false contract: the key is tri-state, and an explicit
        // value must survive the strict parse.
        await Assert.That(manifest.Publish.SkipDuplicates).IsTrue();
    }

    [Test]
    public async Task Absent_skipDuplicates_key_parses_to_null()
    {
        Manifest manifest = _loader.Parse("""{ "targets": [] }""");

        // Absent must stay distinguishable from an explicit false so the merge rules
        // in SkipDuplicatesDecision can tell "never declared" from "declared off".
        await Assert.That(manifest.Publish.SkipDuplicates).IsNull();
    }

    [Test]
    public async Task The_skipDuplicates_key_requires_its_exact_casing()
    {
        // Casing is part of the contract: a misspelled key is an unknown member rather
        // than an alias of the real one, so strict parse rejects it naming the offender -
        // the accepting side of exact casing is the explicit-value test above.
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [], "publish": { "sources": [], "SkipDuplicates": true } }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("SkipDuplicates");
    }

    [Test]
    public async Task An_unknown_member_alongside_skipDuplicates_still_fails_strict_parse()
    {
        // Regression for the field's addition: declaring skipDuplicates does not open the
        // publish section - a typo'd sibling still fails parse naming the typo, and the
        // message never mistakes it for the valid key (no validation weakening around
        // the new field).
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [], "publish": { "sources": [], "skipDuplicates": true, "skipDuplicate": true } }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("skipDuplicate");
        await Assert.That(exception.Message.Contains("skipDuplicates", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task Debug_key_parses_to_an_explicit_value()
    {
        Manifest manifest = _loader.Parse("""{ "targets": [], "build": { "debug": true } }""");

        await Assert.That(manifest.Build.Debug).IsTrue();
    }

    [Test]
    public async Task Absent_debug_key_defaults_to_false()
    {
        Manifest manifest = _loader.Parse("""{ "targets": [] }""");

        await Assert.That(manifest.Build.Debug).IsFalse();
    }

    [Test]
    public async Task An_unknown_member_alongside_debug_still_fails_strict_parse()
    {
        // Declaring the new key does not open the build section. A typo'd sibling still
        // fails parse naming the typo, and the valid key is never mistaken for it.
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [], "build": { "debug": true, "debig": true } }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("debig");
        await Assert.That(exception.Message.Contains("debug", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task Target_with_an_unknown_artifact_kind_fails_validation_naming_it()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["deb"] } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("'deb'");
        await Assert.That(exception.Message).Contains(ArtifactKinds.Executables);
    }

    [Test]
    public async Task Target_with_no_artifact_kinds_fails_validation()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": [] } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("declares no artifact kinds");
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
    }

    [Test]
    public async Task Target_with_an_empty_project_path_fails_validation()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "", "kinds": ["executables"] } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("empty 'project' key");
    }

    [Test]
    public async Task Unknown_archive_format_fails_validation_naming_the_known_set()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": "rar" } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("'rar'");
        await Assert.That(exception.Message).Contains("zip, tar.gz, tar.xz, none"); // Error style.
    }

    [Test]
    public async Task A_duplicated_archive_format_fails_validation_naming_the_target_and_the_format()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.gz", "zip"] } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // The fail-loudly contract names the target and the duplicated value rather than
        // silently deduping; the first duplicate is the one reported.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'zip' more than once");
        await Assert.That(exception.Message.Contains("'tar.gz' more than once", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task Archive_formats_accept_the_bare_string_spelling()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": "tar.gz" } ] }""");

        // Both spellings normalize to one flat list at parse time, with no per-rid map.
        await Assert.That(manifest.Targets[0].ArchiveFormats.Formats).IsEquivalentTo([ArchiveFormats.TarGz]);
        await Assert.That(manifest.Targets[0].ArchiveFormats.PerRid).IsNull();
    }

    [Test]
    public async Task Archive_formats_accept_the_list_spelling()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.gz"] } ] }""");

        await Assert.That(manifest.Targets[0].ArchiveFormats.Formats)
            .IsEquivalentTo([ArchiveFormats.Zip, ArchiveFormats.TarGz]);
        await Assert.That(manifest.Targets[0].ArchiveFormats.PerRid).IsNull();
    }

    [Test]
    public async Task Archive_formats_accept_the_rid_keyed_object_spelling()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": "zip", "linux-x64": ["zip", "tar.gz"], "osx-arm64": "tar.xz" } } ] }""");

        // The object spelling fills only PerRid; each map value takes the string-or-list rule.
        await Assert.That(manifest.Targets[0].ArchiveFormats.Formats.Count).IsEqualTo(0);

        IReadOnlyDictionary<string, string[]> perRid = manifest.Targets[0].ArchiveFormats.PerRid!;
        await Assert.That(perRid).IsNotNull();
        await Assert.That(perRid["win-x64"]).IsEquivalentTo([ArchiveFormats.Zip]);
        await Assert.That(perRid["linux-x64"]).IsEquivalentTo([ArchiveFormats.Zip, ArchiveFormats.TarGz]);
        await Assert.That(perRid["osx-arm64"]).IsEquivalentTo([ArchiveFormats.TarXz]);
    }

    [Test]
    public async Task An_absent_archive_formats_key_yields_an_empty_spec()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"] } ] }""");

        await Assert.That(manifest.Targets[0].ArchiveFormats.Formats.Count).IsEqualTo(0);
        await Assert.That(manifest.Targets[0].ArchiveFormats.PerRid).IsNull();
    }

    [Test]
    public async Task A_mixed_archive_formats_token_fails_parse_naming_the_key()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": ["zip", { "linux-x64": "tar.gz" }] } ] }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("archiveFormats");
    }

    [Test]
    public async Task An_object_archive_formats_token_with_an_invalid_value_fails_parse_naming_the_key()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "linux-x64": 7 } } ] }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("archiveFormats");
    }

    [Test]
    public async Task An_explicit_null_archive_formats_token_stays_malformed()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": null } ] }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("archiveFormats");
    }

    [Test]
    public async Task A_duplicate_rid_key_in_the_archive_formats_map_fails_parse_naming_the_key_and_the_rid()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": "zip", "win-x64": "tar.gz" } } ] }"""));

        // The first entry for a rid must not disappear without an error.
        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("archiveFormats");
        await Assert.That(exception.Message).Contains("'win-x64'");
        await Assert.That(exception.Message).Contains("more than once");
    }

    [Test]
    public async Task An_empty_flat_list_and_an_empty_object_validate_like_an_absent_key()
    {
        Manifest flatEmpty = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": [] } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");
        Manifest objectEmpty = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { } } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        _loader.Validate(flatEmpty, ManifestFileAtTemp());
        _loader.Validate(objectEmpty, ManifestFileAtTemp());

        // Both empty shapes leave resolution to the run time defaults.
        await Assert.That(flatEmpty.Targets[0].ArchiveFormats.Formats.Length).IsEqualTo(0);
        await Assert.That(flatEmpty.Targets[0].ArchiveFormats.PerRid).IsNull();
        await Assert.That(objectEmpty.Targets[0].ArchiveFormats.PerRid!.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_malformed_archive_formats_token_fails_parse_naming_the_key()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": 7 } ] }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("archiveFormats");
    }

    [Test]
    public async Task A_non_string_array_entry_fails_parse_naming_the_key()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": ["zip", 7] } ] }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("archiveFormats");
    }

    [Test]
    public async Task The_retired_archive_key_fails_strict_parse_naming_the_field()
    {
        // Hard rename: the old key is an unknown field now, like any misspelling.
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archive": "zip" } ] }"""));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("archive");
    }

    [Test]
    public async Task An_unknown_format_inside_a_declared_list_fails_validation_naming_it()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "rar"] } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // Every list entry validates, not just the first.
        await Assert.That(exception.Message).Contains("'rar'");
        await Assert.That(exception.Message).Contains("zip, tar.gz, tar.xz, none");
    }

    [Test]
    public async Task Tar_xz_as_the_only_format_against_unsupported_rids_fails_naming_the_conflict()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": "tar.xz" } ], "build": { "runtimeIdentifiers": ["win-x64", "any-x64", "linux-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // Names the target, the conflicting rids (Windows-class and portable), and the fix -
        // the Unix-based rid is not part of the conflict.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("tar.xz");
        await Assert.That(exception.Message).Contains("win-x64");
        await Assert.That(exception.Message).Contains("any-x64");
        await Assert.That(exception.Message.Contains("linux-x64", StringComparison.Ordinal)).IsFalse();
        await Assert.That(exception.Message).Contains("archiveFormats");
        await Assert.That(exception.Message).Contains("zip");
    }

    [Test]
    public async Task Zip_alongside_tar_xz_validates_against_windows_rids()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.xz"] } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        // A usable format remains for every rid, so validation passes and the build stage
        // skips tar.xz per Windows rid with one warning each.
        _loader.Validate(manifest, ManifestFileAtTemp());
    }

    [Test]
    public async Task Tar_xz_only_against_unix_rids_validates()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": "tar.xz" } ], "build": { "runtimeIdentifiers": ["linux-x64", "osx-arm64"] } }""");

        // tar.xz is producible for every declared rid, so no conflict can arise.
        _loader.Validate(manifest, ManifestFileAtTemp());
    }

    [Test]
    public async Task An_absent_archive_key_never_conflicts_with_windows_rids()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64", "any-x64"] } }""");

        // Absent keys resolve to the rid-class default sets, never to tar.xz.
        _loader.Validate(manifest, ManifestFileAtTemp());

        await Assert.That(manifest.Targets[0].ArchiveFormats.Formats.Length).IsEqualTo(0);
    }

    [Test]
    public async Task An_unlisted_rid_key_in_the_archive_formats_map_fails_validation()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-arm64": "zip" } } ], "build": { "runtimeIdentifiers": ["linux-x64", "win-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'archiveFormats'");
        await Assert.That(exception.Message).Contains("'win-arm64'");
        await Assert.That(exception.Message).Contains("build.runtimeIdentifiers");
        await Assert.That(exception.Message).Contains("Fix:");
    }

    [Test]
    public async Task A_glob_rid_key_in_the_archive_formats_map_fails_validation()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-*": "zip" } } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // Map keys are exact rids, so a pattern never stands in for the declared rids.
        await Assert.That(exception.Message).Contains("'win-*'");
        await Assert.That(exception.Message).Contains("win-x64");
    }

    [Test]
    public async Task Tar_xz_alone_in_the_rid_map_fails_for_a_windows_rid_naming_the_rid_and_the_fix()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": "tar.xz", "linux-x64": "tar.xz" } } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // Each rid gets its own check. Windows cannot produce tar.xz; Unix can, so it stays
        // out of the conflict and does not appear in the error text.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("win-x64");
        await Assert.That(exception.Message.Contains("linux-x64", StringComparison.Ordinal)).IsFalse();
        await Assert.That(exception.Message).Contains("Fix:");
        await Assert.That(exception.Message).Contains("'zip'");
    }

    [Test]
    public async Task Tar_xz_alone_in_the_rid_map_fails_for_a_portable_any_rid()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "any-x64": "tar.xz" } } ], "build": { "runtimeIdentifiers": ["any-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("any-x64");
        await Assert.That(exception.Message).Contains("tar.xz");
    }

    [Test]
    public async Task Tar_xz_alone_in_the_rid_map_validates_for_unix_rids()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "linux-x64": "tar.xz", "osx-arm64": "tar.xz" } } ], "build": { "runtimeIdentifiers": ["linux-x64", "osx-arm64"] } }""");

        _loader.Validate(manifest, ManifestFileAtTemp());

        IReadOnlyDictionary<string, string[]> perRid = manifest.Targets[0].ArchiveFormats.PerRid!;
        await Assert.That(perRid["linux-x64"]).IsEquivalentTo([ArchiveFormats.TarXz]);
        await Assert.That(perRid["osx-arm64"]).IsEquivalentTo([ArchiveFormats.TarXz]);
    }

    [Test]
    public async Task Zip_alongside_tar_xz_in_the_rid_map_validates_for_a_windows_rid()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": ["tar.xz", "zip"] } } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        _loader.Validate(manifest, ManifestFileAtTemp());

        await Assert.That(manifest.Targets[0].ArchiveFormats.PerRid!["win-x64"])
            .IsEquivalentTo([ArchiveFormats.TarXz, ArchiveFormats.Zip]);
    }

    [Test]
    public async Task An_unknown_format_in_the_rid_map_fails_validation_naming_the_rid_and_known_set()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "linux-x64": ["zip", "rar"] } } ], "build": { "runtimeIdentifiers": ["linux-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("linux-x64");
        await Assert.That(exception.Message).Contains("'rar'");
        await Assert.That(exception.Message).Contains("zip, tar.gz, tar.xz, none");
    }

    [Test]
    public async Task A_duplicated_format_in_the_rid_map_fails_validation_naming_the_rid()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": ["zip", "tar.gz", "zip"] } } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("win-x64");
        await Assert.That(exception.Message).Contains("'zip' more than once");
        await Assert.That(exception.Message.Contains("'tar.gz' more than once", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task An_empty_list_for_one_rid_in_the_archive_formats_map_fails_validation_naming_the_fix()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": [] } } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // The error names 'none' as the way to archive nothing for that rid. It also
        // names removing the entry, which keeps the defaults for that rid.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'win-x64'");
        await Assert.That(exception.Message).Contains("empty");
        await Assert.That(exception.Message).Contains("'none'");
        await Assert.That(exception.Message).Contains("remove the 'win-x64' entry");
    }

    [Test]
    public async Task A_partial_rid_map_validates_without_resolving_defaults_into_the_model()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveFormats": { "linux-x64": ["zip", "tar.gz"] } } ], "build": { "runtimeIdentifiers": ["linux-x64", "win-x64", "any-x64"] } }""");

        _loader.Validate(manifest, ManifestFileAtTemp());

        // Declared rids missing from the map stay absent in the model. The build stage
        // applies DefaultsFor for them at run time.
        await Assert.That(manifest.Targets[0].ArchiveFormats.Formats.Length).IsEqualTo(0);
        await Assert.That(manifest.Targets[0].ArchiveFormats.PerRid!.Count).IsEqualTo(1);
        await Assert.That(manifest.Targets[0].ArchiveFormats.PerRid!.ContainsKey("win-x64")).IsFalse();
        await Assert.That(manifest.Targets[0].ArchiveFormats.PerRid!.ContainsKey("any-x64")).IsFalse();
    }

    [Test]
    public async Task Archive_name_parses_to_the_declared_template()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveName": "{rid}-{project}-release" } ] }""");

        await Assert.That(manifest.Targets[0].ArchiveName).IsEqualTo("{rid}-{project}-release");
    }

    [Test]
    public async Task An_absent_archive_name_parses_to_null()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"] } ] }""");

        // Null tells the build stage to resolve the default '{project}-{rid}' template.
        await Assert.That(manifest.Targets[0].ArchiveName).IsNull();
    }

    [Test]
    public async Task An_unknown_archive_name_token_fails_validation_naming_the_key_and_token()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveName": "{project}-{target}" } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("archiveName");
        await Assert.That(exception.Message).Contains("{target}");
        await Assert.That(exception.Message).Contains("{project}, {rid}");
    }

    [Test]
    public async Task An_archive_name_without_rid_fails_validation_for_a_multi_rid_target()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveName": "{project}-release" } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // The error names the target, the key, and the fix. Two rids would collide on one path.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("archiveName");
        await Assert.That(exception.Message).Contains("{rid}");
        await Assert.That(exception.Message).Contains("collide");
        await Assert.That(exception.Message).Contains("Fix:");
    }

    [Test]
    public async Task An_archive_name_without_rid_validates_for_a_single_rid_target()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveName": "{project}-release" } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        _loader.Validate(manifest, ManifestFileAtTemp());
    }

    [Test]
    public async Task A_separator_in_an_archive_name_template_fails_validation_naming_the_key_and_fix()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveName": "../{project}-{rid}" } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // A separator would let the resolved stem escape the release folder.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("archiveName");
        await Assert.That(exception.Message).Contains("../{project}-{rid}");
        await Assert.That(exception.Message).Contains("plain archive file name");
        await Assert.That(exception.Message).Contains("Fix:");
    }

    [Test]
    public async Task An_empty_archive_name_template_fails_validation()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveName": "" } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("archiveName");
        await Assert.That(exception.Message).Contains("plain archive file name");
    }

    [Test]
    public async Task A_separator_in_a_rid_fails_the_resolved_archive_stem()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "archiveName": "{project}-{rid}" } ], "build": { "runtimeIdentifiers": ["../evil"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // The template is clean; substitution itself smuggles the separator into the stem.
        await Assert.That(exception.Message).Contains("archiveName");
        await Assert.That(exception.Message).Contains("'../evil'");
        await Assert.That(exception.Message).Contains("App-../evil");
        await Assert.That(exception.Message).Contains("plain archive file name");
    }

    [Test]
    public async Task Two_executables_targets_resolving_to_the_same_stem_fail_validation_naming_both()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveName": "release-{rid}" }, { "project": "src/Beta/Beta.csproj", "kinds": ["executables"], "archiveName": "release-{rid}" } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // The later target would overwrite - and its stale sweep would delete - the earlier
        // target's archive under the shared stem.
        await Assert.That(exception.Message).Contains("src/Alpha/Alpha.csproj");
        await Assert.That(exception.Message).Contains("src/Beta/Beta.csproj");
        await Assert.That(exception.Message).Contains("release-win-x64");
        await Assert.That(exception.Message).Contains("archiveName");
        await Assert.That(exception.Message).Contains("Fix:");
    }

    [Test]
    public async Task Distinct_archive_stems_across_targets_validate()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveName": "release-{rid}" }, { "project": "src/Beta/Beta.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        _loader.Validate(manifest, ManifestFileAtTemp());
    }

    [Test]
    public async Task A_project_split_across_kinds_keeps_its_shared_default_stem()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"] }, { "project": "src/App/App.csproj", "kinds": ["lib-package"] } ], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        // Only the executables target writes archives, so the shared default stem is no
        // collision between two archive writers.
        _loader.Validate(manifest, ManifestFileAtTemp());
    }

    [Test]
    public async Task The_resolver_substitutes_known_tokens_without_an_extension()
    {
        await Assert.That(
                ArchiveNameTemplate.Resolve(ArchiveNameTemplate.Default, "Alpha", "win-x64"))
            .IsEqualTo("Alpha-win-x64");
        await Assert.That(
                ArchiveNameTemplate.Resolve("{rid}-{project}-release", "Alpha", "linux-x64"))
            .IsEqualTo("linux-x64-Alpha-release");
    }

    [Test]
    public async Task Extra_files_parse_with_a_source_and_an_optional_destination()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "LICENSE.txt" }, { "source": "config/app.json" } ] } ] }""");

        await Assert.That(manifest.Targets[0].ExtraFiles.Length).IsEqualTo(2);
        await Assert.That(manifest.Targets[0].ExtraFiles[0].Source).IsEqualTo("docs/LICENSE.txt");
        await Assert.That(manifest.Targets[0].ExtraFiles[0].Destination).IsEqualTo("LICENSE.txt");
        await Assert.That(manifest.Targets[0].ExtraFiles[1].Destination).IsNull();
    }

    [Test]
    public async Task An_absent_extra_files_key_yields_an_empty_list()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"] } ] }""");

        await Assert.That(manifest.Targets[0].ExtraFiles.Length).IsEqualTo(0);
    }

    [Test]
    public async Task An_empty_extra_file_source_fails_parse_naming_the_target_and_key()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "  " } ] } ] }"""));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("'source'");
    }

    [Test]
    public async Task A_parent_segment_extra_file_destination_fails_parse_naming_the_destination()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/notes.txt", "destination": "../secret.txt" } ] } ] }"""));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("../secret.txt");
        await Assert.That(exception.Message).Contains("'..'");
    }

    [Test]
    public async Task A_rooted_extra_file_destination_fails_parse()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/notes.txt", "destination": "/etc/notes.txt" } ] } ] }"""));

        await Assert.That(exception.Message).Contains("/etc/notes.txt");
        await Assert.That(exception.Message).Contains("normalized archive-relative path");
    }

    [Test]
    public async Task A_non_normalized_extra_file_destination_fails_parse()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "./LICENSE.txt" } ] } ] }"""));

        await Assert.That(exception.Message).Contains("./LICENSE.txt");
        await Assert.That(exception.Message).Contains("normalized archive-relative path");
    }

    [Test]
    public async Task An_extra_file_destination_with_an_embedded_nul_fails_parse()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "docs/\u0000LICENSE.txt" } ] } ] }"""));

        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("normalized archive-relative path");
    }

    [Test]
    public async Task A_duplicate_extra_file_destination_fails_parse_naming_the_target_key_and_destination()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "LICENSE.txt" }, { "source": "other/LICENSE.txt", "destination": "LICENSE.txt" } ] } ] }"""));

        // Both the declared form and the default source file name feed the same uniqueness check.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("LICENSE.txt");
        await Assert.That(exception.Message).Contains("more than once");
    }

    [Test]
    public async Task A_duplicate_defaulted_extra_file_destination_fails_parse()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/LICENSE.txt" }, { "source": "other/LICENSE.txt" } ] } ] }"""));

        await Assert.That(exception.Message).Contains("LICENSE.txt");
        await Assert.That(exception.Message).Contains("more than once");
    }

    [Test]
    public async Task A_null_extra_file_entry_fails_parse_naming_the_target_and_key()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ null ] } ] }"""));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task An_extra_file_source_with_no_file_name_fails_parse()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "///" } ] } ] }"""));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("'source'");
        await Assert.That(exception.Message).Contains("no file name");
    }

    [Test]
    public async Task An_extra_file_destination_through_another_destination_fails_parse()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "docs" }, { "source": "other/LICENSE.txt", "destination": "docs/LICENSE.txt" } ] } ] }"""));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("docs/LICENSE.txt");
        await Assert.That(exception.Message).Contains("conflicts");
    }

    [Test]
    public async Task Sibling_extra_file_destinations_parse()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "a/one.txt", "destination": "docs/one.txt" }, { "source": "b/two.txt", "destination": "docs/two.txt" } ] } ] }""");

        await Assert.That(manifest.Targets[0].ExtraFiles.Length).IsEqualTo(2);
    }

    [Test]
    public async Task Case_variant_extra_file_destinations_fail_parse_for_a_windows_rid()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "one/Tool.exe", "destination": "Tool.exe" }, { "source": "two/tool.exe", "destination": "tool.exe" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] } }"""));

        await Assert.That(exception.Message).Contains("'extraFiles'");
        await Assert.That(exception.Message).Contains("tool.exe");
        await Assert.That(exception.Message).Contains("more than once");
    }

    [Test]
    public async Task Case_variant_extra_file_destinations_parse_for_a_unix_rid()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "one/Tool.exe", "destination": "Tool.exe" }, { "source": "two/tool.exe", "destination": "tool.exe" } ] } ], "build": { "runtimeIdentifiers": ["linux-x64"] } }""");

        await Assert.That(manifest.Targets[0].ExtraFiles.Length).IsEqualTo(2);
    }

    [Test]
    public async Task Two_targets_resolving_to_the_same_stem_for_different_rids_fail_validation()
    {
        Manifest manifest = _loader.Parse(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] }, { "project": "src/Alpha-win/Alpha-win.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64", "x64"] } }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Validate(manifest, ManifestFileAtTemp()));

        // Alpha at win-x64 and Alpha-win at x64 both resolve to Alpha-win-x64, one archive path.
        await Assert.That(exception.Message).Contains("src/Alpha/Alpha.csproj");
        await Assert.That(exception.Message).Contains("src/Alpha-win/Alpha-win.csproj");
        await Assert.That(exception.Message).Contains("Alpha-win-x64");
    }

    [Test]
    public async Task An_unknown_member_in_an_extra_file_entry_fails_strict_parse()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => _loader.Parse(
                """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"], "extraFiles": [ { "source": "docs/LICENSE.txt", "extra": true } ] } ] }"""));

        // The new field joins the strict parse path without opening it for typos.
        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("extra");
    }

    [Test]
    public async Task Executable_kind_disagreeing_with_the_evaluated_output_type_fails_validation()
    {
        StubProjectInfoProvider provider = new("Library");
        ManifestLoader providerLoader = new(provider);
        Manifest manifest = providerLoader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"] } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => providerLoader.Validate(manifest, ManifestFileAtTemp()));

        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains("OutputType 'Library'");
        await Assert.That(provider.EvaluationReads).IsEqualTo(1);
    }

    [Test]
    public async Task Executable_kind_agreeing_with_the_evaluated_output_type_validates()
    {
        StubProjectInfoProvider provider = new("Exe");
        ManifestLoader providerLoader = new(provider);
        Manifest manifest = providerLoader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables"] } ] }""");

        providerLoader.Validate(manifest, ManifestFileAtTemp());

        await Assert.That(provider.EvaluationReads).IsEqualTo(1);
    }

    [Test]
    public async Task Package_kind_target_never_consults_the_project_evaluation()
    {
        StubProjectInfoProvider provider = new("Library");
        ManifestLoader providerLoader = new(provider);
        Manifest manifest = providerLoader.Parse(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ] }""");

        providerLoader.Validate(manifest, ManifestFileAtTemp());

        // The cross-check keys on the declared kinds: neither kind is declared, so the
        // evaluation pass never runs.
        await Assert.That(provider.EvaluationReads).IsEqualTo(0);
    }

    [Test]
    public async Task A_target_declaring_both_kinds_is_answered_by_one_evaluation_pass()
    {
        StubProjectInfoProvider provider = new();
        ManifestLoader providerLoader = new(provider);
        Manifest manifest = providerLoader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["executables", "tool-package"] } ] }""");

        providerLoader.Validate(manifest, ManifestFileAtTemp());

        // The OutputType and PackAsTool cross-checks share one pass over the project file.
        await Assert.That(provider.EvaluationReads).IsEqualTo(1);
    }

    [Test]
    public async Task Tool_package_kind_without_pack_as_tool_fails_validation_naming_the_fix()
    {
        StubProjectInfoProvider provider = new(packAsTool: false);
        ManifestLoader providerLoader = new(provider);
        Manifest manifest = providerLoader.Parse(
            """{ "targets": [ { "project": "src/App/App.csproj", "kinds": ["tool-package"] } ] }""");

        ManifestException exception = Capture.Exception<ManifestException>(
            () => providerLoader.Validate(manifest, ManifestFileAtTemp()));

        // The error names the target, the property, and a declaration site that does not
        // assume the project file: the property commonly lives in an imported props file.
        await Assert.That(exception.Message).Contains("src/App/App.csproj");
        await Assert.That(exception.Message).Contains(ArtifactKinds.ToolPackage);
        await Assert.That(exception.Message).Contains("PackAsTool");
        await Assert.That(exception.Message).Contains("Directory.Build.props");
        await Assert.That(provider.EvaluationReads).IsEqualTo(1);
    }

    private static FileInfo ManifestFileAtTemp() =>
        new(Path.Combine(Path.GetTempPath(), "releasegen.json"));
}
