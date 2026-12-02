using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;
using ReleaseGen.Cli.Helpers;
using ReleaseGenLib.Abstractions;

namespace ReleaseGen.Tests;

using System.CommandLine;

/// <summary>
/// The two Timeout override forms as argv rather than through the resolver: a stage command's
/// single <c>--timeout &lt;seconds&gt;</c> applies to the Stage that command runs and beats the
/// Manifest's key, the chained run forwards one repeatable
/// <c>--timeout &lt;stage&gt;=&lt;seconds&gt;</c> per named Stage, and a malformed value is
/// refused before any stage starts. Every bound is read from the plan's <c>timeout:</c> line,
/// which the shared runner prints in both modes, so each assertion lands on what a user
/// actually sees rather than on a parsed value.
/// </summary>
[ReleaseGenDi]
public class TimeoutOverrideTests
{
    private const string TestManifest =
        """{ "targets": [], "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 30 } }""";

    private const string BuildManifest =
        """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "build": { "runtimeIdentifiers": ["linux-x64"], "timeout": 45 } }""";

    private const string ArchiveManifest =
        """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["executables"], "archiveFormats": ["tar.xz"] } ], "build": { "runtimeIdentifiers": ["linux-x64"], "timeout": 45 } }""";

    private const string PackagingManifest =
        """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "packaging": { "timeout": 20 } }""";

    private const string PublishManifest =
        """{ "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ], "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"] }, "publish": { "sources": [], "timeout": 15 } }""";

    private const string ChainManifest =
        """
        {
          "targets": [ { "project": "src/Lib/Lib.csproj", "kinds": ["lib-package"] } ],
          "build": { "timeout": 45, "runtimeIdentifiers": ["linux-x64"] },
          "test": { "projects": ["src/Lib.Tests/Lib.Tests.csproj"], "timeout": 30 },
          "packaging": { "timeout": 20 },
          "publish": { "sources": [], "timeout": 15 }
        }
        """;

    private readonly RecordingProcessInvoker _invoker;
    private readonly IManifestLoader _manifestLoader;
    private readonly IBuildStageRunner _buildStageRunner;

    public TimeoutOverrideTests(ServiceProvider services, RecordingProcessInvoker invoker)
    {
        _invoker = invoker;
        _manifestLoader = services.GetRequiredService<IManifestLoader>();
        _buildStageRunner = services.GetRequiredService<IBuildStageRunner>();
    }

    [Test]
    public async Task A_negative_stage_override_is_refused_with_a_one_line_error()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(TestManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, _invoker),
                    "test",
                    "--dry-run",
                    "--timeout",
                    "-5");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            // One line, before any stage work starts: no manifest load, no plan.
            await Assert.That(console).Contains("provide whole seconds (0 means no bound)");
            await Assert.That(console).DoesNotContain("timeout: 30s");
        });
    }

    [Test]
    public async Task An_override_above_the_manifest_cap_is_refused_before_any_stage_starts()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(TestManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, _invoker),
                    "test",
                    "--dry-run",
                    "--timeout",
                    "43201");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("A Stage timeout cannot exceed 43200 seconds");
            await Assert.That(console).DoesNotContain("timeout: 30s");
        });
    }

    [Test]
    public async Task A_stage_commands_timeout_beats_the_manifest_key_for_its_own_stage()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(TestManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, _invoker),
                    "test",
                    "--dry-run",
                    "--timeout",
                    "45");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            await Assert.That(console).Contains("timeout: 45s");
            await Assert.That(console).DoesNotContain("timeout: 30s");
        });
    }

    [Test]
    public async Task An_explicit_zero_override_prints_no_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(TestManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new TestCommand(_manifestLoader, _invoker),
                    "test",
                    "--dry-run",
                    "--timeout",
                    "0");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // 0 is the explicit no-bound spelling, not an absence: the plan states "none"
            // rather than falling back to the Manifest's 30-second key.
            await Assert.That(console).Contains("timeout: none");
            await Assert.That(console).DoesNotContain("timeout: 30s");
        });
    }

    [Test]
    public async Task The_build_stages_timeout_override_reaches_the_plan()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(BuildManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner),
                    "build",
                    "--dry-run",
                    "--timeout",
                    "99");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            await Assert.That(console).Contains("timeout: 99s");
            await Assert.That(console).DoesNotContain("timeout: 45s");
        });
    }

    [Test]
    public async Task The_archive_timeout_override_reaches_the_archive_plan()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(ArchiveManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner),
                    "build",
                    "--dry-run",
                    "--archive-timeout",
                    "900");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // Publish children keep the build Stage's bound; the archive line carries the
            // separate override.
            await Assert.That(console).Contains("timeout: 45s");
            await Assert.That(console).Contains("timeout: 900s");
        });
    }

    [Test]
    public async Task An_archive_timeout_override_outside_the_range_is_refused()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(ArchiveManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner),
                    "build",
                    "--dry-run",
                    "--archive-timeout",
                    "3601");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("outside the allowed 1 through 3600 whole seconds");
            await Assert.That(console).DoesNotContain("timeout:");
        });
    }

    [Test]
    public async Task The_chained_run_forwards_the_archive_timeout_to_the_build_stage()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(ArchiveManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new RunCommand(_manifestLoader, _invoker, _buildStageRunner),
                    "run",
                    "--dry-run",
                    "--archive-timeout",
                    "900");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            await Assert.That(console).Contains("timeout: 900s");
        });
    }

    [Test]
    public async Task The_packaging_stages_timeout_override_reaches_the_plan()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(PackagingManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new PackageCommand(_manifestLoader, _invoker),
                    "package",
                    "--dry-run",
                    "--timeout",
                    "7");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            await Assert.That(console).Contains("timeout: 7s");
            await Assert.That(console).DoesNotContain("timeout: 20s");
        });
    }

    [Test]
    public async Task The_publish_stages_timeout_override_reaches_the_plan()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(PublishManifest);

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            StageContext.Reset();

            try
            {
                string console = await ConsoleCapture.CaptureAsync(async () =>
                {
                    int exitCode = await CliHarness.InvokeAsync(
                        new PublishCommand(_manifestLoader, _invoker),
                        "publish",
                        "--dry-run",
                        "--timeout",
                        "9");

                    await Assert.That(exitCode).IsEqualTo(0);
                });

                await Assert.That(console).Contains("timeout: 9s");
                await Assert.That(console).DoesNotContain("timeout: 15s");
            }
            finally
            {
                StageContext.Reset();
            }
        });
    }

    [Test]
    public async Task The_chained_run_forwards_one_override_per_named_stage()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(ChainManifest);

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
                        "--dry-run",
                        "--timeout",
                        "build=99",
                        "--timeout",
                        "packaging=0");

                    await Assert.That(exitCode).IsEqualTo(0);
                });

                // The two overridden Stages print their new bounds, the two the chain was not
                // given still print their Manifest keys: one flag per Stage, none leaking.
                await Assert.That(console).Contains("timeout: 99s");
                await Assert.That(console).Contains("timeout: none");
                await Assert.That(console).Contains("timeout: 30s");
                await Assert.That(console).Contains("timeout: 15s");
                await Assert.That(console).DoesNotContain("timeout: 45s");
                await Assert.That(console).DoesNotContain("timeout: 20s");
            }
            finally
            {
                StageContext.Reset();
            }
        });
    }

    [Test]
    public async Task An_unknown_stage_token_is_refused_before_any_stage_starts()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(ChainManifest);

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
                        "--dry-run",
                        "--timeout",
                        "nowhere=30");

                    await Assert.That(exitCode).IsEqualTo(1);
                });

                // One line naming the token and the known set, and no plan at all: the chain
                // refuses before its first stage rather than dropping the value.
                await Assert.That(console).Contains("unknown stage 'nowhere'");
                await Assert.That(console).Contains("known stages: build, test, package, publish");
                await Assert.That(console).DoesNotContain("timeout:");
            }
            finally
            {
                StageContext.Reset();
            }
        });
    }

    [Test]
    public async Task An_override_above_the_cap_is_refused_by_the_chain_before_any_stage_starts()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(ChainManifest);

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
                        "--dry-run",
                        "--timeout",
                        "build=43201");

                    await Assert.That(exitCode).IsEqualTo(1);
                });

                // One line naming the cap, and no plan at all: the chain refuses before its
                // first stage rather than forwarding a value a stage would reject later.
                await Assert.That(console).Contains("43200");
                await Assert.That(console).DoesNotContain("timeout:");
            }
            finally
            {
                StageContext.Reset();
            }
        });
    }

    [Test]
    public async Task A_value_that_is_not_whole_seconds_is_refused_before_any_stage_starts()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(ChainManifest);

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
                        "--dry-run",
                        "--timeout",
                        "build=abc");

                    await Assert.That(exitCode).IsEqualTo(1);
                });

                await Assert.That(console).Contains("provide whole seconds");
                await Assert.That(console).DoesNotContain("timeout:");
            }
            finally
            {
                StageContext.Reset();
            }
        });
    }
}
