/*
    ReleaseGen
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Core.Exceptions;
using ReleaseGen.Cli.Exceptions;

namespace ReleaseGen.Cli.Commands;

/// <summary>
/// Runs one artifact kind's pack invocation for the package stage: a single
/// <c>dotnet pack -c Release -o &lt;output&gt;</c> per declared kind. Only declared kinds are
/// produced and nothing is inferred from the project file: <c>lib-package</c> and
/// <c>tool-package</c> are the same pack shape landing in different output partitions
/// (<c>release/packages/lib|tool/&lt;project-name&gt;</c> under the invocation directory).
/// Whether a pack yields a dotnet tool is the project's own <c>PackAsTool</c> configuration,
/// not something this stage reads. Any other kind is rejected with an error naming it; the
/// stage command never dispatches the build stage's <c>executables</c> kind here.
///
/// <para>
/// Pack output reaches the caller only through the line sinks - this type never writes to
/// the console - and no pack line is filtered, mirroring the build stage's pass-through.
/// Each pack's captured output is replayed to the sinks as soon as that pack completes
/// rather than interleaved live; a nonzero exit fails fast with a
/// <see cref="PackageStageException"/> naming the target, the kind, and the exit code.
/// </para>
/// </summary>
public sealed class PackageKindRunner
{
    private readonly IProcessInvoker _processInvoker;
    private readonly ProcessExitConfiguration _exitConfiguration;

    /// <summary>
    /// Creates the packaging Stage's runner.
    /// </summary>
    /// <param name="processInvoker">The CliInvoke invoker behind spawned pack records.</param>
    /// <param name="exitConfiguration">
    /// The packaging Stage's resolved configuration - the caller resolves it from
    /// <see cref="StageTimeoutResolver"/> so the bound comes from one home. It is handed to
    /// every Target's pack child individually, not spread across the Stage as one deadline.
    /// </param>
    public PackageKindRunner(IProcessInvoker processInvoker, ProcessExitConfiguration exitConfiguration)
    {
        _processInvoker = processInvoker;
        _exitConfiguration = exitConfiguration;
    }

    /// <summary>
    /// Plans and runs <c>dotnet pack -c Release -o &lt;output&gt;</c> once for the given project
    /// and kind: the invocation is a shared planned record the runner executes, or prints
    /// without running it under the dry-run report.
    /// </summary>
    /// <param name="projectFile">The project file to pack.</param>
    /// <param name="kind">The declared artifact kind: 'lib-package' or 'tool-package'.</param>
    /// <param name="outputRoot">The package stage's output root (release/packages); the kind and project name partition it.</param>
    /// <param name="writeLine">Optional stdout line sink; the command routes these to stage notes.</param>
    /// <param name="writeErrorLine">Optional stderr line sink; the command routes these to warnings.</param>
    /// <param name="writeDiagnosisLine">
    /// Optional diagnosis sink the runner surfaces after a verified execution; the command
    /// routes it to the cause line, which prints under <c>--verbose</c> only.
    /// </param>
    /// <param name="runMode">The runner's decision for this invocation: execute the pack, or print the plan.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is not a package-stage kind; the message names it.</exception>
    /// <exception cref="PackageStageException">The pack invocation exited nonzero.</exception>
    public async Task RunAsync(
        FileInfo projectFile,
        string kind,
        DirectoryInfo outputRoot,
        Action<string>? writeLine,
        Action<string>? writeErrorLine,
        Action<string>? writeDiagnosisLine,
        StageRunMode runMode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectFile);
        ArgumentNullException.ThrowIfNull(outputRoot);

        // The declared kind alone picks the output partition; the project file is never
        // inspected to decide what to produce.
        string kindFolder = kind switch
        {
            ArtifactKinds.LibPackage => "lib",
            ArtifactKinds.ToolPackage => "tool",
            _ => throw new ArgumentException(
                $"package: unknown artifact kind '{kind}'; the package stage produces '{ArtifactKinds.LibPackage}' and '{ArtifactKinds.ToolPackage}'.",
                nameof(kind)),
        };

        string projectName = Path.GetFileNameWithoutExtension(projectFile.Name);
        DirectoryInfo outputDirectory = new(Path.Combine(outputRoot.FullName, kindFolder, projectName));

        List<string> argumentList =
        [
            "pack",
            projectFile.FullName,
            "-c",
            "Release",
            "-o",
            outputDirectory.FullName,
        ];

        // One line both printed modes show; the runner spawns the pack only in a real run.
        PlannedCommand command = new()
        {
            CommandLine =
                $"package: dotnet {string.Join(' ', argumentList)} (kind '{kind}' for target '{projectName}').",
            TargetFilePath = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet",
            ArgumentList = argumentList,
            WorkingDirectory = projectFile.Directory?.FullName ?? Environment.CurrentDirectory,
            ArtifactPaths = [outputDirectory.FullName],
            Diagnosis = () =>
                $"package: this pack produces the '{kind}' artifact for '{projectName}'; a nonzero exit fails the stage naming the target, kind, and exit code.",
        };

        // One runner per pack child, each carrying the packaging Stage's resolved bound, so
        // every Target's child is bounded on its own rather than against a Stage-wide clock.
        PlannedCommandRunner packRunner = new(_processInvoker)
        {
            ExitConfiguration = _exitConfiguration,
        };

        BufferedProcessResult? result;
        try
        {
            result = await packRunner.RunAsync(
                command, runMode, writeLine, cancellationToken, writeDiagnosisLine).ConfigureAwait(true);
        }
        catch (CliInvokeTimeoutException)
        {
            // A timer firing is the packaging Stage's bound, not a user cancellation: name the
            // Stage, the child, and the bound, then fail through the nonzero-exit exception.
            throw new PackageStageException(
                $"package: Stage timeout: the 'dotnet pack' child for target '{projectName}' with kind '{kind}' timed out at the packaging Stage's {StageTimeoutResolver.FormatBound(_exitConfiguration)} bound.");
        }
        catch (OperationCanceledException)
        {
            // A caller-requested cancellation is not a Stage timeout and keeps its path.
            throw;
        }

        if (result is null)
        {
            // Dry run: the plan printed, nothing executed.
            return;
        }

        ReportPackResult(result, projectName, kind, writeLine, writeErrorLine);
    }

    /// <summary>
    /// Replays one executed pack's captured output through the sinks and fails the stage on a
    /// nonzero exit, naming the target, the kind, and the exit code.
    /// </summary>
    /// <param name="result">The executed pack's process result.</param>
    /// <param name="projectName">The packed project's name, for the wording.</param>
    /// <param name="kind">The declared artifact kind, for the wording.</param>
    /// <param name="writeLine">Optional stdout line sink; the command routes these to stage notes.</param>
    /// <param name="writeErrorLine">Optional stderr line sink; the command routes these to warnings.</param>
    /// <exception cref="PackageStageException">The pack invocation exited nonzero.</exception>
    private static void ReportPackResult(
        BufferedProcessResult result,
        string projectName,
        string kind,
        Action<string>? writeLine,
        Action<string>? writeErrorLine)
    {
        if (result.WasTruncated)
        {
            writeErrorLine?.Invoke(
                $"package: pack output for target '{projectName}' with kind '{kind}' was truncated; some lines did not reach the console.");
        }

        ReplayLines(result.StandardOutput, writeLine);
        ReplayLines(result.StandardError, writeErrorLine);

        if (result.ExitCode != 0)
        {
            throw new PackageStageException(
                $"package: dotnet pack failed for target '{projectName}' with kind '{kind}' (exit code {result.ExitCode}).");
        }
    }

    /// <summary>
    /// Replays captured process output to the sink one line at a time, dropping only empty
    /// lines. No content-based filtering, mirroring the build stage's replay.
    /// </summary>
    /// <param name="text">The captured stdout or stderr text.</param>
    /// <param name="sink">The line sink; null swallows the lines.</param>
    private static void ReplayLines(string? text, Action<string>? sink)
    {
        if (sink is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        using StringReader reader = new(text);
        string? line;

        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length > 0)
            {
                sink(line);
            }
        }
    }
}