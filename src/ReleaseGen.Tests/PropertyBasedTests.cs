using CliInvoke.Core;
using FsCheck;
using FsCheck.Fluent;
using ReleaseGenLib;
using ReleaseGenLib.Exceptions;
using ReleaseGenLib.Models;

namespace ReleaseGen.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// FsCheck property-based tests for pure code, the manifest parser, the build and timeout
/// resolvers, and the archive-format converter. Each property runs many generated inputs
/// through the real production code and shrinks a failing case to a minimal reproducer.
/// The manifest fuzz test also covers arbitrary JSON trees. Parsing and validation may
/// succeed or throw <see cref="ManifestException"/>; any other exception fails the test.
/// </summary>
public class PropertyBasedTests
{
    private static readonly Config PropertyConfig = Config.QuickThrowOnFailure
        .WithMaxTest(200)
        .WithQuietOnSuccess(true);

    private static readonly char[] SafeNameCharacters =
        [.. "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_"];

    private static readonly char[] JsonTextCharacters =
        [.. "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_./:*?\"\\ \t\u00e9"];

    private static readonly string[] JsonKeys =
    [
        "targets", "build", "test", "publish", "packaging",
        "project", "kinds", "archiveFormats", "archiveName", "extraFiles",
        "preset", "runtimeIdentifiers", "publishAot", "publishTrimmed", "readyToRun",
        "selfContained", "singleFile", "debug", "timeout", "archiveTimeout",
        "source", "destination", "sources", "projects", "skipDuplicates",
        "unknown", "",
    ];

    [Test]
    public async Task Manifest_parse_and_validate_surface_only_manifest_exceptions_for_arbitrary_json()
    {
        ManifestLoader loader = new(new StubProjectInfoProvider());
        FileInfo manifestFile = new(Path.Combine(Path.GetTempPath(), ManifestLoader.ManifestFileName));
        Arbitrary<string> jsonText = ArbitraryJsonText();

        await Assert.That(() =>
            Prop.ForAll(jsonText, json =>
            {
                try
                {
                    Manifest manifest = loader.Parse(json);
                    loader.Validate(manifest, manifestFile);
                }
                catch (ManifestException)
                {
                    // Rejecting malformed input with the house exception type is expected.
                }

                return true;
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    [Test]
    public async Task Archive_format_defaults_match_the_rid_os_family()
    {
        Arbitrary<string> rids = ArbitraryRids();

        await Assert.That(() =>
            Prop.ForAll(rids, rid =>
            {
                bool windowsFamily =
                    rid.StartsWith("win", StringComparison.OrdinalIgnoreCase) ||
                    rid.StartsWith("any-", StringComparison.OrdinalIgnoreCase);

                string[] defaults = ArchiveFormats.DefaultsFor(rid);

                return ArchiveFormats.IsWindowsFamily(rid) == windowsFamily &&
                       ArchiveFormats.SupportsTarXz(rid) == !windowsFamily &&
                       defaults.Contains(ArchiveFormats.Zip, StringComparer.Ordinal) &&
                       defaults.Contains(ArchiveFormats.TarGz, StringComparer.Ordinal) == !windowsFamily &&
                       !defaults.Contains(ArchiveFormats.TarXz, StringComparer.Ordinal) &&
                       !defaults.Contains(ArchiveFormats.None, StringComparer.Ordinal) &&
                       defaults.All(ArchiveFormats.IsKnown);
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    [Test]
    public async Task Archive_name_resolution_of_a_valid_template_stays_a_plain_file_name()
    {
        Arbitrary<string> templates = ArbitraryTemplates();
        Arbitrary<string> safeNames = ArbitrarySafeNames();

        await Assert.That(() =>
            Prop.ForAll(templates, safeNames, safeNames, (template, project, rid) =>
            {
                ArchiveNameTemplate.Validate(template, ridCount: 2, target: "src/App/App.csproj");

                string resolved = ArchiveNameTemplate.Resolve(template, project, rid);

                return ArchiveNameTemplate.IsPlainFileName(resolved) &&
                       resolved.Contains(project, StringComparison.Ordinal) &&
                       resolved.Contains(rid, StringComparison.Ordinal) &&
                       !resolved.Contains(ArchiveNameTemplate.ProjectToken, StringComparison.Ordinal) &&
                       !resolved.Contains(ArchiveNameTemplate.RidToken, StringComparison.Ordinal);
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    [Test]
    public async Task Single_file_default_follows_preset_os_and_zip_archive_rules()
    {
        Arbitrary<string> presets = Arb.From(Gen.Elements(BuildPreset.All));
        Arbitrary<string> formats = Arb.From(Gen.Elements(ArchiveFormats.All));
        Arbitrary<bool> booleans = Arb.From(Gen.Elements(false, true));

        await Assert.That(() =>
            Prop.ForAll(presets, formats, booleans, (preset, format, isWindows) =>
            {
                PublishSwitchSet switches = BuildSwitchResolver.Resolve(
                    preset, new ManifestBuildSection(), format, isWindows);

                bool expectsSingleFile =
                    !string.Equals(preset, BuildPreset.None, StringComparison.Ordinal) &&
                    (!isWindows || string.Equals(format, ArchiveFormats.Zip, StringComparison.Ordinal));

                return switches.PublishSingleFile == (expectsSingleFile ? true : null);
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    [Test]
    public async Task Explicit_manifest_overrides_always_win_over_preset_defaults()
    {
        await Assert.That(() =>
            Prop.ForAll<bool>(value =>
            {
                ManifestBuildSection section = new()
                {
                    PublishAot = value,
                    PublishTrimmed = value,
                    PublishReadyToRun = value,
                    SelfContained = value,
                    SingleFile = value,
                };

                foreach (string preset in BuildPreset.All)
                {
                    foreach (string format in ArchiveFormats.All)
                    {
                        foreach (bool isWindows in new[] { false, true })
                        {
                            PublishSwitchSet switches = BuildSwitchResolver.Resolve(
                                preset, section, format, isWindows);

                            if (switches.PublishAot != value ||
                                switches.PublishTrimmed != value ||
                                switches.PublishReadyToRun != value ||
                                switches.SelfContained != value ||
                                switches.PublishSingleFile != value)
                            {
                                return false;
                            }
                        }
                    }
                }

                return true;
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    [Test]
    public async Task Unknown_preset_names_are_rejected_by_the_resolver()
    {
        await Assert.That(() =>
            Prop.ForAll<string>(preset =>
            {
                if (BuildPreset.IsKnown(preset))
                {
                    return BuildSwitchResolver.Resolve(
                        preset, new ManifestBuildSection(), ArchiveFormats.Zip) is not null;
                }

                try
                {
                    _ = BuildSwitchResolver.Resolve(
                        preset, new ManifestBuildSection(), ArchiveFormats.Zip);
                    return false;
                }
                catch (BuildStageException)
                {
                    return true;
                }
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    [Test]
    public async Task Stage_timeout_resolution_follows_precedence_and_formats_the_bound()
    {
        Arbitrary<int?> optionalTimeout = ArbitraryOptionalTimeout();

        await Assert.That(() =>
            Prop.ForAll(optionalTimeout, optionalTimeout, (manifestTimeout, overrideTimeout) =>
            {
                foreach (StageTimeoutResolver.StageKind stage in Enum.GetValues<StageTimeoutResolver.StageKind>())
                {
                    int expected = overrideTimeout
                        ?? manifestTimeout
                        ?? StageTimeoutResolver.DefaultTimeoutSeconds(stage);

                    if (expected < 0 || expected > StageTimeoutResolver.MaxStageTimeoutSeconds)
                    {
                        try
                        {
                            _ = StageTimeoutResolver.Resolve(stage, manifestTimeout, overrideTimeout);
                            return false;
                        }
                        catch (ArgumentOutOfRangeException)
                        {
                            continue;
                        }
                    }

                    ProcessExitConfiguration configuration =
                        StageTimeoutResolver.Resolve(stage, manifestTimeout, overrideTimeout);

                    string expectedBound = expected == 0 ? "none" : $"{expected}s";

                    if (StageTimeoutResolver.FormatBound(configuration) != expectedBound)
                    {
                        return false;
                    }

                    if (expected == 0)
                    {
                        if (configuration.TimeoutPolicy.Enabled)
                        {
                            return false;
                        }
                    }
                    else if (!configuration.TimeoutPolicy.Enabled ||
                             configuration.TimeoutPolicy.TimeoutThreshold != TimeSpan.FromSeconds(expected))
                    {
                        return false;
                    }
                }

                return true;
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    [Test]
    public async Task Archive_formats_converter_round_trips_every_spec_shape()
    {
        JsonSerializerOptions options = new() { Converters = { new ArchiveFormatsConverter() } };
        Arbitrary<ArchiveFormatsSpec> specs = ArbitraryArchiveFormatsSpecs();

        await Assert.That(() =>
            Prop.ForAll(specs, spec =>
            {
                string json = JsonSerializer.Serialize(spec, options);
                ArchiveFormatsSpec? parsed = JsonSerializer.Deserialize<ArchiveFormatsSpec>(json, options);
                return parsed is not null && SpecsEqual(spec, parsed);
            }).Check(PropertyConfig)).ThrowsNothing();
    }

    private static bool SpecsEqual(ArchiveFormatsSpec expected, ArchiveFormatsSpec actual)
    {
        if (expected.PerRid is null)
        {
            return actual.PerRid is null &&
                   actual.Formats.SequenceEqual(expected.Formats, StringComparer.Ordinal);
        }

        if (actual.PerRid is null ||
            actual.Formats.Length != 0 ||
            actual.PerRid.Count != expected.PerRid.Count)
        {
            return false;
        }

        foreach ((string rid, string[] formats) in expected.PerRid)
        {
            if (!actual.PerRid.TryGetValue(rid, out string[]? actualFormats) ||
                !actualFormats.SequenceEqual(formats, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static Arbitrary<string> ArbitrarySafeNames() =>
        Arb.From(Gen.ArrayOf(Gen.Elements(SafeNameCharacters))
            .Select(static chars => "x" + new string(chars)));

    private static Arbitrary<string> ArbitraryTemplates()
    {
        Gen<string> literal = Gen.ArrayOf(Gen.Elements(SafeNameCharacters))
            .Select(static chars => new string(chars));

        return Arb.From(literal.SelectMany(static text => Gen.Elements(
            $"{text}{ArchiveNameTemplate.ProjectToken}-{ArchiveNameTemplate.RidToken}",
            $"{ArchiveNameTemplate.RidToken}-{text}{ArchiveNameTemplate.ProjectToken}",
            $"{ArchiveNameTemplate.ProjectToken}{ArchiveNameTemplate.RidToken}{text}",
            $"{text}-{ArchiveNameTemplate.ProjectToken}-{ArchiveNameTemplate.RidToken}-end")));
    }

    private static Arbitrary<string> ArbitraryRids()
    {
        Gen<string> text = Gen.ArrayOf(Gen.Elements(JsonTextCharacters))
            .Select(static chars => new string(chars));

        Gen<string> samples = Gen.Elements(
            "", "win", "WIN", "Windows", "win-x64", "any-", "ANY-arm64", "any-x64",
            "linux-x64", "osx-arm64");

        return Arb.From(Gen.OneOf(samples, text));
    }

    private static Arbitrary<int?> ArbitraryOptionalTimeout()
    {
        Gen<int?> fixedValues = Gen.Elements<int?>(
            0, 1, 59, 60, 300, 600, 3599, 3600, 43200, 43201, -1, int.MinValue, int.MaxValue);

        Gen<int?> rangedValues = Gen.Choose(-10, StageTimeoutResolver.MaxStageTimeoutSeconds + 10)
            .Select(static value => (int?)value);

        return Arb.From(Gen.OneOf(Gen.Constant<int?>(null), fixedValues, rangedValues));
    }

    private static Arbitrary<ArchiveFormatsSpec> ArbitraryArchiveFormatsSpecs()
    {
        Gen<string> text = Gen.ArrayOf(Gen.Elements(JsonTextCharacters))
            .Select(static chars => new string(chars));
        Gen<string[]> formatList = Gen.ArrayOf(text);

        Gen<ArchiveFormatsSpec> flat = formatList
            .Select(static formats => new ArchiveFormatsSpec(formats));

        Gen<(string Rid, string[] Formats)> entry = text.SelectMany(
            rid => formatList.Select(formats => (rid, formats)));

        Gen<ArchiveFormatsSpec> perRid = Gen.ArrayOf(entry)
            .Select(static entries =>
            {
                Dictionary<string, string[]> map = new(StringComparer.Ordinal);

                foreach ((string rid, string[] formats) in entries)
                {
                    map.TryAdd(rid, formats);
                }

                return new ArchiveFormatsSpec(map);
            });

        return Arb.From(Gen.OneOf(flat, perRid));
    }

    private static Arbitrary<string> ArbitraryJsonText()
    {
        Gen<JsonNode?> nodes = ArbitraryJsonNode(depth: 3);

        return Arb.From(nodes.Select(static node =>
            node is null ? "null" : node.ToJsonString()));
    }

    private static Gen<JsonNode?> ArbitraryJsonNode(int depth)
    {
        Gen<JsonNode?> scalar = Gen.OneOf(
            Gen.Constant<JsonNode?>(null),
            Gen.Elements<JsonNode?>(
                JsonValue.Create(true),
                JsonValue.Create(false),
                JsonValue.Create(0),
                JsonValue.Create(1),
                JsonValue.Create(-1),
                JsonValue.Create(""),
                JsonValue.Create("zip"),
                JsonValue.Create("tar.gz"),
                JsonValue.Create("win-x64"),
                JsonValue.Create("null")),
            Gen.Choose(-100, 100).Select(static value => (JsonNode?)JsonValue.Create(value)));

        if (depth <= 0)
        {
            return scalar;
        }

        Gen<int> smallLength = Gen.Choose(0, 4);

        Gen<JsonNode?> array = smallLength
            .SelectMany(length => Gen.ArrayOf(ArbitraryJsonNode(depth - 1), length))
            .Select(static items =>
            {
                JsonArray result = [];

                foreach (JsonNode? item in items)
                {
                    result.Add(item?.DeepClone());
                }

                return (JsonNode?)result;
            });

        Gen<(string Key, JsonNode? Value)> pair = Gen.Elements(JsonKeys)
            .SelectMany(key => ArbitraryJsonNode(depth - 1)
                .Select(value => (key, value)));

        Gen<JsonNode?> obj = smallLength
            .SelectMany(length => Gen.ArrayOf(pair, length))
            .Select(static pairs =>
            {
                JsonObject result = new();

                foreach ((string key, JsonNode? value) in pairs)
                {
                    result[key] = value?.DeepClone();
                }

                return (JsonNode?)result;
            });

        return Gen.OneOf(scalar, array, obj);
    }
}
