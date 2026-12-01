namespace ReleaseGenLib.Models;

using System.Text.Json.Serialization;

/// <summary>
/// The packaging section: the packaging Stage's timeout, covering every target's pack
/// child. Targets carry no timeout key of their own.
/// </summary>
public sealed class ManifestPackagingSection
{
    /// <summary>
    /// The packaging Stage's timeout in whole seconds, covering every target's pack
    /// child. Tri-state: absent means the Manifest does not override, <c>0</c> means no
    /// bound and produces a warning, and 1 through 43200 is a bound in seconds.
    /// </summary>
    [JsonPropertyName("timeout")]
    public int? Timeout { get; set; }
}
