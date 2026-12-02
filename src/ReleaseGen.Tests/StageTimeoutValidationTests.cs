using Microsoft.Extensions.DependencyInjection;
using ReleaseGenLib.Exceptions;

namespace ReleaseGen.Tests;

using ReleaseGenLib;
using ReleaseGenLib.Models;

/// <summary>
/// The Manifest's Stage timeout contract in the loader: values outside the allowed range fail
/// validation naming the section, the three advisory warning classes are emitted but never
/// block, and a target-level <c>timeout</c> key is rejected by strict parsing because timeouts
/// belong to Stage sections only.
/// </summary>
[ReleaseGenDi]
public class StageTimeoutValidationTests
{
    private readonly ManifestLoader _loader;

    public StageTimeoutValidationTests(ServiceProvider services)
    {
        _loader = services.GetRequiredService<ManifestLoader>();
    }

    [Test]
    public async Task A_timeout_above_the_cap_is_rejected_for_every_stage_section()
    {
        foreach (string section in new[] { "build", "test", "packaging", "publish" })
        {
            string json = $$""" { "targets": [], "{{section}}": { "timeout": 43201 } } """;

            ManifestException exception = Capture.Exception<ManifestException>(
                () => ParseAndValidate(json));

            await Assert.That(exception.Message).Contains($"'{section}' section");
            await Assert.That(exception.Message).Contains("43201");
            await Assert.That(exception.Message).Contains("outside the allowed 0 through 43200 range");
        }
    }

    [Test]
    public async Task An_explicit_null_packaging_section_fails_validation_with_a_manifest_error()
    {
        // The section is optional by absence; an explicit null is a manifest mistake and must
        // fail validation, not surface the loader's NullReferenceException.
        ManifestException exception = Capture.Exception<ManifestException>(
            () => ParseAndValidate(""" { "targets": [], "packaging": null } """));

        await Assert.That(exception.Message).Contains("Manifest validation failed");
        await Assert.That(exception.Message).Contains("'packaging' section");
        await Assert.That(exception.Message).Contains("null");
    }

    [Test]
    public async Task A_negative_timeout_is_rejected_naming_the_offending_value()
    {
        ManifestException exception = Capture.Exception<ManifestException>(
            () => ParseAndValidate(""" { "targets": [], "build": { "timeout": -1 } } """));

        await Assert.That(exception.Message).Contains("'build' section");
        await Assert.That(exception.Message).Contains("-1");
    }

    [Test]
    public async Task Archive_timeout_outside_one_through_3600_is_rejected()
    {
        foreach (int value in new[] { -1, 0, 3601 })
        {
            string json = $$""" { "targets": [], "build": { "archiveTimeout": {{value}} } } """;

            ManifestException exception = Capture.Exception<ManifestException>(
                () => ParseAndValidate(json));

            await Assert.That(exception.Message).Contains("'build' section");
            await Assert.That(exception.Message).Contains("'archiveTimeout'");
            await Assert.That(exception.Message).Contains("outside the allowed 1 through 3600 range");
        }
    }

    [Test]
    public async Task Archive_timeout_inside_the_range_is_accepted()
    {
        Manifest defaults = ParseAndValidate(""" { "targets": [], "build": { "archiveTimeout": 600 } } """);
        Manifest cap = ParseAndValidate(""" { "targets": [], "build": { "archiveTimeout": 3600 } } """);

        await Assert.That(defaults.Build.ArchiveTimeout).IsEqualTo(600);
        await Assert.That(cap.Build.ArchiveTimeout).IsEqualTo(3600);
    }

    [Test]
    public async Task The_cap_itself_is_accepted_with_the_high_threshold_warning()
    {
        List<string> warnings = CollectWarnings();

        // The cap is legal, and being at or above the 3600-second threshold it carries the
        // high advisory warning - a warning never blocks the load.
        ParseAndValidate(""" { "targets": [], "build": { "timeout": 43200 } } """);

        await Assert.That(warnings.Count).IsEqualTo(1);
        await Assert.That(warnings[0]).Contains("at or above the 3600-second advisory threshold");
    }

    [Test]
    public async Task An_explicit_zero_warns_without_blocking_the_run()
    {
        List<string> warnings = CollectWarnings();

        ParseAndValidate(""" { "targets": [], "packaging": { "timeout": 0 } } """);

        await Assert.That(warnings.Count).IsEqualTo(1);
        await Assert.That(warnings[0]).Contains("'packaging' section");
        await Assert.That(warnings[0]).Contains("0");
        await Assert.That(warnings[0]).Contains("unbounded");
    }

    [Test]
    public async Task A_timeout_under_60_seconds_warns()
    {
        List<string> warnings = CollectWarnings();

        ParseAndValidate(""" { "targets": [], "test": { "timeout": 30 } } """);

        await Assert.That(warnings.Count).IsEqualTo(1);
        await Assert.That(warnings[0]).Contains("'test' section");
        await Assert.That(warnings[0]).Contains("30 seconds");
        await Assert.That(warnings[0]).Contains("under the 60-second advisory threshold");
    }

    [Test]
    public async Task A_timeout_at_or_above_3600_seconds_warns()
    {
        List<string> warnings = CollectWarnings();

        ParseAndValidate(""" { "targets": [], "publish": { "timeout": 3600 } } """);

        await Assert.That(warnings.Count).IsEqualTo(1);
        await Assert.That(warnings[0]).Contains("'publish' section");
        await Assert.That(warnings[0]).Contains("3600 seconds");
        await Assert.That(warnings[0]).Contains("at or above the 3600-second advisory threshold");
    }

    [Test]
    public async Task Ordinary_values_and_absent_keys_do_not_warn()
    {
        List<string> warnings = CollectWarnings();

        ParseAndValidate(
            """ { "targets": [], "build": { "timeout": 60 }, "test": { "timeout": 3599 } } """);

        await Assert.That(warnings).IsEmpty();
    }

    [Test]
    public async Task A_target_level_timeout_key_fails_strict_parse()
    {
        // Timeouts are Stage-section keys: strict parsing rejects the target-level key by name
        // instead of silently accepting a per-target override.
        ManifestException exception = Capture.Exception<ManifestException>(() => _loader.Parse(
            """ { "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"], "timeout": 30 } ] } """));

        await Assert.That(exception.Message).Contains("Manifest parse failed");
        await Assert.That(exception.Message).Contains("timeout");
    }

    private Manifest ParseAndValidate(string json)
    {
        Manifest manifest = _loader.Parse(json);
        _loader.Validate(manifest, new FileInfo(Path.Combine(Path.GetTempPath(), "releasegen.json")));
        return manifest;
    }

    private List<string> CollectWarnings()
    {
        List<string> warnings = [];
        _loader.WarningSink = warnings.Add;
        return warnings;
    }
}
