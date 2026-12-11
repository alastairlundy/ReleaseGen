namespace ReleaseGenLib.Models;

using System.Text.Json.Serialization;

/// <summary>
/// The build section: the global preset key, the rid list, and per-key flag
/// overrides. Nullable flags are tri-state: absent means the manifest does not override.
/// </summary>
public sealed class ManifestBuildSection
{
    /// <summary>
    /// The global build preset key. Absent or empty means preset none.
    /// </summary>
    [JsonPropertyName("preset")]
    public string? Preset { get; set; }

    /// <summary>
    /// The rid list the build stage publishes once per rid.
    /// </summary>
    [JsonPropertyName("runtimeIdentifiers")]
    public string[] RuntimeIdentifiers { get; set; } = [];

    /// <summary>
    /// Per-key flag override: publish AOT.
    /// </summary>
    [JsonPropertyName("publishAot")]
    public bool? PublishAot { get; set; }

    /// <summary>
    /// Per-key flag override: publish trimmed.
    /// </summary>
    [JsonPropertyName("publishTrimmed")]
    public bool? PublishTrimmed { get; set; }

    /// <summary>
    /// Per-key flag override: publish ready-to-run.
    /// </summary>
    [JsonPropertyName("readyToRun")]
    public bool? PublishReadyToRun { get; set; }

    /// <summary>
    /// Per-key flag override: self-contained.
    /// </summary>
    [JsonPropertyName("selfContained")]
    public bool? SelfContained { get; set; }

    /// <summary>
    /// The singleFile opt-out key: <c>false</c> disables the single-file defaults;
    /// absent leaves the OS rules in force.
    /// </summary>
    [JsonPropertyName("singleFile")]
    public bool? SingleFile { get; set; }

    /// <summary>
    /// Whether the build stage publishes a Debug pass after the Release pass. The Debug
    /// configuration name is fixed, and the pass writes publish binaries only under
    /// <c>release/debug/</c>. Absent means no Debug pass.
    /// </summary>
    [JsonPropertyName("debug")]
    public bool Debug { get; set; }

    /// <summary>
    /// The build Stage's timeout in whole seconds. Tri-state: absent means the Manifest
    /// does not override, <c>0</c> means no bound and produces a warning, and 1 through
    /// 43200 is a bound in seconds.
    /// </summary>
    [JsonPropertyName("timeout")]
    public int? Timeout { get; set; }

    /// <summary>
    /// The bound for the build Stage's <c>tar.xz</c> compression child in whole seconds.
    /// Absent uses the 600-second default; 1 through 3600 is a bound. This key is separate
    /// from <see cref="Timeout"/>, which bounds the publish children.
    /// </summary>
    [JsonPropertyName("archiveTimeout")]
    public int? ArchiveTimeout { get; set; }
}
