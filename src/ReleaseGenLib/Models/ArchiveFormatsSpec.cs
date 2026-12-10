namespace ReleaseGenLib.Models;

using System.Collections.Generic;

/// <summary>
/// The parsed shape of a target's <c>archiveFormats</c> key. Exactly one side is ever set.
/// An absent key yields empty <see cref="Formats"/> and a <see langword="null"/>
/// <see cref="PerRid"/>. The string or string-list spelling fills <see cref="Formats"/>, and
/// the object spelling keyed by runtime identifier fills <see cref="PerRid"/>. This type carries
/// no validation logic. The loader owns validation, and the build stage resolves the effective
/// formats per (target, rid) at run time.
/// </summary>
public sealed class ArchiveFormatsSpec
{
    /// <summary>
    /// The formats from the string or string-list spelling; empty for the object spelling and
    /// for an absent key.
    /// </summary>
    public string[] Formats { get; } = [];

    /// <summary>
    /// The per-rid formats from the object spelling; <see langword="null"/> for the string and
    /// string-list spellings and for an absent key.
    /// </summary>
    public IReadOnlyDictionary<string, string[]>? PerRid { get; }

    /// <summary>
    /// Creates the absent-key spec with no formats and no per-rid map.
    /// </summary>
    public ArchiveFormatsSpec()
    {
    }

    /// <summary>
    /// Creates a spec from the string or string-list spelling; the per-rid map stays
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="formats">The declared formats.</param>
    public ArchiveFormatsSpec(string[] formats)
    {
        Formats = formats;
    }

    /// <summary>
    /// Creates a spec from the object spelling; the flat formats stay empty.
    /// </summary>
    /// <param name="perRid">The formats keyed by runtime identifier.</param>
    public ArchiveFormatsSpec(IReadOnlyDictionary<string, string[]> perRid)
    {
        PerRid = perRid;
    }
}
