using ReleaseGenLib.Exceptions;

namespace ReleaseGenLib;

using System.Linq;
using System.Text.Json;
using Abstractions;
using Models;

/// <summary>
/// Loads and validates <c>releasegen.json</c> manifests: strict System.Text.Json parsing,
/// walk-up discovery with an explicit-path override, archive-format validation for both the
/// flat and rid-keyed spellings, and the kind cross-checks against one expanded MSBuild
/// evaluation (OutputType for <c>executables</c>, PackAsTool for <c>tool-package</c>).
/// </summary>
public sealed class ManifestLoader : IManifestLoader
{
    private readonly IProjectInfoProvider _projectInfoProvider;

    /// <param name="projectInfoProvider">
    /// The Microsoft.Build evaluation path behind the kind cross-checks. When null, only
    /// manifest-internal validation runs.
    /// </param>
    public ManifestLoader(IProjectInfoProvider projectInfoProvider)
    {
        _projectInfoProvider = projectInfoProvider;
    }

    /// <summary>
    /// The manifest file name resolved by discovery.
    /// </summary>
    public const string ManifestFileName = "releasegen.json";

    /// <summary>
    /// The largest Stage timeout any channel may set, in whole seconds (twelve hours). The
    /// Manifest's declared values and the CLI's Timeout overrides share this one cap.
    /// </summary>
    public const int MaxStageTimeoutSeconds = 43200;

    /// <summary>
    /// Advisory thresholds: a declared Stage timeout under this many seconds, or at or above
    /// the larger one, produces a warning but never blocks the run.
    /// </summary>
    private const int LowStageTimeoutWarningThresholdSeconds = 60;
    private const int HighStageTimeoutWarningThresholdSeconds = 3600;

    /// <summary>
    /// Sink for advisory Manifest validation warnings, one message per call. The CLI renders
    /// them through its own warning line; null swallows them. Warnings are advisory and never
    /// fail the load.
    /// </summary>
    public Action<string>? WarningSink { get; set; }

    /// <summary>
    /// The (manifest path, message) pairs already emitted this process. A manifest loaded
    /// more than once in one process - a chained run's stages each reload it - warns once
    /// per message instead of once per load.
    /// </summary>
    private readonly HashSet<(string ManifestPath, string Message)> _emittedWarnings = [];

    /// <summary>
    /// Loads the manifest: an explicit path argument wins over discovery.
    /// </summary>
    /// <param name="explicitManifestPath">
    /// The manifest path passed by the caller, or null to run discovery from the current directory.
    /// </param>
    /// <returns>The parsed and validated manifest.</returns>
    /// <exception cref="ManifestException">The manifest was not found, failed parse, or failed validation.</exception>
    public Manifest Load(FileInfo? explicitManifestPath)
    {
        return explicitManifestPath is not null
            ? LoadFromFile(explicitManifestPath)
            : LoadFromDirectory(new DirectoryInfo(Environment.CurrentDirectory));
    }

    /// <summary>
    /// Walks from <paramref name="startDirectory"/> upward, stopping at the first manifest, and
    /// fails naming the searched directories when none is found. The build stage uses this
    /// to learn the manifest's directory for resolving relative target project paths.
    /// </summary>
    /// <param name="startDirectory">The directory discovery starts from, typically the current directory.</param>
    /// <returns>The manifest file that was found.</returns>
    /// <exception cref="ManifestException">No manifest was found in the walk-up chain.</exception>
    public FileInfo FindManifestFile(DirectoryInfo startDirectory)
    {
        List<string> searchedDirectories = [];

        for (DirectoryInfo? directory = startDirectory; directory is not null; directory = directory.Parent)
        {
            searchedDirectories.Add(directory.FullName);

            FileInfo candidate = new(Path.Combine(directory.FullName, ManifestFileName));

            if (candidate.Exists)
            {
                return candidate;
            }
        }

        throw new ManifestException(
            $"No {ManifestFileName} found. Searched directories: {string.Join(", ", searchedDirectories)}");
    }

    /// <summary>
    /// Walks from <paramref name="startDirectory"/> upward, stopping at the first manifest, and
    /// fails naming the searched directories when none is found.
    /// </summary>
    /// <param name="startDirectory">The directory discovery starts from, typically the current directory.</param>
    /// <returns>The parsed and validated manifest.</returns>
    /// <exception cref="ManifestException">No manifest was found, or it failed parse or validation.</exception>
    public Manifest LoadFromDirectory(DirectoryInfo startDirectory)
    {
        return LoadFromFile(FindManifestFile(startDirectory));
    }

    /// <summary>
    /// Parses and validates the manifest at the given path.
    /// </summary>
    /// <param name="manifestFile">The manifest file to load.</param>
    /// <returns>The parsed and validated manifest.</returns>
    /// <exception cref="ManifestException">The manifest failed parse or validation.</exception>
    public Manifest LoadFromFile(FileInfo manifestFile)
    {
        if (!manifestFile.Exists)
        {
            throw new ManifestException($"Manifest file not found: {manifestFile.FullName}");
        }

        using StreamReader reader = manifestFile.OpenText();
        Manifest manifest = Parse(reader.ReadToEnd());

        Validate(manifest, manifestFile);

        return manifest;
    }

    /// <summary>
    /// Parses manifest JSON strictly: an unknown field fails parse with an error
    /// naming the field.
    /// </summary>
    /// <param name="json">The manifest JSON text.</param>
    /// <returns>The parsed manifest.</returns>
    /// <exception cref="ManifestException">The JSON was malformed or carried an unknown field.</exception>
    public Manifest Parse(string json)
    {
        try
        {
            Manifest manifest = JsonSerializer.Deserialize(json, Contexts.ManifestJsonContext.Default.Manifest)
                                ?? throw new ManifestException("Manifest parse failed: the manifest is empty.");

            ValidateExtraFiles(manifest);
            return manifest;
        }
        catch (JsonException ex)
        {
            // The STJ message names the offending property for unmapped members.
            throw new ManifestException($"Manifest parse failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Checks each target's extra-file shape at parse time. A source must name a file. A
    /// destination must be a relative path in normalized form, using forward slashes and no
    /// dot or parent segments and no segment ending in a period or space. One target may not
    /// claim the same destination twice, whether the entry declares it or defaults it to the
    /// source file name. One destination also may not pass through a file another destination
    /// names. Destination comparison follows each target's resolved writable formats: a
    /// target that produces an archive for a Windows-family rid compares destinations
    /// without regard to case, and a target producing only non-Windows archives compares
    /// them exactly.
    /// </summary>
    /// <param name="manifest">The parsed manifest.</param>
    /// <exception cref="ManifestException">An extra file entry is null, has an empty source, has a source with no file name, or has an invalid or conflicting destination.</exception>
    private static void ValidateExtraFiles(Manifest manifest)
    {
        if (manifest.Build is null)
        {
            throw new ManifestException(
                "Manifest parse failed: the 'build' section is null; provide an object or omit the key.");
        }

        if (manifest.Targets is null)
        {
            throw new ManifestException(
                "Manifest parse failed: the 'targets' array is null; provide an array of target entries (it may be empty).");
        }

        if (manifest.Build.RuntimeIdentifiers is null ||
            manifest.Build.RuntimeIdentifiers.Any(static rid => rid is null))
        {
            throw new ManifestException(
                "Manifest parse failed: the 'build.runtimeIdentifiers' field is invalid; it must be an array of runtime identifier strings without null entries.");
        }

        foreach (ManifestTarget? target in manifest.Targets)
        {
            if (target is null)
            {
                throw new ManifestException(
                    "Manifest parse failed: the 'targets' array contains a null entry; provide an object with 'project' and 'kinds'.");
            }

            StringComparison comparison = ProducesWindowsArchive(manifest, target)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (target.ExtraFiles is null)
            {
                throw new ManifestException(
                    $"Manifest parse failed: the target '{target.Project}' declares 'extraFiles' as null; provide an array of file entries.");
            }

            List<string> destinations = [];

            foreach (ExtraFile? extra in target.ExtraFiles)
            {
                if (extra is null)
                {
                    throw new ManifestException(
                        $"Manifest parse failed: the target '{target.Project}' declares a null 'extraFiles' entry. Fix: provide an object with a 'source' file name for each entry.");
                }

                if (string.IsNullOrWhiteSpace(extra.Source))
                {
                    throw new ManifestException(
                        $"Manifest parse failed: the target '{target.Project}' declares an 'extraFiles' entry with an empty 'source'. Fix: name a file relative to the manifest's directory.");
                }

                // The source basename is derived and validated whether or not a destination is
                // declared, so a source naming no file fails here either way; an explicit
                // destination is preserved and the basename is used only when it is omitted.
                string sourceFileName = SourceFileName(extra.Source, target.Project);
                string destination = extra.Destination ?? sourceFileName;

                if (!IsNormalizedArchivePath(destination))
                {
                    throw new ManifestException(
                        $"Manifest parse failed: the target '{target.Project}' declares 'extraFiles' destination '{destination}', which is not a normalized archive-relative path. Fix: use a relative path with forward slashes and no '.' or '..' segments and no segment ending in a period or space.");
                }

                string? conflicting = destinations.FirstOrDefault(
                    existing => DestinationsConflict(destination, existing, comparison));

                if (conflicting is not null)
                {
                    if (destination.Equals(conflicting, comparison))
                    {
                        throw new ManifestException(
                            $"Manifest parse failed: the target '{target.Project}' declares 'extraFiles' destination '{destination}' more than once. Fix: give each extra file a distinct destination.");
                    }

                    throw new ManifestException(
                        $"Manifest parse failed: the target '{target.Project}' declares 'extraFiles' destination '{destination}', which conflicts with '{conflicting}'. One destination is a file that the other uses as a folder. Fix: give each extra file a distinct destination.");
                }

                destinations.Add(destination);
            }
        }
    }

    /// <summary>
    /// Reports whether <paramref name="target"/> produces an archive for a Windows-family
    /// rid: at least one declared rid starts with <c>win</c> and the target's resolved formats
    /// for that rid include a writable format (not <c>none</c>, and not a <c>tar.xz</c> that
    /// rid cannot produce). Resolution mirrors the build stage: the rid's map entry, then the
    /// flat list, then the rid OS family defaults.
    /// </summary>
    /// <param name="manifest">The parsed manifest, holding the declared rids.</param>
    /// <param name="target">The target whose resolved formats are checked.</param>
    /// <returns><see langword="true"/> when the target produces a Windows archive.</returns>
    private static bool ProducesWindowsArchive(Manifest manifest, ManifestTarget target) =>
        manifest.Build.RuntimeIdentifiers.Any(rid =>
            rid.StartsWith("win", StringComparison.OrdinalIgnoreCase) &&
            ResolvedArchiveFormats(target, rid).Any(format => IsWritableArchiveFormat(format, rid)));

    /// <summary>
    /// Resolves one target's archive formats for one rid exactly as the build stage does.
    /// </summary>
    /// <param name="target">The target whose formats resolve.</param>
    /// <param name="rid">The runtime identifier.</param>
    /// <returns>The resolved format list for the rid.</returns>
    private static string[] ResolvedArchiveFormats(ManifestTarget target, string rid) =>
        target.ArchiveFormats.PerRid is { } perRid &&
        perRid.TryGetValue(rid, out string[]? mappedFormats)
            ? mappedFormats
            : target.ArchiveFormats.Formats.Length > 0
                ? target.ArchiveFormats.Formats
                : ArchiveFormats.DefaultsFor(rid);

    /// <summary>
    /// Reports whether one resolved format produces an archive for a rid.
    /// </summary>
    /// <param name="archiveFormat">One resolved archive format.</param>
    /// <param name="rid">The runtime identifier.</param>
    /// <returns><see langword="true"/> when the format writes an archive for the rid.</returns>
    private static bool IsWritableArchiveFormat(string archiveFormat, string rid) =>
        !string.Equals(archiveFormat, ArchiveFormats.None, StringComparison.Ordinal) &&
        !(string.Equals(archiveFormat, ArchiveFormats.TarXz, StringComparison.Ordinal) &&
          !ArchiveFormats.SupportsTarXz(rid));

    /// <summary>
    /// Reports whether two archive destinations cannot both exist in one archive. The
    /// destinations conflict when they are equal, or when one passes through the other as a
    /// folder. Sibling destinations under one folder do not conflict.
    /// </summary>
    /// <param name="destination">One destination, with forward slashes.</param>
    /// <param name="other">The other destination, with forward slashes.</param>
    /// <param name="comparison">The comparison the declared rids require.</param>
    /// <returns><see langword="true"/> when the destinations conflict.</returns>
    private static bool DestinationsConflict(string destination, string other, StringComparison comparison) =>
        destination.Equals(other, comparison) ||
        destination.StartsWith(other + "/", comparison) ||
        other.StartsWith(destination + "/", comparison);

    /// <summary>
    /// Takes the file name from a source path with either slash form, so an omitted destination
    /// resolves the same way on every host OS.
    /// </summary>
    /// <param name="source">The declared source path.</param>
    /// <param name="target">The target project value, for the error wording.</param>
    /// <returns>The last non-empty path segment.</returns>
    /// <exception cref="ManifestException">The source contains no file name segment.</exception>
    private static string SourceFileName(string source, string target)
    {
        string[] segments = source.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);

        if (segments.Length == 0)
        {
            throw new ManifestException(
                $"Manifest parse failed: the target '{target}' declares an 'extraFiles' entry whose 'source' value '{source}' contains no file name. Fix: name a file relative to the manifest's directory.");
        }

        return segments[^1];
    }

    /// <summary>
    /// Reports whether a destination is already a normalized archive path: relative, using
    /// forward slashes, with no empty segment, dot segment, parent segment, segment ending
    /// in a period or space, drive prefix, or embedded NUL character. Checking each segment
    /// rejects shortcuts such as './file.txt'.
    /// </summary>
    /// <param name="destination">The declared or defaulted destination.</param>
    /// <returns><see langword="true"/> when the destination can be an archive entry name.</returns>
    private static bool IsNormalizedArchivePath(string destination)
    {
        if (string.IsNullOrWhiteSpace(destination) ||
            destination.Contains('\0') ||
            destination[0] == '/' ||
            destination[^1] == '/' ||
            destination.Contains('\\') ||
            (destination.Length >= 2 && destination[1] == ':'))
        {
            return false;
        }

        foreach (string segment in destination.Split('/'))
        {
            if (segment.Length == 0 ||
                segment[^1] is '.' or ' ' ||
                string.Equals(segment, ".", StringComparison.Ordinal) ||
                string.Equals(segment, "..", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Validates a parsed manifest: every target names a project and only known artefact kinds,
    /// every declared archive format (flat or rid-keyed) is known and appears at most once,
    /// every rid-keyed map key is an exact declared rid, each rid's declared formats still leave
    /// a usable archive, a declared executables kind agrees with the evaluated OutputType, and a
    /// declared tool-package kind agrees with the expanded PackAsTool property. Every declared
    /// Stage timeout must fall within the cap, and the build section's archive timeout within its
    /// smaller cap; risky-but-legal Stage values only emit advisory warnings. A declared archive
    /// name template uses only known tokens, is a plain file name, and carries <c>{rid}</c> when
    /// the Manifest declares more than one rid; no two (target, rid) pairs may resolve to the
    /// same archive stem. The build stage resolves absent-key defaults, so
    /// validation leaves those keys untouched.
    /// </summary>
    /// <param name="manifest">The parsed manifest.</param>
    /// <param name="manifestFile">The manifest file, for resolving the targets' relative project paths.</param>
    /// <exception cref="ManifestException">A required section is null, the runtime identifier list is null or contains a null entry, a target entry or kind declaration is invalid, a declared archive format is unknown or duplicated, a map key does not name a declared rid, the tar.xz declaration conflicts with a rid, an archive name template is invalid or two (target, rid) pairs resolve to the same archive stem, a declared Stage or archive timeout is out of range, or a kind cross-check fails.</exception>
    public void Validate(Manifest manifest, FileInfo manifestFile)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(manifestFile);

        ValidateRequiredSections(manifest);
        ValidateStageTimeouts(manifest, manifestFile.FullName);

        string baseDirectory = manifestFile.DirectoryName ?? Environment.CurrentDirectory;

        foreach (ManifestTarget? target in manifest.Targets)
        {
            ValidateTarget(manifest, target, baseDirectory);
        }

        ValidateArchiveNameStems(manifest, baseDirectory);
    }

    /// <summary>
    /// Checks that the build, targets, and publish sections are present and that the runtime
    /// identifier list is an array without null entries before validation reads them.
    /// </summary>
    /// <param name="manifest">The parsed manifest.</param>
    /// <exception cref="ManifestException">A required section is null, or the runtime identifier list is null or contains a null entry.</exception>
    private static void ValidateRequiredSections(Manifest manifest)
    {
        if (manifest.Build is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'build' section in {ManifestFileName} is null; provide an object or omit the key.");
        }

        if (manifest.Build.RuntimeIdentifiers is null ||
            manifest.Build.RuntimeIdentifiers.Any(static rid => rid is null))
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'build.runtimeIdentifiers' field in {ManifestFileName} is invalid; it must be an array of runtime identifier strings without null entries.");
        }

        if (manifest.Targets is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'targets' array in {ManifestFileName} is null; provide an array of target entries (it may be empty).");
        }

        if (manifest.Publish is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'publish' section in {ManifestFileName} is null; provide an object or omit the key.");
        }

        if (manifest.Publish.Sources is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'publish.sources' field in {ManifestFileName} is null; provide an array of source URLs or omit the key.");
        }

        if (manifest.Test is not null && manifest.Test.Projects is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'test.projects' field in {ManifestFileName} is null; provide an array of test project paths or omit the key.");
        }
    }

    /// <summary>
    /// Validates one target by checking that it names a project and known artifact kinds,
    /// that its archive formats resolve and its archive name template is valid, and that its
    /// declared kinds agree with the project's evaluated properties.
    /// </summary>
    /// <param name="manifest">The parsed manifest, holding the declared runtime identifiers.</param>
    /// <param name="target">The target to validate.</param>
    /// <param name="baseDirectory">The manifest's directory, for resolving the target's project path.</param>
    /// <exception cref="ManifestException">The target entry, kinds, archive settings, or project cross-check are invalid.</exception>
    private void ValidateTarget(Manifest manifest, ManifestTarget? target, string baseDirectory)
    {
        if (target is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'targets' array in {ManifestFileName} contains a null entry; provide an object with 'project' and 'kinds'.");
        }

        if (string.IsNullOrWhiteSpace(target.Project))
            throw new ManifestException($"Manifest validation failed: a target entry in {ManifestFileName} has an empty 'project' key.");

        if (target.Kinds is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the target '{target.Project}' declares 'kinds' as null; provide an array of artifact kinds.");
        }

        if (target.Kinds.Length == 0)
            throw new ManifestException($"Manifest validation failed: the target '{target.Project}' declares no artifact kinds.");

        foreach (string kind in target.Kinds)
        {
            if (!ArtifactKinds.IsKnownKind(kind))
            {
                throw new ManifestException($"Manifest validation failed: the target '{target.Project}' declares unknown artifact kind '{kind}'. Known kinds: {string.Join(", ", ArtifactKinds.All)}.");
            }
        }

        if (target.ArchiveFormats is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the target '{target.Project}' declares 'archiveFormats' as null; provide a string, an array of strings, or an object keyed by runtime identifier.");
        }

        if (target.ArchiveName is { } archiveName)
        {
            // One template per target is checked against the Manifest's rid count here at
            // load time; the build stage only ever resolves an already-validated template.
            ArchiveNameTemplate.Validate(
                archiveName, manifest.Build.RuntimeIdentifiers.Length, target.Project);
        }

        ValidateArchiveFormats(target, target.ArchiveFormats.Formats);
        ValidateArchiveFormatMap(manifest, target);
        ValidateTarXzAgainstWindowsRids(manifest, target);

        bool declaresExecutables =
            target.Kinds.Contains(ArtifactKinds.Executables, StringComparer.OrdinalIgnoreCase);
        bool declaresToolPackage =
            target.Kinds.Contains(ArtifactKinds.ToolPackage, StringComparer.OrdinalIgnoreCase);

        if (_projectInfoProvider is not null && (declaresExecutables || declaresToolPackage))
        {
            // One evaluation pass answers both kind cross-checks, so a target declaring
            // both kinds evaluates its project once.
            ValidateProjectEvaluation(target, baseDirectory, declaresExecutables, declaresToolPackage);
        }
    }

    /// <summary>
    /// Checks every executables target's resolved archive stems: each stem must stay a plain
    /// file name after token substitution (a runtime identifier can smuggle a separator in),
    /// and no two (target, rid) pairs may resolve to the same stem. An archive path is the
    /// stem plus a format extension under the release folder, so a shared stem would let a
    /// later pair's stale sweep delete, and its archives overwrite, an earlier pair's
    /// archives. The rid takes no part in the ownership key, because the file name carries
    /// the rid only when the stem itself contains it; ownership is still per (target, rid)
    /// pair, so case-equivalent rid declarations on one target are distinct pairs whose
    /// stems collide. Package-kind targets write no
    /// archives, so a project split across kinds keeps its shared default stem without
    /// tripping this check.
    /// </summary>
    /// <param name="manifest">The parsed manifest, holding the targets and declared rids.</param>
    /// <param name="baseDirectory">The manifest's directory, for resolving directory-form project paths.</param>
    /// <exception cref="ManifestException">A resolved stem is not a plain file name, or two (target, rid) pairs share one.</exception>
    private void ValidateArchiveNameStems(Manifest manifest, string baseDirectory)
    {
        Dictionary<string, (ManifestTarget Target, string Rid)> stemOwners = new(StringComparer.OrdinalIgnoreCase);

        foreach (ManifestTarget target in manifest.Targets)
        {
            if (!target.Kinds.Contains(ArtifactKinds.Executables, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            string template = target.ArchiveName ?? ArchiveNameTemplate.Default;
            string projectName = ResolveArchiveProjectName(target, baseDirectory, template);

            foreach (string rid in manifest.Build.RuntimeIdentifiers)
            {
                string stem = ArchiveNameTemplate.Resolve(template, projectName, rid);

                if (!ArchiveNameTemplate.IsPlainFileName(stem))
                {
                    throw new ManifestException(
                        $"Manifest validation failed: the target '{target.Project}' resolves 'archiveName' to '{stem}' for the runtime identifier '{rid}', which is not a plain archive file name. Fix: remove directory separators and invalid file-name characters from the 'archiveName' template or the runtime identifier.");
                }

                // Each distinct (target, rid) pair owns its stem: the same pair repeated (an
                // exactly duplicated rid declaration) keeps its owner, but a different rid -
                // including a case-equivalent one - on the same target is a new pair and may
                // not pass as the existing owner.
                if (stemOwners.TryGetValue(stem, out (ManifestTarget Target, string Rid) existing) &&
                    (!ReferenceEquals(existing.Target, target) ||
                     !string.Equals(existing.Rid, rid, StringComparison.Ordinal)))
                {
                    throw new ManifestException(
                        $"Manifest validation failed: the targets '{existing.Target.Project}' and '{target.Project}' resolve 'archiveName' to the same archive stem '{stem}' (for runtime identifiers '{existing.Rid}' and '{rid}'), so their archives would overwrite each other. Fix: give each executables target a distinct 'archiveName', for example by including '{ArchiveNameTemplate.ProjectToken}'.");
                }

                stemOwners[stem] = (target, rid);
            }
        }
    }

    /// <summary>
    /// Takes the project name a resolved archive stem substitutes for <c>{project}</c>, through
    /// the same project resolution the build stage uses. A template without the token never
    /// substitutes a project name, so its target's project path is not resolved here.
    /// </summary>
    /// <param name="target">The target whose project name is needed.</param>
    /// <param name="baseDirectory">The manifest's directory, for resolving relative project paths.</param>
    /// <param name="template">The target's effective archive-name template.</param>
    /// <returns>The project file name without its extension, or empty when the template omits <c>{project}</c>.</returns>
    private string ResolveArchiveProjectName(ManifestTarget target, string baseDirectory, string template)
    {
        if (!template.Contains(ArchiveNameTemplate.ProjectToken, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        FileInfo projectFile = ResolveProjectFile(target.Project, baseDirectory);

        return Path.GetFileNameWithoutExtension(projectFile.Name);
    }

    /// <summary>
    /// Validates every Stage timeout declared by the Manifest: a declared value must fall
    /// within 0 through the cap, and risky-but-legal values warn. Warnings are advisory and
    /// never block the load. The build section's archive timeout has its own 1 through 3600
    /// range and no no-bound spelling.
    /// </summary>
    private void ValidateStageTimeouts(Manifest manifest, string manifestPath)
    {
        if (manifest.Build.ArchiveTimeout is int archiveSeconds &&
            (archiveSeconds < 1 || archiveSeconds > StageTimeoutResolver.MaxArchiveTimeoutSeconds))
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'build' section declares 'archiveTimeout' of {archiveSeconds} seconds, which is outside the allowed 1 through {StageTimeoutResolver.MaxArchiveTimeoutSeconds} range.");
        }

        ValidateStageTimeout("build", manifest.Build.Timeout, manifestPath);

        if (manifest.Test is not null)
        {
            ValidateStageTimeout("test", manifest.Test.Timeout, manifestPath);
        }

        if (manifest.Packaging is null)
        {
            throw new ManifestException(
                $"Manifest validation failed: the 'packaging' section in {ManifestFileName} is null; provide an object or omit the key.");
        }

        ValidateStageTimeout("packaging", manifest.Packaging.Timeout, manifestPath);
        ValidateStageTimeout("publish", manifest.Publish.Timeout, manifestPath);
    }

    /// <summary>
    /// Checks one Stage timeout: a negative value or one above the cap fails naming the
    /// section and value; 0, values under 60, and values at or above 3600 warn.
    /// </summary>
    /// <exception cref="ManifestException">The timeout is negative or above the cap.</exception>
    private void ValidateStageTimeout(string section, int? timeout, string manifestPath)
    {
        if (timeout is not int seconds)
        {
            return;
        }

        if (seconds < 0 || seconds > MaxStageTimeoutSeconds)
        {
            throw new ManifestException(
                $"Manifest validation failed: the '{section}' section declares 'timeout' of {seconds} seconds, which is outside the allowed 0 through {MaxStageTimeoutSeconds} range.");
        }

        if (seconds == 0)
        {
            Warn(manifestPath, $"the '{section}' section sets 'timeout' to 0, leaving that Stage's children unbounded.");
        }
        else if (seconds < LowStageTimeoutWarningThresholdSeconds)
        {
            Warn(manifestPath, $"the '{section}' section sets 'timeout' to {seconds} seconds, under the {LowStageTimeoutWarningThresholdSeconds}-second advisory threshold.");
        }
        else if (seconds >= HighStageTimeoutWarningThresholdSeconds)
        {
            Warn(manifestPath, $"the '{section}' section sets 'timeout' to {seconds} seconds, at or above the {HighStageTimeoutWarningThresholdSeconds}-second advisory threshold.");
        }
    }

    /// <summary>
    /// Emits one advisory warning to the sink, unless the same message was already emitted
    /// for this manifest file.
    /// </summary>
    private void Warn(string manifestPath, string message)
    {
        if (_emittedWarnings.Add((manifestPath, message)))
        {
            WarningSink?.Invoke(message);
        }
    }

    /// <summary>
    /// Checks one declared format set. Every value must be known and appear at most once.
    /// The flat list is checked once per target, a rid-keyed list once per map entry, and
    /// every error names the rid alongside the target. The known check fixes each accepted
    /// format to one spelling, so ordinal comparison catches duplicates. A rid entry with
    /// no formats fails validation. The error names 'none' as the way to archive nothing
    /// for that rid.
    /// </summary>
    /// <param name="target">The target whose declared formats are checked.</param>
    /// <param name="formats">The flat format list, or one rid's format list.</param>
    /// <param name="rid">The rid owning a map entry, or null for the flat list.</param>
    /// <exception cref="ManifestException">A format is unknown or duplicated, or a rid entry is empty.</exception>
    private static void ValidateArchiveFormats(ManifestTarget target, string[] formats, string? rid = null)
    {
        string subject = rid is null
            ? $"the target '{target.Project}'"
            : $"the target '{target.Project}' for the runtime identifier '{rid}'";

        if (rid is not null && formats.Length == 0)
        {
            throw new ManifestException(
                $"Manifest validation failed: {subject} declares an empty 'archiveFormats' entry; declare at least one format for '{rid}', use '{ArchiveFormats.None}' to archive nothing for '{rid}', or remove the '{rid}' entry to use the rid OS family defaults.");
        }

        List<string> declaredFormats = [];

        foreach (string archiveFormat in formats)
        {
            if (!ArchiveFormats.IsKnown(archiveFormat))
            {
                throw new ManifestException($"Manifest validation failed: {subject} declares unknown archive format '{archiveFormat}'. Known formats: {string.Join(", ", ArchiveFormats.All)}.");
            }

            // One entry archives once, so a duplicate only repeats work. Report it by
            // name instead of deduping silently. IsKnown already fixes each format to
            // one spelling, so ordinal comparison catches every duplicate.
            if (declaredFormats.Contains(archiveFormat))
            {
                throw new ManifestException(
                    $"Manifest validation failed: {subject} declares archive format '{archiveFormat}' more than once; remove the duplicate entry from 'archiveFormats'.");
            }

            declaredFormats.Add(archiveFormat);
        }
    }

    /// <summary>
    /// Validates the rid-keyed <c>archiveFormats</c> spelling. Each map key must be an exact
    /// rid spelled in <c>build.runtimeIdentifiers</c>, with no glob or prefix shortcuts.
    /// Each entry's values pass the same unknown and duplicate checks as the flat list.
    /// The loader leaves a rid listed in the build section but absent from the map alone;
    /// the build stage applies <see cref="ArchiveFormats.DefaultsFor"/> at run time.
    /// </summary>
    /// <param name="manifest">The parsed manifest, holding the declared runtime identifiers.</param>
    /// <param name="target">The target whose rid map is checked.</param>
    /// <exception cref="ManifestException">A key names an undeclared rid, a value is unknown, duplicated, or empty, or a rid's only format cannot be produced.</exception>
    private static void ValidateArchiveFormatMap(Manifest manifest, ManifestTarget target)
    {
        if (target.ArchiveFormats.PerRid is not IReadOnlyDictionary<string, string[]> perRid)
        {
            return;
        }

        foreach ((string rid, string[] formats) in perRid)
        {
            if (!manifest.Build.RuntimeIdentifiers.Contains(rid, StringComparer.Ordinal))
            {
                throw new ManifestException(
                    $"Manifest validation failed: the target '{target.Project}' declares a rid-keyed 'archiveFormats' entry for '{rid}', but '{rid}' is not a runtime identifier declared in build.runtimeIdentifiers ({string.Join(", ", manifest.Build.RuntimeIdentifiers)}). Fix: use an exact declared rid as the key, or add '{rid}' to build.runtimeIdentifiers.");
            }

            ValidateArchiveFormats(target, formats, rid);
            ValidateTarXzForRid(target, rid, formats);
        }
    }

    /// <summary>
    /// Checks one rid's declared formats for the tar.xz conflict. A rid that cannot produce
    /// tar.xz and declares it as its only format would ship no archive. Another format
    /// alongside tar.xz keeps the rid producible; the build stage then skips tar.xz for that
    /// rid with one warning.
    /// </summary>
    /// <param name="target">The target whose map entry is checked.</param>
    /// <param name="rid">The rid owning the declared formats.</param>
    /// <param name="formats">The formats declared for that rid.</param>
    /// <exception cref="ManifestException">tar.xz is the rid's only declared format and cannot be produced.</exception>
    private static void ValidateTarXzForRid(ManifestTarget target, string rid, string[] formats)
    {
        if (formats.Length != 1 ||
            !string.Equals(formats[0], ArchiveFormats.TarXz, StringComparison.Ordinal) ||
            ArchiveFormats.SupportsTarXz(rid))
        {
            return;
        }

        throw new ManifestException(
            $"Manifest validation failed: the target '{target.Project}' declares 'tar.xz' as its only archive format for the runtime identifier '{rid}', but tar.xz cannot be produced for that rid, so it would produce no archive. Fix: declare another archive format (for example '{ArchiveFormats.Zip}') for '{rid}' in 'archiveFormats', or remove '{rid}' from build.runtimeIdentifiers.");
    }

    /// <summary>
    /// A target declaring tar.xz as its only flat archive format while the manifest declares
    /// Windows-family or portable <c>any-*</c> runtime identifiers fails validation: those
    /// rids never produce tar.xz, so the target would ship no archive there. A target declaring
    /// another format alongside tar.xz validates instead: the build stage skips tar.xz, with
    /// one warning per unsupported rid. The rid-keyed spelling makes the same check per rid.
    /// </summary>
    /// <param name="manifest">The parsed manifest, holding the declared runtime identifiers.</param>
    /// <param name="target">The target whose declared formats are checked.</param>
    /// <exception cref="ManifestException">tar.xz is the target's only declared flat format against an unsupported rid.</exception>
    private static void ValidateTarXzAgainstWindowsRids(Manifest manifest, ManifestTarget target)
    {
        if (!target.ArchiveFormats.Formats.Contains(ArchiveFormats.TarXz, StringComparer.Ordinal) ||
            !target.ArchiveFormats.Formats.All(format => string.Equals(format, ArchiveFormats.TarXz, StringComparison.Ordinal)))
        {
            // Absent keys never resolve to tar.xz, and any second declared format still
            // archives every rid, so no conflict can arise.
            return;
        }

        string[] unsupportedRids =
        [
            .. manifest.Build.RuntimeIdentifiers.Where(rid => !ArchiveFormats.SupportsTarXz(rid)),
        ];

        if (unsupportedRids.Length == 0)
        {
            return;
        }

        throw new ManifestException(
            $"Manifest validation failed: the target '{target.Project}' declares 'tar.xz' as its only archive format, but tar.xz cannot be produced for the runtime identifier(s) {string.Join(", ", unsupportedRids)}, so those rids would produce no archive. Fix: declare another archive format (for example '{ArchiveFormats.Zip}') in 'archiveFormats', or remove those runtime identifiers from build.runtimeIdentifiers.");
    }

    /// <summary>
    /// One MSBuild evaluation pass answers the declared kinds' project cross-checks: a
    /// declared executables kind must agree with the evaluated OutputType, and a declared
    /// tool-package kind must agree with the expanded PackAsTool property. Both read expanded
    /// properties - a Directory.Build.props-driven setup stays honoured - and neither emits a
    /// build switch, so the project file stays authoritative.
    /// </summary>
    /// <param name="target">The target declaring the kinds.</param>
    /// <param name="baseDirectory">The manifest's directory, for resolving the project path.</param>
    /// <param name="declaresExecutables">Whether the target declares the executables kind.</param>
    /// <param name="declaresToolPackage">Whether the target declares the tool-package kind.</param>
    /// <exception cref="ManifestException">The evaluation failed, or a declared kind disagrees with it.</exception>
    private void ValidateProjectEvaluation(
        ManifestTarget target, string baseDirectory,
        bool declaresExecutables, bool declaresToolPackage)
    {
        FileInfo projectFile = ResolveProjectFile(target.Project, baseDirectory);

        ProjectEvaluation evaluation;

        try
        {
            evaluation = _projectInfoProvider.EvaluateProject(projectFile);
        }
        catch (Exception ex)
        {
            throw new ManifestException(
                $"Manifest validation failed: could not evaluate '{projectFile.FullName}' to read its expanded properties for the target '{target.Project}'. {ex.Message}");
        }

        if (declaresExecutables && !evaluation.IsExecutableOutput)
        {
            throw new ManifestException(
                $"Manifest validation failed: the target '{target.Project}' declares the '{ArtifactKinds.Executables}' kind but MSBuild evaluation of '{projectFile.FullName}' reports OutputType '{evaluation.OutputType}' (expected 'Exe' or 'WinExe').");
        }

        if (declaresToolPackage && !evaluation.PackAsToolIsTrue)
        {
            // The fix names the declaration site generically: PackAsTool most often lives in
            // an imported props file rather than the project file the target names.
            throw new ManifestException(
                $"Manifest validation failed: the target '{target.Project}' declares the '{ArtifactKinds.ToolPackage}' kind but MSBuild evaluation of '{projectFile.FullName}' reports PackAsTool '{ProjectEvaluation.Display(evaluation.PackAsTool)}' (expected 'true'). Fix: set PackAsTool to true where the project's MSBuild properties are declared - the project file or an imported props file such as Directory.Build.props. ReleaseGen reads the expanded property and never passes the switch itself.");
        }
    }

    /// <summary>
    /// Resolves a target's project value to a project file. Relative paths resolve from the
    /// manifest's directory. Shared by manifest validation and the build stage so both
    /// stages follow one resolution rule.
    /// </summary>
    /// <param name="projectPath">The target's 'project' value.</param>
    /// <param name="baseDirectory">The manifest's directory.</param>
    /// <returns>The resolved project file.</returns>
    /// <exception cref="ManifestException">The path names no project file or is ambiguous.</exception>
    public FileInfo ResolveProjectFile(string projectPath, string baseDirectory)
    {
        string fullPath = Path.IsPathRooted(projectPath)
            ? projectPath
            : Path.Combine(baseDirectory, projectPath);

        bool hasProjectExtension =
            fullPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
            fullPath.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase) ||
            fullPath.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase);

        if (hasProjectExtension)
        {
            return new FileInfo(fullPath);
        }

        List<FileInfo> projectFiles;

        try
        {
            projectFiles =
            [.. new DirectoryInfo(fullPath).EnumerateFiles("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                MatchCasing = MatchCasing.CaseInsensitive,
            }).Where(f =>
                f.Name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                f.Name.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase) ||
                f.Name.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase))];
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or IOException or UnauthorizedAccessException)
        {
            throw new ManifestException(
                $"Manifest validation failed: no .NET project file found at '{projectPath}'. {ex.Message}");
        }

        return projectFiles.Count switch
        {
            1 => projectFiles[0],
            0 => throw new ManifestException(
                $"Manifest validation failed: no .NET project file found at '{projectPath}'."),
            _ => throw new ManifestException(
                $"Manifest validation failed: multiple project files found at '{projectPath}': {string.Join(", ", projectFiles.Select(f => f.Name))}. Name one project file in the target."),
        };
    }
}
