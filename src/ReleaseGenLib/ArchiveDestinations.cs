namespace ReleaseGenLib;

using System.Linq;
using Models;

/// <summary>
/// Checks archive destinations that cannot coexist in one archive. A file at <c>docs</c> and a
/// file at <c>docs/LICENSE.txt</c> conflict because the first path must be both a file and a
/// directory. Callers normalize destinations before reaching this helper, and they select the
/// comparison from the target RIDs: Windows-family RIDs compare case-insensitively, matching
/// the file systems those archives extract to, while Unix-based RIDs keep case-sensitive
/// comparison. The same policy drives the exact-duplicate set and the prefix checks here.
/// </summary>
internal static class ArchiveDestinations
{
    /// <summary>
    /// Reports whether <paramref name="destination"/> sits under, or above, a destination
    /// already in <paramref name="destinations"/>. Exact duplicates are handled by the caller's
    /// add to that set and are not reported here.
    /// </summary>
    /// <param name="destinations">The destinations already claimed in one archive.</param>
    /// <param name="destination">The destination being claimed.</param>
    /// <param name="comparison">The case policy selected from the target RIDs.</param>
    /// <returns><see langword="true"/> when one path would be a parent of the other.</returns>
    public static bool HasAncestorOrDescendant(
        HashSet<string> destinations, string destination, StringComparison comparison)
    {
        foreach (string existing in destinations)
        {
            if (destination.StartsWith(existing + "/", comparison) ||
                existing.StartsWith(destination + "/", comparison))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reports whether <paramref name="destination"/> is a strict parent of any path in
    /// <paramref name="paths"/>. Directory entries use this one-way check: a file inside an
    /// empty directory is allowed, but a file at the directory's parent path is not.
    /// </summary>
    /// <param name="destination">The file destination being claimed.</param>
    /// <param name="paths">The directory paths already in the archive.</param>
    /// <param name="comparison">The case policy selected from the target RIDs.</param>
    /// <returns><see langword="true"/> when a directory path sits below the destination.</returns>
    public static bool IsParentOfAny(
        string destination, HashSet<string> paths, StringComparison comparison)
    {
        foreach (string existing in paths)
        {
            if (existing.StartsWith(destination + "/", comparison))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Selects the destination comparison for one RID: case-insensitive for Windows-family
    /// RIDs, case-sensitive for Unix-based RIDs.
    /// </summary>
    /// <param name="rid">The runtime identifier the archive is produced for.</param>
    /// <returns>The comparison every destination check for that RID uses.</returns>
    public static StringComparison ComparisonFor(string rid) =>
        ArchiveFormats.IsWindowsFamily(rid) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Selects the destination comparison for a set of RIDs. Parse-time validation covers
    /// every declared RID at once, so one Windows-family RID selects the case-insensitive
    /// policy for the whole manifest.
    /// </summary>
    /// <param name="rids">The runtime identifiers the destinations apply to.</param>
    /// <returns>The comparison every destination check uses.</returns>
    public static StringComparison ComparisonForRids(IEnumerable<string> rids) =>
        rids.Any(rid => ComparisonFor(rid) == StringComparison.OrdinalIgnoreCase)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>
    /// The set comparer matching a selected comparison, so exact-duplicate detection follows
    /// the same case policy as the prefix checks.
    /// </summary>
    /// <param name="comparison">The comparison selected from the target RIDs.</param>
    /// <returns>The <see cref="StringComparer"/> for that comparison.</returns>
    public static StringComparer ComparerFor(StringComparison comparison) =>
        comparison == StringComparison.OrdinalIgnoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
}
