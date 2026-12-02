using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReleaseGenLib.Contexts;

/// <summary>
/// The source-generated System.Text.Json context for the manifest: strict defaults with
/// unknown fields failing parse, no inline comments, and no trailing commas. Source
/// generation keeps the trimming and AOT path open. Every stage section - build, test,
/// packaging, publish - and each of its keys, including every <c>timeout</c> and the
/// build section's <c>archiveTimeout</c>, is reached transitively from the root
/// <c>Manifest</c> registration, so the same strict defaults bind them all: a
/// <c>timeout</c> inside a target is an unknown member and fails parse naming the field.
/// The target's <c>archiveFormats</c> key
/// rides a property-level converter (<c>ArchiveFormatsConverter</c>) that the generated
/// metadata picks up, so its string-or-list spelling is normalized inside this same strict
/// parse path.
/// </summary>
[JsonSourceGenerationOptions(
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    ReadCommentHandling = JsonCommentHandling.Disallow,
    AllowTrailingCommas = false,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(Manifest))]
internal sealed partial class ManifestJsonContext : JsonSerializerContext;
