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
/// through the real production code. Properties using FsCheck's default <c>bool</c> and
/// <c>string</c> arbitraries shrink a failing case to a minimal reproducer; custom
/// generators based on <c>Arb.From(gen)</c> do not shrink unless they supply a shrinker.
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
    public async Task Manifest_parse_and_validate_surface_only_manifest_exceptions_for_manifest_shaped_json()
    {
        ManifestLoader loader = new(new StubProjectInfoProvider());
        FileInfo manifestFile = new(Path.Combine(Path.GetTempPath(), ManifestLoader.ManifestFileName));
        Arbitrary<string> jsonText = ArbitraryManifestJson();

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

    private static Arbitrary<string> ArbitraryManifestJson()
    {
        Gen<JsonObject> manifests = Gen.OneOf(
            Gen.Constant(0).Select(static _ => ManifestScaffold()),
            VaryProject(),
            VaryKinds(),
            VaryArchiveName(),
            VaryArchiveFormats(),
            VaryRuntimeIdentifiers(),
            VaryTargets(),
            VaryExtraFiles(),
            VarySections(),
            VaryTimeouts());

        return Arb.From(manifests.Select(static manifest => manifest.ToJsonString()));
    }

    private static JsonObject ManifestScaffold() =>
        new()
        {
            ["targets"] = new JsonArray(
                new JsonObject
                {
                    ["project"] = "src/App/App.csproj",
                    ["kinds"] = new JsonArray(JsonValue.Create(ArtifactKinds.Executables)),
                    ["archiveFormats"] = new JsonArray(JsonValue.Create(ArchiveFormats.Zip)),
                    ["archiveName"] = $"{ArchiveNameTemplate.ProjectToken}-{ArchiveNameTemplate.RidToken}",
                    ["extraFiles"] = new JsonArray(),
                }),
            ["build"] = new JsonObject
            {
                ["runtimeIdentifiers"] = new JsonArray(
                    JsonValue.Create("linux-x64"),
                    JsonValue.Create("win-x64")),
            },
        };

    private static JsonObject FirstTarget(JsonObject manifest) =>
        manifest["targets"]!.AsArray()[0]!.AsObject();

    private static JsonObject CreateTarget(string project, params string[] kinds)
    {
        JsonArray kindNodes = [];
        foreach (string kind in kinds)
        {
            kindNodes.Add(JsonValue.Create(kind));
        }

        return new JsonObject
        {
            ["project"] = project,
            ["kinds"] = kindNodes,
        };
    }

    private static JsonArray JsonStringArray(params string[] values)
    {
        JsonArray array = [];
        foreach (string value in values)
        {
            array.Add(JsonValue.Create(value));
        }

        return array;
    }

    private static JsonArray JsonNullableStringArray(IEnumerable<string?> values)
    {
        JsonArray array = [];
        foreach (string? value in values)
        {
            array.Add(value is null ? null : JsonValue.Create(value));
        }

        return array;
    }

    private static Gen<JsonObject> VaryProject()
    {
        Gen<string> projects = Gen.Elements(
            "App.csproj",
            "src/App/App.csproj",
            "src/Lib/Lib.csproj",
            "src/Missing",
            "");

        return projects.Select(static project =>
        {
            JsonObject manifest = ManifestScaffold();
            FirstTarget(manifest)["project"] = project;
            return manifest;
        });
    }

    private static Gen<JsonObject> VaryKinds()
    {
        Gen<string> kind = Gen.Elements(
            ArtifactKinds.Executables,
            ArtifactKinds.LibPackage,
            ArtifactKinds.ToolPackage,
            "unknown",
            "Executables",
            "");

        Gen<string[]?> generated = Gen.Choose(0, 4)
            .SelectMany(length => Gen.ArrayOf(kind, length))
            .Select(static kinds => (string[]?)kinds);

        Gen<string[]?> fixedKinds = Gen.Elements<string[]?>(
            null,
            [],
            [ArtifactKinds.Executables],
            [ArtifactKinds.LibPackage],
            [ArtifactKinds.ToolPackage],
            [ArtifactKinds.Executables, ArtifactKinds.ToolPackage],
            [ArtifactKinds.Executables, ArtifactKinds.LibPackage],
            ["unknown"]);

        return Gen.OneOf(generated, fixedKinds).Select(static kinds =>
        {
            JsonObject manifest = ManifestScaffold();
            FirstTarget(manifest)["kinds"] = kinds is null ? null : JsonStringArray(kinds);
            return manifest;
        });
    }

    private static Gen<JsonObject> VaryArchiveName()
    {
        Gen<string?> names = Gen.OneOf(
            Gen.Constant<string?>(null),
            Gen.Elements<string?>(
                ArchiveNameTemplate.Default,
                ArchiveNameTemplate.RidToken,
                ArchiveNameTemplate.ProjectToken,
                "release-{project}-{rid}",
                "{unknown}-{rid}",
                "nested/{project}-{rid}",
                "",
                ".",
                "..",
                "bad*name-{rid}"));

        return names.Select(static name =>
        {
            JsonObject manifest = ManifestScaffold();
            FirstTarget(manifest)["archiveName"] = name;
            return manifest;
        });
    }

    private static Gen<JsonObject> VaryArchiveFormats()
    {
        Gen<string> format = Gen.Elements(
            ArchiveFormats.Zip,
            ArchiveFormats.TarGz,
            ArchiveFormats.TarXz,
            ArchiveFormats.None,
            "rar",
            "",
            "ZIP");

        Gen<JsonNode?> flatString = format
            .Select(static value => (JsonNode?)JsonValue.Create(value));

        Gen<JsonNode?> flatList = Gen.Choose(0, 4)
            .SelectMany(length => Gen.ArrayOf(format, length))
            .Select(static formats => (JsonNode?)JsonStringArray(formats));

        Gen<string> mapRid = Gen.Elements(
            "linux-x64",
            "win-x64",
            "WIN-X64",
            "any-x64",
            "osx-arm64",
            "unknown-rid",
            "");

        Gen<(string Rid, string[] Formats)> mapEntry = mapRid.SelectMany(
            rid => Gen.ArrayOf(format).Select(formats => (rid, formats)));

        Gen<JsonNode?> perRid = Gen.ArrayOf(mapEntry).Select(static entries =>
        {
            JsonObject map = new();
            foreach ((string rid, string[] formats) in entries)
            {
                map[rid] = JsonStringArray(formats);
            }

            return (JsonNode?)map;
        });

        JsonNode?[] fixedValues =
        [
            null,
            JsonValue.Create(ArchiveFormats.TarXz),
            JsonStringArray(),
            JsonStringArray(ArchiveFormats.Zip, ArchiveFormats.Zip),
            JsonStringArray(ArchiveFormats.TarGz, ArchiveFormats.TarXz),
            JsonStringArray("rar"),
            new JsonObject { ["win-x64"] = JsonValue.Create(ArchiveFormats.TarXz) },
            new JsonObject { ["linux-x64"] = new JsonArray() },
            new JsonObject { ["unknown-rid"] = JsonValue.Create(ArchiveFormats.Zip) },
        ];

        Gen<JsonNode?> fixedShapes = Gen.Elements(fixedValues)
            .Select(static value => value?.DeepClone());

        Gen<JsonNode?> archiveFormats = Gen.OneOf(flatString, flatList, perRid, fixedShapes);

        return archiveFormats.Select(static formats =>
        {
            JsonObject manifest = ManifestScaffold();
            FirstTarget(manifest)["archiveFormats"] = formats;
            return manifest;
        });
    }

    private static Gen<JsonObject> VaryRuntimeIdentifiers()
    {
        Gen<string?> rid = Gen.Elements<string?>(
            "",
            "win",
            "WIN",
            "win-x64",
            "WIN-X64",
            "any-x64",
            "any-",
            "linux-x64",
            "linux/x64",
            "../linux",
            "osx-arm64",
            "bad\u0001rid",
            null);

        Gen<string?[]?> generated = Gen.Choose(0, 4)
            .SelectMany(length => Gen.ArrayOf(rid, length))
            .Select(static rids => (string?[]?)rids);

        Gen<string?[]?> fixedLists = Gen.Elements<string?[]?>(
            null,
            [],
            ["win-x64"],
            ["win-x64", "WIN-X64"],
            ["linux-x64", "LINUX-X64"],
            ["linux/x64"],
            ["../linux"],
            [null]);

        return Gen.OneOf(generated, fixedLists).Select(static identifiers =>
        {
            JsonObject manifest = ManifestScaffold();
            JsonObject build = manifest["build"]!.AsObject();
            build["runtimeIdentifiers"] = identifiers is null
                ? null
                : JsonNullableStringArray(identifiers);
            return manifest;
        });
    }

    private static Gen<JsonObject> VaryTargets()
    {
        return Gen.Choose(0, 5).Select(static variant =>
        {
            JsonObject manifest = ManifestScaffold();
            JsonArray targets = manifest["targets"]!.AsArray();

            switch (variant)
            {
                case 0:
                    targets.Add(CreateTarget("src/App/App.csproj", ArtifactKinds.Executables));
                    break;
                case 1:
                    targets.Add(CreateTarget("src/App/App.csproj", ArtifactKinds.LibPackage));
                    break;
                case 2:
                    targets.Add(CreateTarget("src/Tool/Tool.csproj", ArtifactKinds.ToolPackage));
                    break;
                case 3:
                    targets.Add(CreateTarget("src/Other/Other.csproj", ArtifactKinds.Executables));
                    break;
                case 4:
                    targets.Clear();
                    break;
                default:
                    targets.Add(null);
                    break;
            }

            return manifest;
        });
    }

    private static Gen<JsonObject> VaryExtraFiles()
    {
        JsonNode?[] fixedValues =
        [
            null,
            new JsonArray(),
            CreateExtraFiles(("docs/LICENSE.txt", null)),
            CreateExtraFiles(("docs/LICENSE.txt", "LICENSE.txt")),
            CreateExtraFiles(("", null)),
            CreateExtraFiles(("///", null)),
            CreateExtraFiles(("a.txt", "../a.txt")),
            CreateExtraFiles(("a.txt", null), ("a.txt", null)),
            CreateExtraFiles(("A.txt", null), ("a.txt", null)),
            CreateExtraFiles(("a.txt", null), ("a.txt/b.txt", null)),
            new JsonArray((JsonNode?)null),
        ];

        return Gen.Elements(fixedValues).Select(static value =>
        {
            JsonObject manifest = ManifestScaffold();
            FirstTarget(manifest)["extraFiles"] = value?.DeepClone();
            return manifest;
        });
    }

    private static JsonArray CreateExtraFiles(params (string Source, string? Destination)[] entries)
    {
        JsonArray files = [];
        foreach ((string source, string? destination) in entries)
        {
            JsonObject entry = new()
            {
                ["source"] = JsonValue.Create(source),
            };

            if (destination is not null)
            {
                entry["destination"] = JsonValue.Create(destination);
            }

            files.Add(entry);
        }

        return files;
    }

    private static Gen<JsonObject> VarySections()
    {
        return Gen.Elements("build", "targets", "publish", "packaging", "test")
            .Select(static section =>
            {
                JsonObject manifest = ManifestScaffold();
                manifest[section] = null;
                return manifest;
            });
    }

    private static Gen<JsonObject> VaryTimeouts()
    {
        Gen<int?> timeout = Gen.Elements<int?>(
            null, -1, 0, 1, 59, 60, 3599, 3600, 43200, 43201);

        return Gen.Choose(0, 4)
            .SelectMany(section => timeout.Select(value => (Section: section, Timeout: value)))
            .Select(static pair =>
            {
                JsonObject manifest = ManifestScaffold();
                JsonObject build = manifest["build"]!.AsObject();
                JsonNode? value = pair.Timeout is int seconds
                    ? JsonValue.Create(seconds)
                    : null;

                switch (pair.Section)
                {
                    case 0:
                        build["timeout"] = value;
                        break;
                    case 1:
                        build["archiveTimeout"] = value;
                        break;
                    case 2:
                        manifest["test"] = new JsonObject
                        {
                            ["projects"] = new JsonArray(),
                            ["timeout"] = value,
                        };
                        break;
                    case 3:
                        manifest["publish"] = new JsonObject
                        {
                            ["sources"] = new JsonArray(),
                            ["timeout"] = value,
                        };
                        break;
                    default:
                        manifest["packaging"] = new JsonObject
                        {
                            ["timeout"] = value,
                        };
                        break;
                }

                return manifest;
            });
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
