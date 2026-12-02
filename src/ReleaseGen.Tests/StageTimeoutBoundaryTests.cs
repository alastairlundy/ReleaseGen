using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;
using ReleaseGen.Cli.Exceptions;
using ReleaseGen.Cli.Helpers;

namespace ReleaseGen.Tests;

using CliInvoke.Core.Exceptions;
using ReleaseGenLib;
using ReleaseGenLib.Abstractions;
using ReleaseGenLib.Exceptions;
using ReleaseGenLib.Models;

/// <summary>
/// The Stage boundary contract with deterministic timing: a recording invoker throws the
/// timeout exception CliInvoke uses (which derives from <see cref="OperationCanceledException"/>),
/// so these tests prove the timeout catch runs before the cancellation catch, names the Stage,
/// the child, and the bound, and still exits through the Stage's existing failure path. The
/// shared planned-record runner is also asserted to print the resolved timeout line in both
/// modes, including the chained run's per-Stage plan.
/// </summary>
[ReleaseGenDi]
public class StageTimeoutBoundaryTests
{
    private const string CancellationMarker = "cancellation-path-marker";

    private readonly IManifestLoader _manifestLoader;
    private readonly IBuildStageRunner _buildStageRunner;
    private readonly RecordingProcessInvoker _invoker;

    public StageTimeoutBoundaryTests(
        ServiceProvider services,
        RecordingProcessInvoker invoker)
    {
        _manifestLoader = services.GetRequiredService<IManifestLoader>();
        _buildStageRunner = services.GetRequiredService<IBuildStageRunner>();
        _invoker = invoker;
    }

    [Test]
    public async Task A_timed_out_test_child_is_reported_before_the_cancellation_path()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 30 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            _invoker.TimeoutFactory = configuration =>
                configuration.ArgumentList.Contains("test")
                    ? new CliInvokeTimeoutException(CancellationMarker, 1, null!, TimeSpan.FromSeconds(30))
                    : null;

            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, _invoker), "test");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            // The distinctive raw message would have been printed by the cancellation catch had
            // the timeout catch not come first. The Stage's own timeout line carries all three
            // details, and the stage still fails through its normal nonzero-exit path.
            await Assert.That(console).Contains("test: Stage timeout:");
            await Assert.That(console).Contains("test Stage's 30s bound");
            await Assert.That(console).Contains("dotnet test");
            await Assert.That(console).DoesNotContain(CancellationMarker);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(1);
        });
    }

    [Test]
    public async Task A_timed_out_build_child_fails_through_the_build_stage_exception()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "build": { "timeout": 45, "runtimeIdentifiers": ["linux-x64"] }, "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ] }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            _invoker.TimeoutFactory = configuration =>
                configuration.ArgumentList.Contains("publish")
                    ? new CliInvokeTimeoutException(CancellationMarker, 1, null!, TimeSpan.FromSeconds(45))
                    : null;

            BuildStageRequest request = new()
            {
                Manifest = _manifestLoader.LoadFromFile(
                    _manifestLoader.FindManifestFile(new DirectoryInfo(workspace.Root))),
                ManifestDirectory = new DirectoryInfo(workspace.Root),
                Preset = "none",
                ManifestTimeoutSeconds = 45,
                OutputRoot = new DirectoryInfo(Path.Combine(workspace.Root, "release")),
                RunMode = StageRunMode.Execute,
            };

            BuildStageException failure = (await Assert.ThrowsAsync<BuildStageException>(
                () => _buildStageRunner.RunAsync(request, CancellationToken.None)))!;

            await Assert.That(failure.Message).Contains("build Stage's 45s bound");
            await Assert.That(failure.Message).Contains("dotnet publish");
            await Assert.That(failure.Message).Contains("timed out");
            await Assert.That(failure.Message).DoesNotContain(CancellationMarker);
        });
    }

    [Test]
    public async Task A_timed_out_pack_child_fails_through_the_packaging_stage_exception()
    {
        _invoker.TimeoutFactory = configuration =>
            configuration.ArgumentList.Contains("pack")
                ? new CliInvokeTimeoutException(CancellationMarker, 1, null!, TimeSpan.FromSeconds(20))
                : null;

        PackageKindRunner runner = new(
            _invoker,
            StageTimeoutResolver.Resolve(StageTimeoutResolver.StageKind.Packaging, 20, null));

        PackageStageException failure = (await Assert.ThrowsAsync<PackageStageException>(() =>
            runner.RunAsync(
                new FileInfo(Path.Combine(Path.GetTempPath(), "Lib.csproj")),
                ArtifactKinds.LibPackage,
                new DirectoryInfo(Path.Combine(Path.GetTempPath(), "release", "packages")),
                null,
                null,
                null,
                StageRunMode.Execute,
                CancellationToken.None)))!;

        await Assert.That(failure.Message).Contains("packaging Stage's 20s bound");
        await Assert.That(failure.Message).Contains("dotnet pack");
        await Assert.That(failure.Message).Contains("timed out");
        await Assert.That(failure.Message).DoesNotContain(CancellationMarker);
    }

    [Test]
    public async Task The_shared_runner_prints_the_resolved_timeout_line_in_both_modes()
    {
        foreach (StageRunMode mode in Enum.GetValues<StageRunMode>())
        {
            foreach (StageTimeoutResolver.StageKind stage in Enum.GetValues<StageTimeoutResolver.StageKind>())
            {
                int seconds = StageTimeoutResolver.DefaultTimeoutSeconds(stage);
                PlannedCommandRunner runner = new(_invoker)
                {
                    ExitConfiguration = StageTimeoutResolver.Resolve(stage, seconds, null),
                };
                List<string> lines = [];

                await runner.RunAsync(
                    new PlannedCommand { CommandLine = $"{stage}: dotnet" },
                    mode,
                    lines.Add,
                    CancellationToken.None);

                await Assert.That(lines).Contains($"timeout: {seconds}s");
                await Assert.That(lines.Count(static line => line.StartsWith("timeout:", StringComparison.Ordinal)))
                    .IsEqualTo(1);
            }
        }
    }

    [Test]
    public async Task A_chained_dry_run_prints_one_resolved_timeout_line_per_stage()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """
            {
              "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ],
              "build": { "timeout": 45, "runtimeIdentifiers": ["linux-x64"] },
              "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 30 },
              "packaging": { "timeout": 20 },
              "publish": { "sources": [], "timeout": 15 }
            }
            """);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            StageContext.Reset();

            try
            {
                string console = await ConsoleCapture.CaptureAsync(async () =>
                {
                    int exitCode = await CliHarness.InvokeAsync(
                        new RunCommand(_manifestLoader, _invoker, _buildStageRunner),
                        "run",
                        "--dry-run");

                    await Assert.That(exitCode).IsEqualTo(0);
                });

                await Assert.That(console).Contains("timeout: 45s");
                await Assert.That(console).Contains("timeout: 30s");
                await Assert.That(console).Contains("timeout: 20s");
                await Assert.That(console).Contains("timeout: 15s");
            }
            finally
            {
                StageContext.Reset();
            }
        });
    }

    [Test]
    public async Task A_real_test_stage_run_prints_the_resolved_timeout_line()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 45 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, _invoker), "test");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            await Assert.That(console).Contains("timeout: 45s");
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(1);
        });
    }

    [Test]
    public async Task A_dry_run_prints_none_when_the_manifest_declares_no_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 0 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, _invoker), "test", "--dry-run");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            await Assert.That(console).Contains("timeout: none");
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(0);
        });
    }
}
