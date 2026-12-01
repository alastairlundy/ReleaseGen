namespace ReleaseGenLib.Models;

using System.Text.Json.Serialization;

/// <summary>
/// The publish section: NuGet source URLs. Empty means the nuget.org default.
/// </summary>
public sealed class ManifestPublishSection
{
    /// <summary>
    /// The NuGet source URLs to publish to.
    /// </summary>
    [JsonPropertyName("sources")]
    public string[] Sources { get; set; } = [];

    /// <summary>
    /// Standing answer for duplicate pushes, boolean with default false. The C# type is
    /// nullable so an absent key (null) stays distinguishable from an explicit false:
    /// absent behaves downstream exactly as today's fail-fast, while an explicit value
    /// feeds the manifest side of the skip-duplicates merge.
    /// Null never serializes, so a generated manifest never emits "skipDuplicates": null.
    /// </summary>
    [JsonPropertyName("skipDuplicates")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SkipDuplicates { get; set; }

    /// <summary>
    /// The publish Stage's timeout in whole seconds, applied to each individual push
    /// child. Tri-state: absent means the Manifest does not override, <c>0</c> means no
    /// bound and produces a warning, and 1 through 43200 is a bound in seconds.
    /// </summary>
    [JsonPropertyName("timeout")]
    public int? Timeout { get; set; }
}
