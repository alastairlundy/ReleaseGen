using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;

namespace ReleaseGen.Tests;

using CliInvoke.Core;
using CliInvoke.Core.Exceptions;
using ReleaseGen.Cli.Helpers;
using ReleaseGenLib;
using ReleaseGenLib.Abstractions;
using ReleaseGenLib.Exceptions;
using ReleaseGenLib.Models;

/// <summary>
/// A fired Stage bound must read as a timeout at every Stage boundary: the error names the
/// Stage, the child process, and the bound, and the Stage still exits through its existing
/// nonzero-exit path. A user cancellation keeps its own path and never reads as a timeout.
/// </summary>
[ReleaseGenDi]
public class StageTimeoutReportingTests
{
    private readonly IManifestLoader _manifestLoader;
    private readonly IBuildArchiver _buildArchiver;

    public StageTimeoutReportingTests(ServiceProvider services)
    {
        _manifestLoader = services.GetRequiredService<IManifestLoader>();
        _buildArchiver = services.GetRequiredService<IBuildArchiver>();
    }

    [Test]
    public async Task A_timed_out_test_child_reports_the_stage_child_and_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 30 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            TimeoutInvoker invoker = new(configuration =>
                configuration.ArgumentList.Contains("test")
                    ? new CliInvokeTimeoutException("child timed out", 1, null!, TimeSpan.FromSeconds(30))
                    : null);

            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, invoker), "test");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("timed out");
            await Assert.That(console).Contains("test Stage's 30s bound");
            await Assert.That(console).Contains("dotnet test");
            await Assert.That(console).DoesNotContain("cancel");
        });
    }

    [Test]
    public async Task A_user_cancelled_test_child_does_not_read_as_a_timeout()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 30 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            TimeoutInvoker invoker = new(configuration =>
                configuration.ArgumentList.Contains("test")
                    ? new CliInvokeCanceledException("the user cancelled the test child", 1, null!, TimeSpan.FromSeconds(1))
                    : null);

            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, invoker), "test");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("cancel");
            await Assert.That(console).DoesNotContain("timed out");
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
            TimeoutInvoker invoker = new(configuration =>
                configuration.ArgumentList.Contains("publish")
                    ? new CliInvokeTimeoutException("child timed out", 1, null!, TimeSpan.FromSeconds(45))
                    : null);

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

            BuildStageRunner runner = new(_manifestLoader, invoker, _buildArchiver);
            BuildStageException failure = (await Assert.ThrowsAsync<BuildStageException>(
                () => runner.RunAsync(request, CancellationToken.None)))!;

            string message = failure.Message;
            await Assert.That(message).Contains("build Stage's 45s bound");
            await Assert.That(message).Contains("dotnet publish");
            await Assert.That(message).Contains("timed out");
            await Assert.That(message).DoesNotContain("cancel");
        });
    }

    [Test]
    public async Task A_timed_out_pack_child_reports_the_packaging_stage_child_and_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "packaging": { "timeout": 20 } }""");
        workspace.CreateDirectory("src", "Lib");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            TimeoutInvoker invoker = new(configuration =>
                configuration.ArgumentList.Contains("pack")
                    ? new CliInvokeTimeoutException("child timed out", 1, null!, TimeSpan.FromSeconds(20))
                    : null);

            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new PackageCommand(_manifestLoader, invoker), "package");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("timed out");
            await Assert.That(console).Contains("packaging Stage's 20s bound");
            await Assert.That(console).Contains("dotnet pack");
            await Assert.That(console).DoesNotContain("cancel");
        });
    }

    [Test]
    public async Task A_timed_out_push_child_reports_the_publish_stage_child_and_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "publish": { "sources": ["local"], "timeout": 15 } }""");
        workspace.WriteFile(
            Path.Combine("release", "packages", "lib", "Lib", "Lib.1.0.0.nupkg"), "package");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            StageContext.Reset();
            StageContext.TestGate = TestGateResult.FromStage(exitCode: 0, hasTestSection: false);

            try
            {
                TimeoutInvoker invoker = new(configuration =>
                    configuration.ArgumentList.Contains("push")
                        ? new CliInvokeTimeoutException("child timed out", 1, null!, TimeSpan.FromSeconds(15))
                        : null);

                string console = await ConsoleCapture.CaptureAsync(async () =>
                {
                    int exitCode = await CliHarness.InvokeAsync(
                        new PublishCommand(_manifestLoader, invoker), "publish", "--api-key", "test-key");

                    await Assert.That(exitCode).IsEqualTo(1);
                });

                await Assert.That(console).Contains("timed out");
                await Assert.That(console).Contains("publish Stage's 15s bound");
                await Assert.That(console).Contains("dotnet nuget push");
                await Assert.That(console).DoesNotContain("cancel");
            }
            finally
            {
                StageContext.Reset();
            }
        });
    }

    /// <summary>
    /// An invoker that returns ordinary results except for the invocations the test selects,
    /// which fail with a cancellation-shaped exception. Because the timeout type derives from
    /// <see cref="OperationCanceledException"/>, these tests also prove the catch ordering.
    /// </summary>
    private sealed class TimeoutInvoker(Func<ProcessConfiguration, Exception?> failureFactory) : IProcessInvoker
    {
        public Task<ProcessResult> ExecuteAsync(
            ProcessConfiguration configuration,
            ProcessExitConfiguration? exitConfiguration,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The boundary tests record buffered invocations only.");

        public Task<BufferedProcessResult> ExecuteBufferedAsync(
            ProcessConfiguration configuration,
            ProcessExitConfiguration? exitConfiguration,
            CancellationToken cancellationToken)
        {
            if (failureFactory(configuration) is { } failure)
            {
                throw failure;
            }

            DateTime now = DateTime.UtcNow;
            return Task.FromResult(new BufferedProcessResult(
                configuration.TargetFilePath,
                0,
                Environment.ProcessId,
                string.Empty,
                string.Empty,
                now,
                now,
                canceled: false,
                signal: null,
                wasTruncated: false));
        }
    }
}
