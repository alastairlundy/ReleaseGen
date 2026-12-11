namespace ReleaseGenLib.Models;

using System.Text.Json.Serialization;

/// <summary>
/// One manifest target: names one project and the release artifacts it produces.
/// </summary>
public sealed class ManifestTarget
{
    /// <summary>
    /// The path to the project file or directory. Relative paths resolve from the manifest's directory.
    /// </summary>
    [JsonPropertyName("project")]
    public string Project { get; set; } = string.Empty;

    /// <summary>
    /// The artifact kinds this target declares. Only declared kinds are produced.
    /// </summary>
    [JsonPropertyName("kinds")]
    public string[] Kinds { get; set; } = [];

    /// <summary>
    /// The archive formats for this target's executables-kind outputs, as a bare string, a
    /// string list, or an object keyed by runtime identifier. Each format is exactly 'zip',
    /// 'tar.gz', 'tar.xz', or 'none', no format appears twice (a duplicate fails validation),
    /// and every declared format produces one archive per (target, rid). Absent means the
    /// rid OS family default set (zip for Windows-family and portable <c>any-*</c> rids, zip
    /// plus tar.gz for Unix-based rids). Archiving is opt-out, not opt-in, and tar.xz is never
    /// a default. A rid absent from the object form falls back to those same defaults. A rid
    /// key appears at most once in the object form. A repeat fails parse. Each rid entry
    /// names at least one format or 'none'. An empty rid entry fails validation. Package
    /// kinds are never archived regardless of this key.
    /// </summary>
    [JsonPropertyName("archiveFormats")]
    [JsonConverter(typeof(ArchiveFormatsConverter))]
    public ArchiveFormatsSpec ArchiveFormats { get; set; } = new();

    /// <summary>
    /// The token template for this target's archive name stems (no extension): <c>{project}</c>
    /// is the project file name without its extension and <c>{rid}</c> is the runtime identifier.
    /// The extension always comes from the resolved archive format. Absent (null) means the
    /// default <c>{project}-{rid}</c>. One template applies to every (rid, format) pair of the
    /// target; a template omitting <c>{rid}</c> fails validation when the Manifest declares more
    /// than one rid, because those rids would collide on one archive path.
    /// </summary>
    [JsonPropertyName("archiveName")]
    public string? ArchiveName { get; set; }

    /// <summary>
    /// Files added to this target's executables-kind archives. Each source path resolves from
    /// the manifest's directory, and each destination is an archive-root-relative path that
    /// defaults to the source file name. Package-kind targets skip packing and source-existence
    /// checks for these entries, but each entry still passes parse-time validation, including
    /// the check that source is not empty.
    /// </summary>
    [JsonPropertyName("extraFiles")]
    public ExtraFile[] ExtraFiles { get; set; } = [];
}
