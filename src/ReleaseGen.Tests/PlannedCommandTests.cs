using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;

namespace ReleaseGen.Tests;

using CliInvoke.Core;
using ReleaseGenLib;
using ReleaseGenLib.Abstractions;
using ReleaseGenLib.Models;

/// <summary>
/// The shared planned-command record and the runner's execute-versus-print decision: one plan
/// serves both modes so the printed lines cannot diverge, the dry-run report never runs the
/// record's work or its runtime guards, and diagnosis text is suppressed until an execution has
/// verified something. The runner-level tests need no injected stage service beyond the
/// recording invoker; the build-stage tests drive the real build through the test's own DI
/// container, serialized by the TestWorkspace command-level lock.
/// </summary>
[ReleaseGenDi]
public class PlannedCommandTests
{
    private readonly RecordingProcessInvoker _invoker;
    private readonly IManifestLoader _manifestLoader;
    private readonly IBuildStageRunner _buildStageRunner;

    /// <summary>
    /// The shared planned-command record and the runner's execute-versus-print decision: one plan
    /// serves both modes so the printed lines cannot diverge, the dry-run report never runs the
    /// record's work or its runtime guards, and diagnosis text is suppressed until an execution
    /// has verified something.
    /// </summary>
    public PlannedCommandTests(ServiceProvider services, RecordingProcessInvoker invoker)
    {
        _invoker = invoker;
        _manifestLoader = services.GetRequiredService<IManifestLoader>();
        _buildStageRunner = services.GetRequiredService<IBuildStageRunner>();
    }

    [Test]
    public async Task The_dry_run_prints_a_planned_command_without_executing_it()
    {
        PlannedCommandRunner runner = CreateRunner();
        PlannedCommand command = ProcessCommand();
        List<string> printed = [];

        BufferedProcessResult? result = await runner.RunAsync(
            command, StageRunMode.DryRun, printed.Add, CancellationToken.None);

        // The plan printed - command line and artifact paths - and nothing ran, so there is
        // no process result to interpret. The Stage's resolved bound prints alongside them.
        await Assert.That(result).IsNull();
        await Assert.That(_invoker.Invocations.Count).IsEqualTo(0);
        await Assert.That(printed).Contains(command.CommandLine);
        await Assert.That(printed).Contains($"  artifact: release/App-win-x64");
        await Assert.That(printed).Contains("timeout: 600s");
    }

    [Test]
    public async Task A_stage_resolved_to_no_bound_prints_timeout_none()
    {
        PlannedCommandRunner runner = new(_invoker)
        {
            ExitConfiguration = new(ProcessTimeoutPolicy.None),
        };
        List<string> printed = [];

        await runner.RunAsync(ProcessCommand(), StageRunMode.DryRun, printed.Add, CancellationToken.None);

        // An explicitly unbounded Stage states that rather than printing a bound, so the
        // plan never implies a timeout the Stage will not enforce.
        await Assert.That(printed).Contains("timeout: none");
    }

    [Test]
    public async Task The_dry_run_print_and_the_real_run_share_one_plan()
    {
        PlannedCommandRunner runner = CreateRunner();
        PlannedCommand command = ProcessCommand();
        List<string> dryRunPrint = [];
        List<string> realRunPrint = [];

        BufferedProcessResult? dryRunResult = await runner.RunAsync(
            command, StageRunMode.DryRun, dryRunPrint.Add, CancellationToken.None);
        BufferedProcessResult? realRunResult = await runner.RunAsync(
            command, StageRunMode.Execute, realRunPrint.Add, CancellationToken.None);

        // One record, one command line, both modes: the plan cannot diverge across flags -
        // command line and artifact paths print identically in each.
        await Assert.That(dryRunResult).IsNull();
        await Assert.That(realRunResult).IsNotNull();
        await Assert.That(dryRunPrint).IsEquivalentTo(realRunPrint);
        await Assert.That(dryRunPrint[0]).IsEqualTo(command.CommandLine);
        await Assert.That(dryRunPrint).Contains($"  artifact: release/App-win-x64");
        await Assert.That(_invoker.Invocations.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_guarded_side_effect_prints_as_conditional_without_running_its_guard()
    {
        PlannedCommandRunner runner = CreateRunner();
        bool guardRan = false;
        PlannedCommand archive = new()
        {
            CommandLine = "build: archiving 'release/win-x64/Alpha' to 'release/Alpha-win-x64.zip' (zip).",
            ExecuteAsync = _ =>
            {
                // Stands in for the archiver's source-folder check: only a real run may reach it.
                guardRan = true;
                return Task.CompletedTask;
            },
            ArtifactPaths = ["release/Alpha-win-x64.zip"],
            Condition = "output folder 'release/win-x64/Alpha' exists",
        };
        List<string> printed = [];

        BufferedProcessResult? result = await runner.RunAsync(
            archive, StageRunMode.DryRun, printed.Add, CancellationToken.None);

        // The report describes the guard as conditional instead of running it, and the work
        // itself never starts.
        await Assert.That(result).IsNull();
        await Assert.That(guardRan).IsFalse();
        await Assert.That(printed).Contains(
            $"{archive.CommandLine} (conditional: {archive.Condition})");

        // A real run executes the work - the guard lives inside it, not in the runner.
        await runner.RunAsync(archive, StageRunMode.Execute, null, CancellationToken.None);
        await Assert.That(guardRan).IsTrue();
    }

    [Test]
    public async Task Diagnosis_is_suppressed_when_unverified_and_reported_after_execution()
    {
        PlannedCommandRunner runner = CreateRunner();
        int diagnosisCalls = 0;
        List<string> diagnoses = [];
        PlannedCommand command = ProcessCommand(() =>
        {
            diagnosisCalls++;
            return "exit code 1 usually means the project path does not exist.";
        });

        await runner.RunAsync(
            command, StageRunMode.DryRun, null, CancellationToken.None, diagnoses.Add);

        // Unverified: the dry run never invokes the callback, so no diagnosis text can appear.
        await Assert.That(diagnosisCalls).IsEqualTo(0);
        await Assert.That(diagnoses.Count).IsEqualTo(0);

        await runner.RunAsync(
            command, StageRunMode.Execute, null, CancellationToken.None, diagnoses.Add);

        await Assert.That(diagnosisCalls).IsEqualTo(1);
        await Assert.That(diagnoses).Contains("exit code 1 usually means the project path does not exist.");
    }

    [Test]
    public async Task A_dry_run_build_prints_the_plan_without_publishing_or_writing()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // Nothing ran and nothing was written - including the stale-output cleanup, so a
            // pre-existing archive would survive untouched.
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(0);
            await Assert.That(Directory.Exists(Path.Combine(workspace.Root, "release"))).IsFalse();

            // The plan still describes the full run: the publish command line and the guarded
            // archive side effect reported as conditional.
            await Assert.That(console).Contains("build: dotnet publish");
            await Assert.That(console).Contains("conditional: output folder");
            await Assert.That(console).Contains("the dry run wrote nothing");
        });
    }

    [Test]
    public async Task The_build_dry_run_prints_the_command_line_the_real_run_executes()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            // The dry run runs through the request surface with the test's own line sink, so
            // no console wrapping stands between the plan and the assertion.
            List<string> plannedLines = [];
            await _buildStageRunner.RunAsync(
                new BuildStageRequest
                {
                    Manifest = _manifestLoader.LoadFromDirectory(new DirectoryInfo(workspace.Root)),
                    ManifestDirectory = new DirectoryInfo(workspace.Root),
                    Preset = BuildPreset.None,
                    OutputRoot = new DirectoryInfo(Path.Combine(workspace.Root, "release")),
                    WriteLine = plannedLines.Add,
                    RunMode = StageRunMode.DryRun,
                },
                CancellationToken.None);

            int exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(1);

            // The dry-run plan carries exactly the argument list the real run executed, so
            // both modes read one plan.
            string executed =
                $"build: dotnet {string.Join(' ', _invoker.Invocations[0].ArgumentList)}";
            await Assert.That(plannedLines).Contains(executed);
        });
    }

    [Test]
    public async Task A_dry_run_plans_the_mapped_formats_for_each_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": "zip", "linux-x64": "tar.gz" } } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] }, "publish": { "sources": [] } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // Each rid plans its own mapped format beside its own archive name. No format the
            // map did not declare appears in the plan. Spectre wraps long lines, and a wrap can
            // land inside the extension. The archive assertions therefore run on a
            // whitespace-free copy.
            string compact = string.Concat(console.Where(static c => !char.IsWhiteSpace(c)));
            await Assert.That(compact).Contains("Alpha-win-x64.zip'(zip)");
            await Assert.That(compact).Contains("Alpha-linux-x64.tar.gz'(tar.gz)");
            await Assert.That(compact).DoesNotContain("Alpha-win-x64.tar.gz");
            await Assert.That(compact).DoesNotContain("Alpha-linux-x64.zip");
            await Assert.That(Directory.Exists(Path.Combine(workspace.Root, "release"))).IsFalse();

            // The --rids subset still narrows the planned rids to the requested one.
            string subsetConsole = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run",
                    "--rids", "win-x64");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            string compactSubset = string.Concat(subsetConsole.Where(static c => !char.IsWhiteSpace(c)));
            await Assert.That(compactSubset).Contains("Alpha-win-x64.zip'(zip)");
            await Assert.That(compactSubset).DoesNotContain("Alpha-linux-x64");
        });
    }

    [Test]
    public async Task The_debug_dry_run_plan_matches_both_publishes_the_real_run_executes()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip" } ], "build": { "runtimeIdentifiers": ["win-x64"], "debug": true }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            List<string> plannedLines = [];
            await _buildStageRunner.RunAsync(
                new BuildStageRequest
                {
                    Manifest = _manifestLoader.LoadFromDirectory(new DirectoryInfo(workspace.Root)),
                    ManifestDirectory = new DirectoryInfo(workspace.Root),
                    Preset = BuildPreset.None,
                    OutputRoot = new DirectoryInfo(Path.Combine(workspace.Root, "release")),
                    WriteLine = plannedLines.Add,
                    RunMode = StageRunMode.DryRun,
                },
                CancellationToken.None);

            int exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(2);

            // The dry run described each executed publish, Release first and Debug second,
            // with the exact same command line.
            for (int i = 0; i < _invoker.Invocations.Count; i++)
            {
                string executed =
                    $"build: dotnet {string.Join(' ', _invoker.Invocations[i].ArgumentList)}";
                await Assert.That(plannedLines).Contains(executed);
            }

            await Assert.That(plannedLines.Count(static line =>
                    line.StartsWith("build: dotnet publish", StringComparison.Ordinal)))
                .IsEqualTo(2);
            await Assert.That(plannedLines.Any(static line =>
                    line.Contains("-c Debug", StringComparison.Ordinal)))
                .IsTrue();
        });
    }

    /// <summary>
    /// One runner under the build Stage's resolved bound - what the resolver hands out when
    /// neither the Manifest nor the command line names a timeout - so the runner-level tests
    /// exercise the configuration a stage would actually supply.
    /// </summary>
    private PlannedCommandRunner CreateRunner() =>
        new(_invoker)
        {
            ExitConfiguration = StageTimeoutResolver.Resolve(
                StageTimeoutResolver.StageKind.Build,
                manifestTimeoutSeconds: null,
                overrideTimeoutSeconds: null),
        };

    /// <summary>
    /// One fake external command: a spawn-shaped record whose process the recording invoker
    /// catches, so both modes can be asserted without a real toolchain.
    /// </summary>
    /// <param name="diagnosis">An optional diagnosis callback the record carries.</param>
    private static PlannedCommand ProcessCommand(Func<string>? diagnosis = null) =>
        new()
        {
            CommandLine = "stage: dotnet publish src/App/App.csproj -c Release",
            TargetFilePath = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet",
            ArgumentList = ["publish", "src/App/App.csproj", "-c", "Release"],
            WorkingDirectory = Path.GetTempPath(),
            ArtifactPaths = ["release/App-win-x64"],
            Diagnosis = diagnosis,
        };
}
