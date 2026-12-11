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

                // The build stage resolves the stem from the target's template (or the default)
                // once here for this (target, rid). Every format of the pair and stale cleanup
                // use that stem, so renamed and default names both clean up correctly. The format
                // supplies the extension. The template never does. The resolved stem must stay a
                // plain file name - token substitution can smuggle a separator in through the
                // rid - or combining it with the output root would escape the release tree.
                string resolvedStem = ArchiveNameTemplate.Resolve(
                    target.ArchiveName ?? ArchiveNameTemplate.Default, projectName, rid);

                if (!ArchiveNameTemplate.IsPlainFileName(resolvedStem))
                {
                    throw new BuildStageException(
                        $"build: target '{target.Project}' with runtime identifier '{rid}' resolves 'archiveName' to '{resolvedStem}', which is not a plain archive file name. Fix: remove directory separators and invalid file-name characters from the 'archiveName' template or the runtime identifier.");
                }

                string archiveStem = Path.Combine(request.OutputRoot.FullName, resolvedStem);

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
    /// Builds one (target, rid) archive entry list: publish-output files, then empty
    /// publish-output directories, then each declared extra at its destination. A missing
    /// extra source fails in both run modes. Publish-output destinations exist only after a
    /// real publish, so the collision check against them runs in execute mode; collisions
    /// among extras already failed at parse. Destination comparison follows the rid:
    /// case-insensitive for Windows-family rids, case-sensitive for Unix-based rids.
    /// </summary>
    /// <param name="target">The target whose extras join the archive.</param>
    /// <param name="rid">The runtime identifier of the archive.</param>
    /// <param name="manifestDirectory">The directory that relative source paths resolve from.</param>
    /// <param name="outputDirectory">The rid's publish output folder.</param>
    /// <param name="runMode">Whether this is a real run or a dry run.</param>
    /// <returns>The source file and archive entry name pairs every format writes.</returns>
    /// <exception cref="BuildStageException">An extra file is missing, or its destination duplicates or overlaps one used by a publish-output file or another extra.</exception>
    private static List<(string SourcePath, string EntryName)> ResolveArchiveEntries(
        ManifestTarget target,
        string rid,
        string manifestDirectory,
        DirectoryInfo outputDirectory,
        StageRunMode runMode)
    {
        List<(string SourcePath, string EntryName)> entries = [];
        StringComparison comparison = ArchiveDestinations.ComparisonFor(rid);
        HashSet<string> destinations = new(ArchiveDestinations.ComparerFor(comparison));
        HashSet<string> directoryDestinations = new(ArchiveDestinations.ComparerFor(comparison));
        string subject = $"build: target '{target.Project}' with runtime identifier '{rid}'";

        if (runMode == StageRunMode.Execute && Directory.Exists(outputDirectory.FullName))
        {
            AddPublishOutputEntries(entries, destinations, directoryDestinations, outputDirectory);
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

            if (!destinations.Add(destination))
            {
                throw new BuildStageException(
                    $"{subject} declares 'extraFiles' destination '{destination}', which collides with a publish-output file or another extra file. Fix: give the extra file a distinct 'destination' in 'extraFiles'.");
            }

            if (directoryDestinations.Contains(destination))
            {
                throw new BuildStageException(
                    $"{subject} declares 'extraFiles' destination '{destination}', which collides with an empty publish-output directory. Fix: give the extra file a distinct 'destination' in 'extraFiles'.");
            }

            if (ArchiveDestinations.HasAncestorOrDescendant(destinations, destination, comparison) ||
                ArchiveDestinations.IsParentOfAny(destination, directoryDestinations, comparison))
            {
                throw new BuildStageException(
                    $"{subject} declares 'extraFiles' destination '{destination}', which is a parent or child of a publish-output file or another extra file. Fix: use a destination that does not overlap another archive path.");
            }

            entries.Add((sourcePath, destination));
        }

        return entries;
    }

    /// <summary>
    /// Adds the publish-output files and empty directories under <paramref name="outputDirectory"/>
    /// to the entry list. File destinations join <paramref name="destinations"/>; directory
    /// paths join <paramref name="directoryDestinations"/> without the trailing slash each
    /// entry name carries. A directory holding only empty subdirectories gets no record of
    /// its own: the subdirectory records recreate it on extraction.
    /// </summary>
    /// <param name="entries">The entry list being built.</param>
    /// <param name="destinations">The file destinations already claimed.</param>
    /// <param name="directoryDestinations">The empty-directory paths already claimed.</param>
    /// <param name="outputDirectory">The rid's publish output folder.</param>
    private static void AddPublishOutputEntries(
        List<(string SourcePath, string EntryName)> entries,
        HashSet<string> destinations,
        HashSet<string> directoryDestinations,
        DirectoryInfo outputDirectory)
    {
        foreach (string file in Directory.EnumerateFiles(outputDirectory.FullName, "*", SearchOption.AllDirectories))
        {
            string entryName = Path.GetRelativePath(outputDirectory.FullName, file).Replace('\\', '/');
            entries.Add((file, entryName));
            destinations.Add(entryName);
        }

        // Empty directories carry no files, so file enumeration alone would drop them from
        // every archive. Each one joins the entry list as a directory record.
        foreach (string directory in Directory.EnumerateDirectories(outputDirectory.FullName, "*", SearchOption.AllDirectories))
        {
            if (Directory.EnumerateFileSystemEntries(directory).Any())
            {
                continue;
            }

            string directoryName = Path.GetRelativePath(outputDirectory.FullName, directory).Replace('\\', '/');
            entries.Add((directory, directoryName + "/"));
            directoryDestinations.Add(directoryName);
        }
    }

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