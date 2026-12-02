using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;
using ReleaseGenLib.Abstractions;

namespace ReleaseGen.Tests;

using System.Diagnostics;
using CliInvoke.Core;
using CliInvoke.Core.Exceptions;

/// <summary>
/// The real-timing leg of the Stage timeout suite: an actual operating-system child is spawned
/// through the production CliInvoke invoker and killed when the Stage's configured bound fires.
/// The child executable is substituted by a test-only adapter because the stage commands spawn
/// <c>dotnet</c>, which cannot be made to hang deterministically; the Stage still resolves its
/// own bound and hands the production invoker that exact exit configuration. The assertion
/// allows the bound plus a stated grace period - 3 seconds at or under a 30-second bound - as
/// measurement margin, not as an extension of the child's bound. This test runs with the rest
/// of the suite and goes through <see cref="TestWorkspace.InDirectoryAsync"/> like every other
/// command-level test.
/// </summary>
[ReleaseGenRealInvokerDi]
public class StageTimeoutTimingTests
{
    private const int BoundSeconds = 2;

    private readonly IManifestLoader _manifestLoader;
    private readonly IProcessInvoker _realInvoker;

    public StageTimeoutTimingTests(ServiceProvider services)
    {
        _manifestLoader = services.GetRequiredService<IManifestLoader>();
        _realInvoker = services.GetRequiredService<IProcessInvoker>();
    }

    [Test]
    public async Task A_test_stage_child_is_killed_at_its_configured_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            $$"""
            {
              "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ],
              "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": {{BoundSeconds}} }
            }
            """);
        workspace.WriteFile("src/Lib.Tests/Lib.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            HangingChildInvoker invoker = new(_realInvoker);

            try
            {
                Stopwatch stopwatch = Stopwatch.StartNew();

                string console = await ConsoleCapture.CaptureAsync(async () =>
                {
                    int exitCode = await CliHarness.InvokeAsync(
                        new TestCommand(_manifestLoader, invoker), "test");

                    await Assert.That(exitCode).IsEqualTo(1);
                });

                stopwatch.Stop();

                // The grace period is assertion margin, not a longer child bound.
                double ceiling = BoundSeconds + GraceSeconds(BoundSeconds);

                await Assert.That(invoker.ObservedExitConfiguration).IsNotNull();
                await Assert.That(invoker.ObservedExitConfiguration!.CancellationThrowsException).IsTrue();
                await Assert.That(console).Contains("test: Stage timeout:");
                await Assert.That(console).Contains($"test Stage's {BoundSeconds}s bound");
                await Assert.That(invoker.ObservedTimeout).IsNotNull();
                await Assert.That(invoker.ObservedTimeout!.Elapsed.TotalSeconds).IsGreaterThan(BoundSeconds - 1d);
                await Assert.That(invoker.ObservedTimeout.Elapsed.TotalSeconds).IsLessThan(ceiling);
                await Assert.That(stopwatch.Elapsed.TotalSeconds).IsGreaterThan(BoundSeconds - 1d);
                await Assert.That(stopwatch.Elapsed.TotalSeconds).IsLessThan(ceiling);

                // Independent of the fired exception's elapsed time, the substituted child
                // process must be gone: CliInvoke kills it forcefully at the bound.
                await Assert.That(WaitForChildExit(invoker.ObservedTimeout!.ProcessId, 2000)).IsTrue();
            }
            finally
            {
                // Bounded cleanup: a child that somehow outlived the assertion is killed here.
                if (invoker.ObservedTimeout is { } timeout)
                {
                    StopChildProcess(timeout.ProcessId);
                }
            }
        });
    }

    [Test]
    public async Task The_grace_period_follows_the_bound_rule()
    {
        // The margin is assertion-only: three seconds at or under 30, five above it.
        await Assert.That(GraceSeconds(1)).IsEqualTo(3d);
        await Assert.That(GraceSeconds(30)).IsEqualTo(3d);
        await Assert.That(GraceSeconds(31)).IsEqualTo(5d);
    }

    private static double GraceSeconds(int boundSeconds) => boundSeconds <= 30 ? 3d : 5d;

    private static bool WaitForChildExit(int processId, int milliseconds)
    {
        try
        {
            using Process child = Process.GetProcessById(processId);
            return child.WaitForExit(milliseconds);
        }
        catch (ArgumentException)
        {
            // No live process carries that id, so the child is already gone.
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static void StopChildProcess(int processId)
    {
        try
        {
            using Process child = Process.GetProcessById(processId);
            if (!child.WaitForExit(1000))
            {
                child.Kill(entireProcessTree: true);
            }
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// Delegates to the production CliInvoke invoker but substitutes a long-running OS child
    /// for the <c>dotnet test</c> the stage builds, preserving the Stage's working directory and
    /// resolved exit configuration. The fired timeout exception is recorded so the test can
    /// assert its elapsed time and that the Stage, not a fast child exit, ended the run.
    /// </summary>
    private sealed class HangingChildInvoker(IProcessInvoker realInvoker) : IProcessInvoker
    {
        public CliInvokeTimeoutException? ObservedTimeout { get; private set; }

        public ProcessExitConfiguration? ObservedExitConfiguration { get; private set; }

        public Task<ProcessResult> ExecuteAsync(
            ProcessConfiguration configuration,
            ProcessExitConfiguration? exitConfiguration,
            CancellationToken cancellationToken) =>
            realInvoker.ExecuteAsync(HangingConfiguration(configuration), exitConfiguration, cancellationToken);

        public async Task<BufferedProcessResult> ExecuteBufferedAsync(
            ProcessConfiguration configuration,
            ProcessExitConfiguration? exitConfiguration,
            CancellationToken cancellationToken)
        {
            ObservedExitConfiguration = exitConfiguration;

            try
            {
                return await realInvoker.ExecuteBufferedAsync(
                    HangingConfiguration(configuration), exitConfiguration, cancellationToken);
            }
            catch (CliInvokeTimeoutException ex)
            {
                ObservedTimeout = ex;
                throw;
            }
        }

        private static ProcessConfiguration HangingConfiguration(ProcessConfiguration stageConfiguration)
        {
            return OperatingSystem.IsWindows()
                ? new ProcessConfiguration("ping", ["-n", "60", "127.0.0.1"])
                {
                    WorkingDirectoryPath = stageConfiguration.WorkingDirectoryPath,
                }
                : new ProcessConfiguration("sleep", ["60"])
                {
                    WorkingDirectoryPath = stageConfiguration.WorkingDirectoryPath,
                };
        }
    }
}
