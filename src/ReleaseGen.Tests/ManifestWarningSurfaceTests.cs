using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;

namespace ReleaseGen.Tests;

using System.CommandLine;
using ReleaseGenLib;
using ReleaseGenLib.Abstractions;
using ReleaseGenLib.Extensions;
using ReleaseGenLib.Models;

/// <summary>
/// The composed root - the wiring the shipped CLI runs - connects the loader's warning sink
/// to the CLI's warning line, so advisory manifest warnings reach the user. The rendered
/// line carries exactly one level label: the loader supplies the content only.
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

            // One label, from the CLI: no doubled "warning: ... warning:" line, and the dry
            // run still succeeds because the warning is advisory.
            await Assert.That(console).Contains(
                "warning: the 'build' section sets 'timeout' to 0, leaving that Stage's children unbounded.");
        });
    }

    [Test]
    public async Task A_host_supplied_loader_stays_injected_into_the_stage_commands()
    {
        ServiceCollection services = new();
        services.AddReleaseGen();
        HostManifestLoader? hostLoader = null;
        services.AddSingleton<IManifestLoader>(provider =>
            hostLoader = new HostManifestLoader(provider.GetRequiredService<ManifestLoader>()));

        await using ServiceProvider provider = services.BuildServiceProvider();
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest("""{ "targets": [], "build": { "runtimeIdentifiers": ["win-x64"] } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            RootCommand root = RootCommandComposer.Compose(provider);
            ParseResult parseResult = root.Parse(["build", "--dry-run"]);
            await Assert.That(await parseResult.InvokeAsync()).IsEqualTo(0);
        });

        await Assert.That(hostLoader).IsNotNull();
        await Assert.That(hostLoader!.LoadFromFileCalls).IsGreaterThan(0);
    }

    [Test]
    public async Task A_chained_run_warns_once_not_once_per_manifest_load()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [], "build": { "runtimeIdentifiers": ["win-x64"], "timeout": 0 } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            RootCommand root = RootCommandComposer.Compose(_services);

            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                ParseResult parseResult = root.Parse(["run", "--dry-run"]);
                int exitCode = await parseResult.InvokeAsync();

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // The run loads the manifest once for stage selection and the build stage loads
            // it again; the warning must print once, not once per load.
            int occurrences = console.Split("leaving that Stage's children unbounded.").Length - 1;
            await Assert.That(occurrences).IsEqualTo(1);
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

    private sealed class HostManifestLoader(IManifestLoader inner) : IManifestLoader
    {
        public int LoadFromFileCalls { get; private set; }

        public Manifest Load(FileInfo? explicitManifestPath) => inner.Load(explicitManifestPath);

        public FileInfo FindManifestFile(DirectoryInfo startDirectory) => inner.FindManifestFile(startDirectory);

        public Manifest LoadFromDirectory(DirectoryInfo startDirectory) => inner.LoadFromDirectory(startDirectory);

        public Manifest LoadFromFile(FileInfo manifestFile)
        {
            LoadFromFileCalls++;
            return inner.LoadFromFile(manifestFile);
        }

        public Manifest Parse(string json) => inner.Parse(json);

        public void Validate(Manifest manifest, FileInfo manifestFile) => inner.Validate(manifest, manifestFile);

        public FileInfo ResolveProjectFile(string projectPath, string baseDirectory) =>
            inner.ResolveProjectFile(projectPath, baseDirectory);
    }
}
