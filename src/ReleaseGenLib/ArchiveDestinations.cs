namespace ReleaseGenLib;

/// <summary>
/// Checks archive destinations that cannot coexist in one archive. A file at <c>docs</c> and a
/// file at <c>docs/LICENSE.txt</c> conflict because the first path must be both a file and a
/// directory. Callers normalize destinations before reaching this helper.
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
    /// <returns><see langword="true"/> when one path would be a parent of the other.</returns>
    public static bool HasAncestorOrDescendant(HashSet<string> destinations, string destination)
    {
        foreach (string existing in destinations)
        {
            if (destination.StartsWith(existing + "/", StringComparison.Ordinal) ||
                existing.StartsWith(destination + "/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
