using System.Text.Json;
using System.Text.Json.Serialization;
using ReleaseGenLib.Models;

namespace ReleaseGenLib.Contexts;

/// <summary>
/// The source-generated System.Text.Json context for the manifest: strict defaults with
/// unknown fields failing parse, no inline comments, and no trailing commas. Source
/// generation keeps the trimming and AOT path open. The build, test, packaging, and publish
/// stage sections and each of their keys, including every <c>timeout</c> and the
/// build section's <c>archiveTimeout</c>, are reached transitively from the root
/// <c>Manifest</c> registration, so the same strict defaults bind them all: a
/// <c>timeout</c> inside a target is an unknown member and fails parse naming the field.
/// The target's <c>archiveFormats</c> key
/// uses a property-level converter (<c>ArchiveFormatsConverter</c>) that the generated
/// metadata applies, so the converter normalizes its string, string-list, and rid-keyed
/// object spellings into an <see cref="ArchiveFormatsSpec"/> inside this same strict parse path.
/// A target's <c>extraFiles</c> entries also bind their <c>source</c> and <c>destination</c>
/// members in that path, where a misspelled member fails parse naming it. The build section's
/// <c>debug</c> key binds through the same generated metadata, so a misspelled sibling
/// fails parse naming the typo.
/// </summary>
[JsonSourceGenerationOptions(
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    ReadCommentHandling = JsonCommentHandling.Disallow,
    AllowTrailingCommas = false,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(Manifest))]
[JsonSerializable(typeof(ArchiveFormatsSpec))]
[JsonSerializable(typeof(ExtraFile))]
internal sealed partial class ManifestJsonContext : JsonSerializerContext;
