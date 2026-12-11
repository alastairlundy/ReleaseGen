namespace ReleaseGenLib.Models;

/// <summary>
/// The archive formats a manifest target may declare for its executables-kind outputs.
/// Exactly these four values are accepted; anything else fails manifest validation
/// with an error naming the target and this set. When a target declares no
/// <c>archiveFormats</c> key, the effective formats resolve per (target, rid) through
/// <see cref="DefaultsFor"/> - archiving is opt-out, not opt-in.
/// </summary>
public static class ArchiveFormats
{
    /// <summary>
    /// Zip archive via System.IO.Compression.ZipFile. A member of every absent-key default
    /// set, so a target with no declared key always archives to zip.
    /// </summary>
    public const string Zip = "zip";

    /// <summary>
    /// Gzip-compressed tar archive via System.Formats.Tar plus GZipStream. The second member
    /// of the absent-key default set for Unix-based rids.
    /// </summary>
    public const string TarGz = "tar.gz";

    /// <summary>
    /// Xz-compressed tar archive. Strictly opt-in: never a default on any platform, and never
    /// produced for Windows-family or portable <c>any-*</c> rids, which skip it per rid with
    /// one warning each (or fail manifest validation when it is the target's only declared
    /// format against those rids).
    /// </summary>
    public const string TarXz = "tar.xz";

    /// <summary>
    /// No archive: the per-rid output folder stays unarchived.
    /// </summary>
    public const string None = "none";

    /// <summary>
    /// The full set of archive formats valid in a manifest.
    /// </summary>
    public static readonly string[] All = [Zip, TarGz, TarXz, None];

    /// <summary>
    /// Returns whether <paramref name="format"/> is a declared archive format.
    /// </summary>
    /// <param name="format">The target's 'archiveFormats' value.</param>
    public static bool IsKnown(string format) => format is Zip or TarGz or TarXz or None;

    /// <summary>
    /// The absent-key default format set for one rid: zip alone for Windows-family and
    /// portable <c>any-*</c> rids, zip plus tar.gz for Unix-based rids. tar.xz is never a
    /// default on any platform - it is always an explicit opt-in. An explicit
    /// <c>archiveFormats</c> key overrides this set entirely, and a rid-keyed map that omits
    /// a rid uses these defaults for that rid.
    /// </summary>
    /// <param name="rid">The runtime identifier the archives are produced for.</param>
    /// <returns>The default format set, one entry per format the rid produces by default.</returns>
    public static string[] DefaultsFor(string rid) =>
        SupportsTarXz(rid) ? [Zip, TarGz] : [Zip];

    /// <summary>
    /// Whether <paramref name="rid"/> belongs to the Windows family for archive purposes:
    /// <c>win-*</c> rids, plus portable <c>any-*</c> rids, which follow the Windows rules
    /// regardless of host OS. Unix-based rids are the case-sensitive families.
    /// </summary>
    /// <param name="rid">The runtime identifier to classify.</param>
    /// <returns><see langword="true"/> when the rid follows the Windows rules.</returns>
    public static bool IsWindowsFamily(string rid) =>
        rid.StartsWith("win", StringComparison.OrdinalIgnoreCase) ||
        rid.StartsWith("any-", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether tar.xz may be produced for <paramref name="rid"/>. Windows-family rids
    /// (<c>win-*</c>) and portable <c>any-*</c> rids never produce tar.xz, regardless of
    /// the host OS; Unix-based rids may produce it. Explicit <c>tar.gz</c> declarations
    /// stay honored for every rid OS family.
    /// </summary>
    /// <param name="rid">The runtime identifier the archives are produced for.</param>
    /// <returns><see langword="true"/> when tar.xz is producible for the rid.</returns>
    public static bool SupportsTarXz(string rid) => !IsWindowsFamily(rid);
}
