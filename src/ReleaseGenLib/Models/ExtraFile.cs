namespace ReleaseGenLib.Models;

using System.Text.Json.Serialization;

/// <summary>
/// One file a target adds to its executables-kind archives. The source names a file resolved
/// from the manifest's directory when relative and used as-is when absolute, and the
/// destination names an archive-root-relative entry.
/// </summary>
/// <param name="Source">The source path, resolved from the manifest's directory when relative and used as-is when absolute.</param>
/// <param name="Destination">The archive-root-relative entry name, or null to use the source file name.</param>
[method: JsonConstructor]
public sealed record ExtraFile(
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("destination")] string? Destination = null);
