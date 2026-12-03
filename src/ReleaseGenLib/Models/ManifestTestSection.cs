namespace ReleaseGenLib.Models;

using System.Text.Json.Serialization;

/// <summary>
/// The test section: named test projects. When no projects are listed, the test stage
/// runs from the current directory.
/// </summary>
public sealed class ManifestTestSection
{
    /// <summary>
    /// The named test projects.
    /// </summary>
    [JsonPropertyName("projects")]
    public string[] Projects { get; set; } = [];

    /// <summary>
    /// The test Stage's timeout in whole seconds. Tri-state: absent means the Manifest
    /// does not override, <c>0</c> means no bound and produces a warning, and 1 through
    /// 43200 is a bound in seconds.
    /// </summary>
    [JsonPropertyName("timeout")]
    public int? Timeout { get; set; }
}
