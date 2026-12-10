namespace ReleaseGenLib.Models;

using ReleaseGenLib.Exceptions;

/// <summary>
/// The single resolver for a target's archive-name token template. A template produces the
/// archive stem only - the extension always comes from the resolved archive format. Only
/// <c>{project}</c> and <c>{rid}</c> are known tokens. The type holds no state, so validation
/// and resolution depend only on their arguments.
/// </summary>
public static class ArchiveNameTemplate
{
    /// <summary>
    /// The stem template used when a target declares no <c>archiveName</c>. It keeps the fixed
    /// <c>{project}-{rid}</c> pattern.
    /// </summary>
    public const string Default = "{project}-{rid}";

    /// <summary>
    /// The token replaced with the target project's file name without its extension.
    /// </summary>
    public const string ProjectToken = "{project}";

    /// <summary>
    /// The token replaced with the runtime identifier of the archive.
    /// </summary>
    public const string RidToken = "{rid}";

    /// <summary>
    /// The Manifest key carrying the template, named by validation errors.
    /// </summary>
    private const string Key = "archiveName";

    /// <summary>
    /// The known tokens, in the order validation errors list them.
    /// </summary>
    private static readonly string[] KnownTokens = [ProjectToken, RidToken];

    /// <summary>
    /// Validates a declared template at Manifest load time. Every brace-delimited token must be
    /// known, and a template without <c>{rid}</c> fails when the Manifest declares more than one
    /// runtime identifier because those rids would collide on the same archive path. A
    /// single-rid target may omit the token.
    /// </summary>
    /// <param name="template">The target's declared <c>archiveName</c> value.</param>
    /// <param name="ridCount">The number of runtime identifiers the Manifest declares.</param>
    /// <param name="target">The target's project value, for the error wording; null uses a generic subject.</param>
    /// <exception cref="ManifestException">The template carries an unknown token, or omits <c>{rid}</c> for a multi-rid target.</exception>
    public static void Validate(string template, int ridCount, string? target = null)
    {
        string subject = target is null ? "a target" : $"the target '{target}'";

        string? unknownToken = FindUnknownToken(template);

        if (unknownToken is not null)
        {
            throw new ManifestException(
                $"Manifest validation failed: {subject} declares '{Key}' with unknown token '{unknownToken}'. Known tokens: {string.Join(", ", KnownTokens)}.");
        }

        if (ridCount > 1 && !template.Contains(RidToken, StringComparison.Ordinal))
        {
            throw new ManifestException(
                $"Manifest validation failed: {subject} declares '{Key}' template '{template}' without a '{RidToken}' token while build.runtimeIdentifiers declares {ridCount} runtime identifiers; two rids would collide on the same archive path. Fix: include '{RidToken}' in '{Key}'.");
        }
    }

    /// <summary>
    /// Resolves the template into an archive stem (no extension) for one project and rid. The
    /// caller supplies either the target's declared template or <see cref="Default"/>, so the
    /// default and every renamed form go through the same resolver.
    /// </summary>
    /// <param name="template">The validated template, or <see cref="Default"/>.</param>
    /// <param name="projectName">The project file name without its extension.</param>
    /// <param name="rid">The runtime identifier of the archive.</param>
    /// <returns>The archive stem, without an extension.</returns>
    public static string Resolve(string template, string projectName, string rid) =>
        template.Replace(ProjectToken, projectName, StringComparison.Ordinal)
            .Replace(RidToken, rid, StringComparison.Ordinal);

    /// <summary>
    /// Returns the first brace-delimited segment that is not a known token, or null when every
    /// segment is known. An unterminated opening brace counts as an unknown token.
    /// </summary>
    /// <param name="template">The template to scan.</param>
    private static string? FindUnknownToken(string template)
    {
        for (int index = 0; index < template.Length; index++)
        {
            if (template[index] != '{')
            {
                continue;
            }

            int close = template.IndexOf('}', index + 1);

            if (close < 0)
            {
                return template[index..];
            }

            string token = template[index..(close + 1)];

            if (!string.Equals(token, ProjectToken, StringComparison.Ordinal) &&
                !string.Equals(token, RidToken, StringComparison.Ordinal))
            {
                return token;
            }

            index = close;
        }

        return null;
    }
}
