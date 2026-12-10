namespace ReleaseGenLib.Models;

using System.Text.Json.Serialization;

/// <summary>
/// One file a target adds to its executables-kind archives. The source names a file relative
/// to the manifest's directory, and the destination names an archive-root-relative entry.
/// </summary>
/// <param name="Source">The source path, relative to the manifest's directory.</param>
/// <param name="Destination">The archive-root-relative entry name, or null to use the source file name.</param>
[method: JsonConstructor]
public sealed record ExtraFile(
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("destination")] string? Destination = null);
