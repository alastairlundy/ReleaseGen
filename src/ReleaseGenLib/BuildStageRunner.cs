using ReleaseGenLib.Exceptions;

namespace ReleaseGenLib;

using System.Linq;
using CliInvoke.Core;
using CliInvoke.Core.Exceptions;
using Abstractions;
using Models;

/// <summary>
/// The build stage runner: runs <c>dotnet publish -c Release -r &lt;rid&gt;</c> once per
/// (target project x configured rid) through CliInvoke, fail-fast on the first failing
/// target/rid with an error naming both plus the exit code, and attaches per-target
/// archives for executables-kind outputs. A target's declared <c>extraFiles</c> join those
/// archives at their destinations; the per-rid publish folder stays publish-output-only.
/// When the manifest's build section enables <c>debug</c>, the same publish runs again with
/// <c>-c Debug</c> after the Release pass. Debug publishes write binaries only, with no
/// archives and no packages, so the Release tree keeps the stage-handoff layout.
///
/// <para>
/// Output layout, all under the invocation directory:
/// <c>release/&lt;rid&gt;/&lt;project-name&gt;/</c> holds one target's Release publish binaries for
/// that rid, and its archive sits beside the per-rid folders under <c>release/</c>. The Debug
/// pass writes to <c>release/debug/&lt;rid&gt;/&lt;project-name&gt;/</c> instead. Each (target, rid)
/// resolves its formats from the <c>archiveFormats</c> key: the rid's entry when the key is
/// rid-keyed, the declared list when it is a string or list, or the rid OS family defaults when
/// the key is absent or omits that rid. Windows-family and portable <c>any-*</c> rids default to
/// zip, and Unix-based rids default to zip plus tar.gz. The build stage writes one archive per
/// resolved format per (target, rid). It resolves the archive stem from the target's
/// <c>archiveName</c> token template (default <c>{project}-{rid}</c>) once per (target, rid) and
/// uses that stem for every format of the pair and for stale cleanup. The format supplies the
/// extension. Package-kind-only targets are never archived.
/// </para>
///
/// <para>
/// Publish output reaches the caller only through the request's line sinks - this type never
/// writes to the console - and no publish line is filtered or suppressed, so the SDK's
/// IL3000-family analyzer warnings pass through intact. Each publish command's captured
/// output is replayed to the sinks as soon as that publish completes rather than interleaved
/// live; fail-fast still stops the stage at the first failing rid.
/// </para>
/// </summary>
public sealed class BuildStageRunner : IBuildStageRunner
{
    /// <summary>
    /// Generous cap on captured publish output so long builds do not truncate warnings before
    /// they reach the console; <see cref="BufferedProcessResult.WasTruncated"/> still
    /// reports any overflow.
    /// </summary>
    private const long MaxBufferedOutputBytes = 64 * 1024 * 1024;

    /// <summary>
    /// The configuration names the two publish passes use. The Debug name is fixed by the
    /// manifest contract, so there is no configuration-name key to resolve.
    /// </summary>
    private const string ReleaseConfiguration = "Release";
    private const string DebugConfiguration = "Debug";

    /// <summary>
    /// The folder under the output root that holds the Debug pass, kept separate from the
    /// Release tree the later stages read.
    /// </summary>
    private const string DebugOutputDirectoryName = "debug";

    /// <summary>
    /// The archive extensions a previous run's stale archive may carry; the sweep deletes every
    /// one beside each archive stem so switching archive formats leaves no orphaned file.
    /// </summary>
    private static readonly string[] StaleArchiveExtensions = [".zip", ".tar.gz", ".tar.xz"];

    /// <summary>
    /// Zip and tar.gz compress through managed streams with no timeout, so their plan prints no
    /// bound; only tar.xz's <c>xz</c> child carries the archive Stage's bound.
    /// </summary>
    private static readonly ProcessExitConfiguration UnboundedArchiveExitConfiguration =
        new(ProcessTimeoutPolicy.None);

    private readonly IManifestLoader _manifestLoader;
    private readonly IProcessInvoker _processInvoker;
    private readonly IBuildArchiver _buildArchiver;

    public BuildStageRunner(IManifestLoader manifestLoader, IProcessInvoker processInvoker, IBuildArchiver buildArchiver)
    {
        _manifestLoader = manifestLoader;
        _processInvoker = processInvoker;
        _buildArchiver = buildArchiver;
    }

    /// <inheritdoc />
    /// <exception cref="BuildStageException">Thrown when a publish command invocation exited nonzero, the output folder is missing when archiving, or an extra file source is missing or its destination collides.</exception>
    /// <exception cref="ManifestException">Thrown when a target's project path or archive format fails validation.</exception>
    public async Task RunAsync(BuildStageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Publish children run under the Stage's bound; the archive child has its own,
        // smaller bound so a stalled xz cannot hold the Stage indefinitely.
        PlannedCommandRunner plannedCommandRunner = new(_processInvoker)
        {
            ExitConfiguration = ProcessExitConfiguration.WithMaxBufferedOutputBytes(
                StageTimeoutResolver.Resolve(
                    StageTimeoutResolver.StageKind.Build,
                    request.ManifestTimeoutSeconds,
                    request.TimeoutOverrideSeconds),
                MaxBufferedOutputBytes),
        };

        ProcessExitConfiguration archiveExitConfiguration = StageTimeoutResolver.ResolveArchive(
            request.ManifestArchiveTimeoutSeconds,
            request.ArchiveTimeoutOverrideSeconds);

        // Only tar.xz's xz child is bounded; zip and tar.gz report no bound so the plan does
        // not claim a timeout the archiver never enforces for them.
        PlannedCommandRunner boundedArchiveCommandRunner = new(_processInvoker)
        {
            ExitConfiguration = archiveExitConfiguration,
        };

        PlannedCommandRunner unboundedArchiveCommandRunner = new(_processInvoker)
        {
            ExitConfiguration = UnboundedArchiveExitConfiguration,
        };

        Manifest manifest = request.Manifest;
        string[] runtimeIdentifiers = request.RuntimeIdentifierSubset ?? manifest.Build.RuntimeIdentifiers;

        if (manifest.Targets.Count == 0)
        {
            // An expected condition is a named report, not an exception.
            request.WriteErrorLine?.Invoke("build: the manifest declares no targets; nothing to publish.");
            return;
        }

        if (runtimeIdentifiers.Length == 0)
        {
            request.WriteErrorLine?.Invoke(
                "build: the manifest's build section declares no runtimeIdentifiers; nothing to publish.");
            return;
        }

        foreach (ManifestTarget target in manifest.Targets)
        {
            FileInfo projectFile = _manifestLoader.ResolveProjectFile(target.Project, request.ManifestDirectory.FullName);
            string projectName = Path.GetFileNameWithoutExtension(projectFile.Name);
            bool isExecutablesTarget =
                target.Kinds.Contains(ArtifactKinds.Executables, StringComparer.OrdinalIgnoreCase);

            foreach (string rid in runtimeIdentifiers)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // The single format resolver: the rid's map entry takes precedence, then the
                // flat list, then the rid OS family defaults. The loader leaves a declared rid
                // absent from the map, so this loop alone creates a default at run time.
                string[] archiveFormats =
                    target.ArchiveFormats.PerRid is { } perRid &&
                    perRid.TryGetValue(rid, out string[]? mappedFormats)
                        ? mappedFormats
                        : target.ArchiveFormats.Formats.Length > 0
                            ? target.ArchiveFormats.Formats
                            : ArchiveFormats.DefaultsFor(rid);

                // The switch basis follows the resolved formats. A rid map may give
                // different rids different formats, so the single-file switch is decided
                // per (target, rid).
                PublishSwitchSet switches = BuildSwitchResolver.Resolve(
                    request.Preset, manifest.Build, SwitchBasisFormat(archiveFormats));

                DirectoryInfo outputDirectory =
                    new(Path.Combine(request.OutputRoot.FullName, rid, projectName));

                // Only an executables-kind target ever resolves an archive stem: every format
                // of the pair and stale cleanup use that stem, so renamed and default names
                // both clean up correctly. The format supplies the extension. The template
                // never does. The resolved stem must stay a plain file name - token
                // substitution can smuggle a separator in through the rid - or combining it
                // with the output root would escape the release tree. A package-only target
                // writes no archive and sweeps none, so it neither resolves nor validates a
                // stem it would never use.
                string archiveStem = string.Empty;

                if (isExecutablesTarget)
                {
                    string resolvedStem = ArchiveNameTemplate.Resolve(
                        target.ArchiveName ?? ArchiveNameTemplate.Default, projectName, rid);

                    if (!ArchiveNameTemplate.IsPlainFileName(resolvedStem))
                    {
                        throw new BuildStageException(
                            $"build: target '{target.Project}' with runtime identifier '{rid}' resolves 'archiveName' to '{resolvedStem}', which is not a plain archive file name. Fix: remove directory separators and invalid file-name characters from the 'archiveName' template or the runtime identifier.");
                    }

                    archiveStem = Path.Combine(request.OutputRoot.FullName, resolvedStem);
                }

                // Deterministic local output: a previous run's stale folder or archive must not
                // leak into this run's binaries (the release/ tree is ours to manage).
                // Writes only in a real run - the dry-run report leaves the tree untouched.
                // Fresh OS-level checks: DirectoryInfo/FileInfo cache their first probe.
                if (request.RunMode == StageRunMode.Execute)
                {
                    RemoveFolderIfPresent(outputDirectory);

                    // Only executables targets write archives. A package-only target can share
                    // a default stem with an executables target on the same project, so letting
                    // it sweep that stem would delete the other target's archives.
                    if (isExecutablesTarget)
                    {
                        // Remove any stale archive for this (target, rid) under the resolved stem,
                        // regardless of the format a previous run used, so switching formats leaves
                        // no orphaned file beside the new one.
                        foreach (string staleExtension in StaleArchiveExtensions)
                        {
                            string stalePath = archiveStem + staleExtension;
                            if (File.Exists(stalePath))
                            {
                                File.Delete(stalePath);
                            }
                        }
                    }
                }

                await RunPublishPassAsync(
                        request, plannedCommandRunner, projectFile, target, rid,
                        ReleaseConfiguration, outputDirectory, switches, cancellationToken)
                    .ConfigureAwait(false);

                // Only executables-kind outputs get archives; package kinds and 'none' never
                // do. tar.xz on a Windows-family or portable any-* rid is skipped with one
                // warning per (target, rid) pair.
                if (isExecutablesTarget)
                {
                    // One entry list serves every format of this (target, rid): publish-output
                    // files first, then the declared extras. The source checks run in dry run
                    // too, before the plan is built and without writing anything - but only
                    // when this rid actually produces an archive. A rid resolving to 'none'
                    // alone, or to formats it cannot produce, has no archive to check extras
                    // against, exactly as a package-kind target has none.
                    bool hasWritableFormat = archiveFormats.Any(
                        format => IsWritableArchiveFormat(format, rid));
                    List<(string SourcePath, string EntryName)> archiveEntries = hasWritableFormat
                        ? ResolveArchiveEntries(
                            target, rid, request.ManifestDirectory.FullName, outputDirectory, request.RunMode)
                        : [];

                    foreach (string archiveFormat in archiveFormats)
                    {
                        if (string.Equals(archiveFormat, ArchiveFormats.None, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        bool isTarXz = string.Equals(archiveFormat, ArchiveFormats.TarXz, StringComparison.Ordinal);

                        if (isTarXz && !ArchiveFormats.SupportsTarXz(rid))
                        {
                            request.WriteErrorLine?.Invoke(
                                $"build: target '{target.Project}' with runtime identifier '{rid}' skips archive format '{ArchiveFormats.TarXz}': tar.xz cannot be produced for Windows-family or portable (any-*) runtime identifiers.");
                            continue;
                        }

                        FileInfo archiveFile = new(archiveStem + ArchiveExtension(archiveFormat));

                        // The archiver re-checks at run time that the publish output folder
                        // exists; the plan reports that guard as conditional.
                        PlannedCommand archiveCommand = new()
                        {
                            CommandLine =
                                $"build: archiving '{outputDirectory.FullName}' to '{archiveFile.FullName}' ({archiveFormat}).",
                            ExecuteAsync = token => _buildArchiver.CreateArchiveAsync(
                                outputDirectory, archiveFile, archiveFormat, token,
                                isTarXz ? archiveExitConfiguration : null, archiveEntries),
                            ArtifactPaths = [archiveFile.FullName],
                            Condition = $"output folder '{outputDirectory.FullName}' exists",
                        };

                        PlannedCommandRunner archiveRunner = isTarXz
                            ? boundedArchiveCommandRunner
                            : unboundedArchiveCommandRunner;

                        await archiveRunner.RunAsync(
                                archiveCommand, request.RunMode, request.WriteLine, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                DirectoryInfo debugOutputDirectory = new(Path.Combine(
                    request.OutputRoot.FullName, DebugOutputDirectoryName, rid, projectName));

                if (manifest.Build.Debug)
                {
                    // Debug output stays under its own subtree so the Release tree handed to
                    // later stages keeps only Release binaries and archives. No archive step
                    // follows this pass, and the package stage reads the Release tree alone.
                    if (request.RunMode == StageRunMode.Execute)
                    {
                        RemoveFolderIfPresent(debugOutputDirectory);
                    }

                    await RunPublishPassAsync(
                            request, plannedCommandRunner, projectFile, target, rid,
                            DebugConfiguration, debugOutputDirectory, switches, cancellationToken)
                        .ConfigureAwait(false);
                }
                else if (request.RunMode == StageRunMode.Execute)
                {
                    // A Release-only run removes the Debug output that an earlier
                    // debug-enabled run produced for this (target, rid). Stale Debug
                    // binaries must not remain in the tree.
                    RemoveFolderIfPresent(debugOutputDirectory);
                }
            }
        }

        request.WriteLine?.Invoke(
            request.RunMode == StageRunMode.Execute
                ? $"build: published {manifest.Targets.Count} target(s) x {runtimeIdentifiers.Length} runtime identifier(s) under '{request.OutputRoot.FullName}'."
                : $"build: planned {manifest.Targets.Count} target(s) x {runtimeIdentifiers.Length} runtime identifier(s); the dry run wrote nothing.");    }

    /// <summary>
    /// Plans and runs one publish pass for a (target, rid) pair. The configuration appears in
    /// the printed command line and in the arguments the real run passes, so the dry report
    /// shows the same publish the execution performs. A failing child stops the stage through
    /// <see cref="BuildStageException"/> and names the target, rid, and configuration.
    /// </summary>
    /// <param name="request">The build-stage request carrying the manifest and line sinks.</param>
    /// <param name="plannedCommandRunner">The runner that executes or prints this pass.</param>
    /// <param name="projectFile">The resolved project file to publish.</param>
    /// <param name="target">The target being published, for the wording.</param>
    /// <param name="rid">The runtime identifier being published.</param>
    /// <param name="configuration">The configuration name, Release or Debug.</param>
    /// <param name="outputDirectory">The folder receiving this pass's publish binaries.</param>
    /// <param name="switches">The switches resolved once for this (target, rid) pair.</param>
    /// <param name="cancellationToken">The stage's cancellation token.</param>
    /// <exception cref="BuildStageException">The publish child timed out or exited nonzero.</exception>
    private static async Task RunPublishPassAsync(
        BuildStageRequest request,
        PlannedCommandRunner plannedCommandRunner,
        FileInfo projectFile,
        ManifestTarget target,
        string rid,
        string configuration,
        DirectoryInfo outputDirectory,
        PublishSwitchSet switches,
        CancellationToken cancellationToken)
    {
        List<string> argumentList =
        [
            "publish",
            projectFile.FullName,
            "-c",
            configuration,
            "-r",
            rid,
            "-o",
            outputDirectory.FullName,
            .. switches.ToArguments(),
        ];

        // One line both printed modes show, and the process the runner executes only in a
        // real run. The configuration is part of the command line through '-c'.
        PlannedCommand publishCommand = new()
        {
            CommandLine = $"build: dotnet {string.Join(' ', argumentList)}",
            TargetFilePath = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet",
            ArgumentList = argumentList,
            WorkingDirectory = request.ManifestDirectory.FullName,
            ArtifactPaths = [outputDirectory.FullName],
            Diagnosis = () =>
                $"build: this publish targets '{target.Project}' for runtime identifier '{rid}' in configuration '{configuration}'; a nonzero exit stops the stage at the first failing target and rid.",
        };

        BufferedProcessResult? result;
        try
        {
            result = await plannedCommandRunner.RunAsync(
                publishCommand, request.RunMode, request.WriteLine, cancellationToken,
                request.WriteDiagnosisLine).ConfigureAwait(false);
        }
        catch (CliInvokeTimeoutException)
        {
            // A timer firing is a Stage timeout, never a user cancellation. Fail through
            // the same exception the nonzero-exit path uses.
            throw new BuildStageException(
                $"build: Stage timeout: the 'dotnet publish' child for target '{target.Project}' with runtime identifier '{rid}' in configuration '{configuration}' timed out at the build Stage's {StageTimeoutResolver.FormatBound(plannedCommandRunner.ExitConfiguration)} bound.");
        }
        catch (OperationCanceledException)
        {
            // A caller-requested cancellation keeps its path.
            throw;
        }

        // The dry-run report printed the plan; nothing ran, so there is no result to replay
        // or fail on.
        if (result is not null)
        {
            await ReplayPublishResultAsync(
                    result, request, target, rid, configuration, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Deletes one output folder left by an earlier run so stale binaries cannot survive
    /// into this run. Only execute mode calls it, and a dry run leaves both release trees
    /// untouched.
    /// </summary>
    /// <param name="directory">The output folder to clear.</param>
    private static void RemoveFolderIfPresent(DirectoryInfo directory)
    {
        if (Directory.Exists(directory.FullName))
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    /// <summary>
    /// Builds one (target, rid) archive entry list: publish-output files first, then empty
    /// publish-output directories, then each declared extra at its destination. A missing
    /// extra source fails in both run modes. Publish-output destinations exist only after a
    /// real publish, so the collision checks against them run in execute mode. Destination
    /// comparison follows the rid OS family, and a destination conflicts with a file when it
    /// equals that file or passes through it. A destination also conflicts with an empty
    /// published directory when it equals that directory or sits above it; a destination
    /// beneath an empty directory is allowed.
    /// </summary>
    /// <param name="target">The target whose extras join the archive.</param>
    /// <param name="rid">The runtime identifier of the archive.</param>
    /// <param name="manifestDirectory">The directory that relative source paths resolve from.</param>
    /// <param name="outputDirectory">The rid's publish output folder.</param>
    /// <param name="runMode">Whether this is a real run or a dry run.</param>
    /// <returns>The source file and archive entry name pairs every format writes.</returns>
    /// <exception cref="BuildStageException">An extra file is missing or claims a destination already used by a publish-output file, another extra, or an empty publish-output directory.</exception>
    private static List<(string SourcePath, string EntryName)> ResolveArchiveEntries(
        ManifestTarget target,
        string rid,
        string manifestDirectory,
        DirectoryInfo outputDirectory,
        StageRunMode runMode)
    {
        List<(string SourcePath, string EntryName)> entries = [];
        List<string> destinations = [];
        List<string> emptyDirectories = [];

        // Destination comparison follows the rid's filesystem. A Windows-family rid extracts
        // archives onto a case-insensitive filesystem, so case variants of one path collide
        // there. A Unix-based rid keeps case variants distinct.
        StringComparison comparison = rid.StartsWith("win", StringComparison.OrdinalIgnoreCase)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string subject = $"build: target '{target.Project}' with runtime identifier '{rid}'";

        if (runMode == StageRunMode.Execute && Directory.Exists(outputDirectory.FullName))
        {
            foreach (string file in Directory.EnumerateFiles(outputDirectory.FullName, "*", SearchOption.AllDirectories))
            {
                string entryName = Path.GetRelativePath(outputDirectory.FullName, file).Replace('\\', '/');
                entries.Add((file, entryName));
                destinations.Add(entryName);
            }

            foreach ((string directoryPath, string entryName) in EmptyDirectoryEntries(outputDirectory, entries))
            {
                entries.Add((directoryPath, entryName));
                emptyDirectories.Add(entryName.TrimEnd('/'));
            }
        }

        foreach (ExtraFile extra in target.ExtraFiles)
        {
            string sourcePath = Path.IsPathRooted(extra.Source)
                ? extra.Source
                : Path.Combine(manifestDirectory, extra.Source);
            string destination = extra.Destination ?? SourceFileName(extra.Source);

            if (!File.Exists(sourcePath))
            {
                throw new BuildStageException(
                    $"{subject} declares 'extraFiles' source '{extra.Source}' at '{sourcePath}', which does not exist. Fix: create the file or correct the 'source' value in 'extraFiles'.");
            }

            string? conflicting = destinations.FirstOrDefault(
                existing => DestinationsConflict(destination, existing, comparison));

            if (conflicting is not null)
            {
                throw new BuildStageException(
                    $"{subject} declares 'extraFiles' destination '{destination}', which collides with '{conflicting}', a publish-output file or another extra file. One destination is a file that the other uses as a folder, or both name the same file. Fix: give the extra file a distinct 'destination' in 'extraFiles'.");
            }

            RejectEmptyDirectoryConflict(subject, destination, emptyDirectories, comparison);

            // Resolve an extra-file symbolic link to its final target so every format archives
            // the target's contents as a regular file: the zip writer opens through the link,
            // while the tar writer would otherwise store the link itself. Publish-output
            // entries keep their existing link handling; only extras resolve here.
            string resolvedSourcePath = File.ResolveLinkTarget(sourcePath, returnFinalTarget: true)?.FullName ?? sourcePath;

            destinations.Add(destination);
            entries.Add((resolvedSourcePath, destination));
        }

        return entries;
    }

    /// <summary>
    /// Rejects an extra destination that takes an empty published directory's name or sits
    /// above one. A destination beneath an empty directory is allowed.
    /// </summary>
    /// <param name="subject">The target and rid, for the error wording.</param>
    /// <param name="destination">The extra file's archive destination.</param>
    /// <param name="emptyDirectories">Empty published directory names, without trailing slashes.</param>
    /// <param name="comparison">The comparison the rid OS family requires.</param>
    /// <exception cref="BuildStageException">The destination conflicts with an empty directory.</exception>
    private static void RejectEmptyDirectoryConflict(
        string subject,
        string destination,
        IReadOnlyList<string> emptyDirectories,
        StringComparison comparison)
    {
        string? conflicting = emptyDirectories.FirstOrDefault(
            directory => destination.Equals(directory, comparison) ||
                         directory.StartsWith(destination + "/", comparison));

        if (conflicting is null)
        {
            return;
        }

        throw new BuildStageException(
            $"{subject} declares 'extraFiles' destination '{destination}', which collides with the empty publish-output directory '{conflicting}'. An extra file cannot take an empty directory's name or sit above it. Fix: give the extra file a distinct 'destination' in 'extraFiles'.");
    }

    /// <summary>
    /// Lists the publish-output directories that hold no files under them. A directory with
    /// no files produces no file entry, so the archive needs an entry for it or the
    /// directory is lost. Each entry name ends in a slash. Extra files never add a
    /// directory entry, so this list covers the publish folder only. The directories
    /// that do hold files are derived from the file entries already collected - every
    /// ancestor folder of a file - so the folder is scanned once instead of rescanning
    /// each subtree.
    /// </summary>
    /// <param name="outputDirectory">The rid publish output folder.</param>
    /// <param name="fileEntries">The publish-output file entries already collected, with archive-root-relative names.</param>
    /// <returns>One entry per empty published directory.</returns>
    private static List<(string SourcePath, string EntryName)> EmptyDirectoryEntries(
        DirectoryInfo outputDirectory,
        IReadOnlyList<(string SourcePath, string EntryName)> fileEntries)
    {
        HashSet<string> directoriesWithFiles = new(StringComparer.Ordinal);

        foreach ((string _, string entryName) in fileEntries)
        {
            string[] segments = entryName.Split('/');

            for (int depth = 1; depth < segments.Length; depth++)
            {
                directoriesWithFiles.Add(string.Join('/', segments[..depth]));
            }
        }

        List<(string SourcePath, string EntryName)> entries = [];

        foreach (string directory in Directory.EnumerateDirectories(outputDirectory.FullName, "*", SearchOption.AllDirectories))
        {
            string relativeName = Path.GetRelativePath(outputDirectory.FullName, directory).Replace('\\', '/');

            if (directoriesWithFiles.Contains(relativeName))
            {
                continue;
            }

            entries.Add((directory, relativeName + "/"));
        }

        return entries;
    }

    /// <summary>
    /// Reports whether two archive destinations cannot both exist in one archive. The
    /// destinations conflict when they are equal, or when one passes through the other as a
    /// folder. Sibling destinations under one folder do not conflict.
    /// </summary>
    /// <param name="destination">One destination, with forward slashes.</param>
    /// <param name="other">The other destination, with forward slashes.</param>
    /// <param name="comparison">The comparison the rid OS family requires.</param>
    /// <returns><see langword="true"/> when the destinations conflict.</returns>
    private static bool DestinationsConflict(string destination, string other, StringComparison comparison) =>
        destination.Equals(other, comparison) ||
        destination.StartsWith(other + "/", comparison) ||
        other.StartsWith(destination + "/", comparison);

    /// <summary>
    /// Takes the file name from an extra's source with either slash form. A default
    /// destination then resolves the same way on every host OS.
    /// </summary>
    /// <param name="source">The declared source path.</param>
    /// <returns>The last non-empty path segment.</returns>
    private static string SourceFileName(string source) =>
        source.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)[^1];

    /// <summary>
    /// Replays one executed publish command's captured output through the request's sinks and fails the
    /// stage on a nonzero exit, naming the target, the rid, the configuration, and the exit code.
    /// </summary>
    /// <param name="result">The executed publish command's process result.</param>
    /// <param name="request">The build-stage request carrying the line sinks.</param>
    /// <param name="target">The target being published, for the wording.</param>
    /// <param name="rid">The runtime identifier being published, for the wording.</param>
    /// <param name="configuration">The configuration name, Release or Debug, for the wording.</param>
    /// <param name="cancellationToken">The stage's cancellation token.</param>
    /// <exception cref="BuildStageException">The publish command invocation exited nonzero.</exception>
    private static async Task ReplayPublishResultAsync(
        BufferedProcessResult result,
        BuildStageRequest request,
        ManifestTarget target,
        string rid,
        string configuration,
        CancellationToken cancellationToken)
    {
        await ReplayLines(result.StandardOutput, request.WriteLine, cancellationToken).ConfigureAwait(false);

        if (result.WasTruncated)
        {
            request.WriteErrorLine?.Invoke(
                $"build: publish output for target '{target.Project}' with runtime identifier '{rid}' in configuration '{configuration}' was truncated; some lines did not reach the console.");
        }

        await ReplayLines(result.StandardError, request.WriteErrorLine, cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            throw new BuildStageException(
                $"build: dotnet publish failed for target '{target.Project}' with runtime identifier '{rid}' in configuration '{configuration}' (exit code {result.ExitCode}).");
        }
    }

    /// <summary>
    /// The archive format switch resolution keys on: the Windows single-file default asks
    /// whether the target is zip-archived, so a declared list counts as zip-archived when it
    /// carries zip anywhere; otherwise the first declared format carries the answer.
    /// </summary>
    /// <param name="archiveFormats">The target's resolved format list (never empty).</param>
    /// <returns>The format the switch resolver should treat as the target's archive format.</returns>
    private static string SwitchBasisFormat(string[] archiveFormats) =>
        archiveFormats.Contains(ArchiveFormats.Zip, StringComparer.Ordinal)
            ? ArchiveFormats.Zip
            : archiveFormats[0];

    /// <summary>
    /// Whether one resolved format produces an archive for a rid: every format except
    /// <c>none</c> does, except tar.xz on a rid that cannot produce it (the build stage skips
    /// that pairing with a warning). A rid with no writable format writes no archive, so its
    /// extra files are never resolved or checked.
    /// </summary>
    /// <param name="archiveFormat">One resolved archive format.</param>
    /// <param name="rid">The runtime identifier being archived for.</param>
    /// <returns><see langword="true"/> when the format writes an archive for the rid.</returns>
    private static bool IsWritableArchiveFormat(string archiveFormat, string rid) =>
        !string.Equals(archiveFormat, ArchiveFormats.None, StringComparison.Ordinal) &&
        !(string.Equals(archiveFormat, ArchiveFormats.TarXz, StringComparison.Ordinal) &&
          !ArchiveFormats.SupportsTarXz(rid));

    /// <summary>
    /// The file extension one archive format writes: zip is the plain '.zip', and the two tar
    /// formats carry their compression suffix ('.tar.gz', '.tar.xz').
    /// </summary>
    /// <param name="archiveFormat">One of <see cref="ArchiveFormats.All"/>.</param>
    /// <returns>The extension, including its leading dot.</returns>
    private static string ArchiveExtension(string archiveFormat) =>
        string.Equals(archiveFormat, ArchiveFormats.TarGz, StringComparison.OrdinalIgnoreCase)
            ? ".tar.gz"
            : string.Equals(archiveFormat, ArchiveFormats.TarXz, StringComparison.OrdinalIgnoreCase)
                ? ".tar.xz"
                : ".zip";

    /// <summary>
    /// Replays captured process output to the sink one line at a time, dropping only empty
    /// lines. No content-based filtering: IL3000-family analyzer warnings pass through.
    /// </summary>
    /// <param name="text">The captured stdout or stderr text.</param>
    /// <param name="sink">The line sink; null swallows the lines.</param>
    /// <param name="cancellationToken"></param>
    private static async Task ReplayLines(string? text, Action<string>? sink, CancellationToken cancellationToken)
    {
        if (sink is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        using StringReader reader = new(text);

        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length > 0)
            {
                sink(line);
            }
        }
    }
}