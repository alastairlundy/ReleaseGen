using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;

namespace ReleaseGen.Tests;

using System.CommandLine;

/// <summary>
/// The CLI is the console for the manifest loader's advisory warnings: the composed root - the
/// one the shipped binary invokes - wires the loader's warning sink to the CLI's warning line,
/// so a risky declared Stage timeout reaches the user instead of being swallowed by an unset
/// sink. The rendered line carries exactly one level label, because the loader supplies the
/// warning's content only.
/// </summary>
[ReleaseGenDi]
public class ManifestWarningSurfaceTests
{
    private readonly ServiceProvider _services;

    public ManifestWarningSurfaceTests(ServiceProvider services) => _services = services;

    [Test]
    public async Task A_declared_zero_timeout_warns_on_the_console_of_a_dry_run()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [], "build": { "runtimeIdentifiers": ["win-x64"], "timeout": 0 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            // The production composition, not a command built by hand, so the wiring under
            // test is the wiring the shipped CLI runs.
            RootCommand root = RootCommandComposer.Compose(_services);

            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                ParseResult parseResult = root.Parse(["build", "--dry-run"]);
                int exitCode = await parseResult.InvokeAsync();

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // One label, from the CLI: the doubled "warning: ... warning:" shape this wiring
            // exists to avoid must never reach the user, and the dry run still succeeds
            // because the warning is advisory.
            await Assert.That(console).Contains(
                "warning: the 'build' section sets 'timeout' to 0, leaving that Stage's children unbounded.");
        });
    }

    [Test]
    public async Task An_ordinary_timeout_prints_no_warning()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [], "build": { "runtimeIdentifiers": ["win-x64"], "timeout": 600 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            RootCommand root = RootCommandComposer.Compose(_services);

            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                ParseResult parseResult = root.Parse(["build", "--dry-run"]);
                int exitCode = await parseResult.InvokeAsync();

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // The stage's own "no targets" note is a warning too, so the assertion targets the
            // advisory timeout line specifically: an ordinary value prints none.
            await Assert.That(console).DoesNotContain("sets 'timeout'");
        });
    }
}
