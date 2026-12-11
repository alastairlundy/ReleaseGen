using Microsoft.Extensions.DependencyInjection;
using ReleaseGen.Cli.Commands;
using ReleaseGenLib.Exceptions;

namespace ReleaseGen.Tests;

using System.Formats.Tar;
using System.IO.Compression;
using CliInvoke.Core.Exceptions;
using ReleaseGenLib;
using ReleaseGenLib.Abstractions;
using ReleaseGenLib.Models;

/// <summary>
/// Archive creation: zip is the executable-kind default, tar.gz and none are declared
/// options, an absent key resolves per rid OS family (zip on Windows-family and any-* rids,
/// zip plus tar.gz on Unix-based rids), a rid-keyed map chooses formats per rid, tar.xz skips
/// Windows-family and any-* rids with one warning each, package kinds never archive, archives
/// replace any stale file, and an unknown format fails naming the known set. Declared extra
/// files join each (target, rid) archive at their destinations while the per-rid publish folder
/// stays publish-output-only. With <c>build.debug</c>, a second publish writes binaries only to
/// <c>release/debug/</c> and leaves the Release tree unchanged. Output stays local under
/// <c>release/</c>. The command-level tests
/// drive the build stage through the test's own DI container; the pure archive tests need neither
/// injected service.
/// </summary>
[ReleaseGenDi]
public class ArchiveTests
{
    private readonly IBuildArchiver _archiver;
    private readonly RecordingProcessInvoker _invoker;
    
    private readonly IManifestLoader _manifestLoader;
    private readonly IBuildStageRunner _buildStageRunner;

    public ArchiveTests(ServiceProvider services, IBuildArchiver archiver, RecordingProcessInvoker invoker)
    {
        _manifestLoader = services.GetRequiredService<IManifestLoader>();
        _buildStageRunner = services.GetRequiredService<IBuildStageRunner>();
        _archiver = archiver;
        _invoker = invoker;
    }

    [Test]
    public async Task A_zip_archive_carries_the_folders_contents_with_relative_names()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out string[] expectedEntries);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.zip"));

        await _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.Zip, CancellationToken.None);

        await Assert.That(File.Exists(archive.FullName)).IsTrue();

        await using ZipArchive zip = await ZipFile.OpenReadAsync(archive.FullName);
        string[] entries = [.. zip.Entries.Select(static entry => entry.FullName)];

        await Assert.That(entries).IsEquivalentTo(expectedEntries);
    }

    [Test]
    public async Task A_tar_gz_archive_carries_the_folders_contents_with_relative_names()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out string[] expectedEntries);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.tar.gz"));

        await _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.TarGz, CancellationToken.None);

        await Assert.That(File.Exists(archive.FullName)).IsTrue();

        await using FileStream stream = File.OpenRead(archive.FullName);
        await using GZipStream gzip = new(stream, CompressionMode.Decompress);
        await using TarReader reader = new(gzip);

        List<string> entries = [];

        while (await reader.GetNextEntryAsync() is { } entry)
        {
            entries.Add(entry.Name);
        }

        await Assert.That(entries).IsEquivalentTo(expectedEntries);
    }

    [Test]
    public async Task The_none_format_writes_no_archive()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.zip"));

        await _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.None, CancellationToken.None);

        await Assert.That(File.Exists(archive.FullName)).IsFalse();
    }

    [Test]
    public async Task An_unknown_format_fails_naming_the_known_set()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.rar"));

        ManifestException exception = await Capture.ExceptionAsync<ManifestException>(
            () => _archiver.CreateArchiveAsync(source, archive, "rar", CancellationToken.None));

        await Assert.That(exception.Message).Contains("Unknown archive format 'rar'");
        await Assert.That(exception.Message).Contains("zip, tar.gz, tar.xz, none");
    }

    [Test]
    public async Task The_absent_key_resolves_per_rid_os_family()
    {
        // Windows-family and portable any-* rids default to zip alone regardless of host
        // OS; Unix-based rids default to zip plus tar.gz; tar.xz is never a default.
        await Assert.That(ArchiveFormats.DefaultsFor("win-x64"))
            .IsEquivalentTo([ArchiveFormats.Zip]);
        await Assert.That(ArchiveFormats.DefaultsFor("linux-x64"))
            .IsEquivalentTo([ArchiveFormats.Zip, ArchiveFormats.TarGz]);
        await Assert.That(ArchiveFormats.DefaultsFor("osx-arm64"))
            .IsEquivalentTo([ArchiveFormats.Zip, ArchiveFormats.TarGz]);
        await Assert.That(ArchiveFormats.DefaultsFor("any-x64"))
            .IsEquivalentTo([ArchiveFormats.Zip]);
        await Assert.That(ArchiveFormats.DefaultsFor("any-arm64"))
            .IsEquivalentTo([ArchiveFormats.Zip]);
    }

    [Test]
    public async Task The_tar_xz_eligibility_rule_follows_the_rid_os_family()
    {
        await Assert.That(ArchiveFormats.SupportsTarXz("win-x64")).IsFalse();
        await Assert.That(ArchiveFormats.SupportsTarXz("any-x64")).IsFalse();
        await Assert.That(ArchiveFormats.SupportsTarXz("any-arm64")).IsFalse();
        await Assert.That(ArchiveFormats.SupportsTarXz("linux-x64")).IsTrue();
        await Assert.That(ArchiveFormats.SupportsTarXz("osx-arm64")).IsTrue();
    }

    [Test]
    public async Task A_missing_source_folder_fails_naming_both_paths()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = new(Path.Combine(workspace.Root, "does-not-exist"));
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.zip"));

        BuildStageException exception = await Capture.ExceptionAsync<BuildStageException>(
            () => _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.Zip, CancellationToken.None));

        await Assert.That(exception.Message).Contains("does not exist");
        await Assert.That(exception.Message).Contains(archive.FullName);
    }

    [Test]
    public async Task Creating_an_archive_replaces_a_stale_one()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.zip"));

        await _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.Zip, CancellationToken.None);

        // A previous run's stale archive must not survive into this run's output.
        foreach (string file in Directory.GetFiles(source.FullName, "*", SearchOption.AllDirectories))
        {
            File.Delete(file);
        }

        Directory.Delete(Path.Combine(source.FullName, "runtimes"), recursive: true);
        await File.WriteAllTextAsync(Path.Combine(source.FullName, "replacement.txt"), "new content");
        await _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.Zip, CancellationToken.None);

        await using ZipArchive zip = await ZipFile.OpenReadAsync(archive.FullName);
        string[] entries = [.. zip.Entries.Select(static entry => entry.FullName)];

        await Assert.That(entries).IsEquivalentTo(["replacement.txt"]);
    }

    [Test]
    public async Task An_explicit_zip_entry_keeps_its_source_files_timestamp()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        string sourceFile = Path.Combine(source.FullName, "Alpha.exe");
        File.SetLastWriteTime(sourceFile, new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Local));
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.zip"));

        await _archiver.CreateArchiveAsync(
            source, archive, ArchiveFormats.Zip, CancellationToken.None,
            entries: [(sourceFile, "Alpha.exe")]);

        await using ZipArchive zip = await ZipFile.OpenReadAsync(archive.FullName);
        ZipArchiveEntry entry = zip.Entries.Single();

        // The explicit-entry writer preserves the source timestamp like CreateFromDirectory
        // did, rather than stamping the entry with this run's creation time. Date and time
        // components are asserted because the zip format stores two-second-resolution times.
        await Assert.That(entry.LastWriteTime.Year).IsEqualTo(2001);
        await Assert.That(entry.LastWriteTime.Month).IsEqualTo(2);
        await Assert.That(entry.LastWriteTime.Day).IsEqualTo(3);
        await Assert.That(entry.LastWriteTime.Hour).IsEqualTo(4);
        await Assert.That(entry.LastWriteTime.Minute).IsEqualTo(5);
    }

    [Test]
    public async Task An_explicit_zip_entry_with_an_out_of_range_timestamp_falls_back_to_1980()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        string sourceFile = Path.Combine(source.FullName, "Alpha.exe");
        File.SetLastWriteTime(sourceFile, new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Local));
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-win-x64.zip"));

        // The zip format stores no date before 1980-01-01. The writer falls back to that
        // date and completes the archive instead of throwing on the entry timestamp.
        await _archiver.CreateArchiveAsync(
            source, archive, ArchiveFormats.Zip, CancellationToken.None,
            entries: [(sourceFile, "Alpha.exe")]);

        await using ZipArchive zip = await ZipFile.OpenReadAsync(archive.FullName);
        ZipArchiveEntry entry = zip.Entries.Single();

        await Assert.That(entry.LastWriteTime.Year).IsEqualTo(1980);
        await Assert.That(entry.LastWriteTime.Month).IsEqualTo(1);
        await Assert.That(entry.LastWriteTime.Day).IsEqualTo(1);
    }

    [Test]
    public async Task An_explicit_zip_entry_keeps_its_source_unix_mode()
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows files carry no Unix mode. The mode check runs on Unix hosts.
            return;
        }

        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        string sourceFile = Path.Combine(source.FullName, "Alpha.exe");
        File.SetUnixFileMode(
            sourceFile,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-linux-x64.zip"));

        await _archiver.CreateArchiveAsync(
            source, archive, ArchiveFormats.Zip, CancellationToken.None,
            entries: [(sourceFile, "Alpha.exe")]);

        await using ZipArchive zip = await ZipFile.OpenReadAsync(archive.FullName);
        ZipArchiveEntry entry = zip.Entries.Single();
        int executableBits = (int)(UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);

        // The entry stores the source mode in the upper external-attribute bits. The
        // executable bits a publish output needs survive the archive.
        await Assert.That((entry.ExternalAttributes >> 16) & executableBits).IsEqualTo(executableBits);
    }

    [Test]
    public async Task A_target_without_an_archive_key_archives_to_zip()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        string archivePath = await RunBuildAsync(
            workspace,
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");

        // Archiving is opt-out, not opt-in - the zip default is implicit.
        await Assert.That(File.Exists(archivePath)).IsTrue();

        await using ZipArchive zip = await ZipFile.OpenReadAsync(archivePath);
        await Assert.That(zip.Entries.Select(static entry => entry.FullName))
            .IsEquivalentTo(["publish-output.txt"]);
    }

    [Test]
    public async Task An_absent_key_archives_once_per_default_format_for_each_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");

            // Windows-family rid: the zip-only default produces exactly one archive.
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.tar.gz"))).IsFalse();

            // Unix-based rid: zip plus tar.gz, one archive per default format.
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.tar.gz"))).IsTrue();
        });
    }

    [Test]
    public async Task A_rid_map_produces_exactly_the_mapped_formats_per_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": "zip", "linux-x64": "tar.gz" } } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");

            // Each rid writes its mapped format alone; the other format stays absent.
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.tar.gz"))).IsFalse();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.tar.gz"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.zip"))).IsFalse();
        });
    }

    [Test]
    public async Task A_rid_absent_from_the_map_gets_the_rid_os_family_defaults()
    {
        // The map declares only win-x64. The unlisted rids fall back to their rid OS family
        // defaults: zip plus tar.gz on a Unix-based rid, zip alone on a portable any-* rid.
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": "zip" } } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64", "any-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.tar.gz"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-any-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-any-x64.tar.gz"))).IsFalse();
        });
    }

    [Test]
    public async Task An_empty_list_for_one_rid_fails_the_build_before_any_publish()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": [] } } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            // Validation rejects the empty entry. The error names the target, the rid,
            // and 'none' as the fix. Nothing publishes.
            await Assert.That(console).Contains("src/Alpha/Alpha.csproj");
            await Assert.That(console).Contains("'win-x64'");
            await Assert.That(console).Contains("'none'");
            await Assert.That(console.Contains("outside the bounds", StringComparison.Ordinal)).IsFalse();
            await Assert.That(Directory.Exists(Path.Combine(workspace.Root, "release"))).IsFalse();
        });
    }

    [Test]
    public async Task None_for_one_rid_in_the_map_archives_nothing_for_that_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": "none", "linux-x64": "zip" } } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");

            // The win-x64 publish still runs. It writes no archive. The linux-x64 zip
            // still archives.
            await Assert.That(Directory.Exists(Path.Combine(releaseRoot, "win-x64", "Alpha"))).IsTrue();
            await Assert.That(Directory.GetFiles(releaseRoot, "Alpha-win-x64*").Length).IsEqualTo(0);
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.zip"))).IsTrue();
        });
    }

    [Test]
    public async Task Tar_xz_is_skipped_per_windows_rid_with_one_warning_each()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.xz"] } ], "build": { "runtimeIdentifiers": ["win-x64", "win-arm64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                // The conflict leaves a usable format, so the stage still succeeds.
                await Assert.That(exitCode).IsEqualTo(0);
            });

            // One warning per skipped (target, rid) pair, naming target, rid, format, reason.
            string marker = "skips archive format 'tar.xz'";
            await Assert.That(console.Split(marker).Length - 1).IsEqualTo(2);
            await Assert.That(console).Contains("src/Alpha/Alpha.csproj");
            await Assert.That(console).Contains("win-x64");
            await Assert.That(console).Contains("win-arm64");

            // The usable format still archives; the skipped one writes nothing.
            string releaseRoot = Path.Combine(workspace.Root, "release");
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-arm64.zip"))).IsTrue();
            await Assert.That(Directory.GetFiles(releaseRoot, "*.tar.xz").Length).IsEqualTo(0);
        });
    }

    [Test]
    public async Task Tar_xz_is_skipped_per_mapped_rid_with_one_warning_each()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": { "win-x64": ["zip", "tar.xz"], "win-arm64": ["zip", "tar.xz"] } } ], "build": { "runtimeIdentifiers": ["win-x64", "win-arm64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // One warning per mapped (target, rid) pair that cannot produce tar.xz, and no
            // tar.xz file. The usable mapped format still archives.
            string marker = "skips archive format 'tar.xz'";
            await Assert.That(console.Split(marker).Length - 1).IsEqualTo(2);
            await Assert.That(console).Contains("win-x64");
            await Assert.That(console).Contains("win-arm64");

            string releaseRoot = Path.Combine(workspace.Root, "release");
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-arm64.zip"))).IsTrue();
            await Assert.That(Directory.GetFiles(releaseRoot, "*.tar.xz").Length).IsEqualTo(0);
        });
    }

    [Test]
    public async Task A_declared_tar_gz_target_archives_to_tar_gz()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        string archivePath = await RunBuildAsync(
            workspace,
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "tar.gz" } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");

        await Assert.That(archivePath.EndsWith(".tar.gz", StringComparison.Ordinal)).IsTrue();
        await Assert.That(File.Exists(archivePath)).IsTrue();
    }

    [Test]
    public async Task Every_declared_format_writes_one_archive_per_target_and_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.gz"] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            // One archive per declared format for this (target, rid), both beside the rid folder.
            await Assert.That(File.Exists(
                Path.Combine(workspace.Root, "release", "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(
                Path.Combine(workspace.Root, "release", "Alpha-win-x64.tar.gz"))).IsTrue();
        });
    }

    [Test]
    public async Task A_declared_none_target_leaves_the_rid_folder_unarchived()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "none" } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            // The per-rid folder still holds the publish output; only the archive is skipped.
            await Assert.That(File.Exists(
                Path.Combine(workspace.Root, "release", "win-x64", "Alpha", "publish-output.txt"))).IsTrue();
            await Assert.That(Directory.GetFiles(Path.Combine(workspace.Root, "release"), "*.zip"))
                .Count().IsEqualTo(0);
            await Assert.That(Directory.GetFiles(Path.Combine(workspace.Root, "release"), "*.tar.gz"))
                .Count().IsEqualTo(0);
        });
    }

    [Test]
    public async Task Package_kind_targets_never_get_an_archive()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["lib-package"] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            // Package kinds produce no archives, even with the zip default in force.
            await Assert.That(Directory.GetFiles(Path.Combine(workspace.Root, "release"), "*.zip"))
                .Count().IsEqualTo(0);
            await Assert.That(Directory.GetFiles(Path.Combine(workspace.Root, "release"), "*.tar.gz"))
                .Count().IsEqualTo(0);
        });
    }

    [Test]
    public async Task A_tar_xz_archive_is_built_by_the_system_xz_binary()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-linux-x64.tar.xz"));

        // The recording invoker accepts the spawn and writes no product, so the archiver
        // reports xz's absent output - which is exactly the behaviour under test here: one
        // system-xz invocation over a staged tar, never a managed compression stream, with the
        // staging cleaned up even on the failure path. The real-xz leg lives in
        // TarXzArchiverTests.
        BuildStageException exception = await Capture.ExceptionAsync<BuildStageException>(
            () => _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.TarXz, CancellationToken.None));

        await Assert.That(_invoker.Invocations.Count).IsEqualTo(1);
        await Assert.That(Path.GetFileName(_invoker.Invocations[0].TargetFilePath))
            .IsEqualTo("xz");
        await Assert.That(_invoker.Invocations[0].ArgumentList[0]).EndsWith(".tar");
        await Assert.That(_invoker.ExitConfigurations[0]).IsNotNull();
        await Assert.That(_invoker.ExitConfigurations[0]!.TimeoutPolicy.Enabled).IsTrue();
        await Assert.That(_invoker.ExitConfigurations[0]!.TimeoutPolicy.TimeoutThreshold.TotalSeconds)
            .IsEqualTo(600d);
        await Assert.That(exception.Message).Contains("reported success but wrote no output");

        // No archive and no staging leftovers survive the failed run.
        await Assert.That(File.Exists(archive.FullName)).IsFalse();
        await Assert.That(Directory.GetFiles(workspace.Root, "*.tar").Length).IsEqualTo(0);
    }

    [Test]
    public async Task Tar_xz_staging_never_overlaps_another_targets_archive()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-linux-x64.tar.xz"));

        // A second target whose custom stem ends in .tar.xz.tar completes to the path a
        // fixed-suffix staging scheme would use for this archive's staged product.
        string otherArchive = Path.Combine(workspace.Root, "Alpha-linux-x64.tar.xz.tar.xz");
        await File.WriteAllTextAsync(otherArchive, "other target archive");

        _invoker.OnInvocation = configuration =>
        {
            string stagedTar = configuration.ArgumentList[0];
            File.WriteAllText(stagedTar + ".xz", "fake xz product");
            File.Delete(stagedTar);
        };

        await _archiver.CreateArchiveAsync(source, archive, ArchiveFormats.TarXz, CancellationToken.None);

        await Assert.That(File.Exists(archive.FullName)).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(archive.FullName)).IsEqualTo("fake xz product");

        // The other target's completed archive survives staging untouched, and no private
        // staging directory outlives the call.
        await Assert.That(await File.ReadAllTextAsync(otherArchive)).IsEqualTo("other target archive");
        await Assert.That(Directory.GetDirectories(workspace.Root, ".releasegen-staging-*").Length).IsEqualTo(0);
    }

    [Test]
    public async Task A_timed_out_xz_child_fails_naming_the_archive_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        DirectoryInfo source = SourceFolderWithContent(workspace, out _);
        FileInfo archive = new(Path.Combine(workspace.Root, "Alpha-linux-x64.tar.xz"));

        // A fired bound on the compression child reaches the archiver as a CliInvoke timeout,
        // which must be reported as an archive failure naming the bound, not as a successful
        // archive or a user cancellation.
        _invoker.TimeoutFactory = configuration =>
            string.Equals(Path.GetFileName(configuration.TargetFilePath), "xz", StringComparison.Ordinal)
                ? new CliInvokeTimeoutException("child timed out", 1, null!, TimeSpan.FromSeconds(900))
                : null;

        BuildStageException exception = await Capture.ExceptionAsync<BuildStageException>(
            () => _archiver.CreateArchiveAsync(
                source, archive, ArchiveFormats.TarXz, CancellationToken.None,
                StageTimeoutResolver.ResolveArchive(null, 900)));

        await Assert.That(exception.Message).Contains("'xz' timed out at the archive Stage's 900s bound");
        await Assert.That(File.Exists(archive.FullName)).IsFalse();
        await Assert.That(Directory.GetFiles(workspace.Root, "*.tar").Length).IsEqualTo(0);
    }

    [Test]
    public async Task A_declared_tar_xz_target_plans_a_tar_xz_archive_for_a_unix_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.xz"] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // tar.xz is reachable for a Unix-based rid: both declared formats plan one archive
            // per (target, rid), and the guarded archive step prints as conditional.
            await Assert.That(console).Contains("(tar.xz)");
            await Assert.That(console).Contains("conditional: output folder");
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(0);
            await Assert.That(Directory.Exists(Path.Combine(workspace.Root, "release"))).IsFalse();
        });
    }

    [Test]
    public async Task Only_the_tar_xz_archive_plan_reports_the_archive_bound()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.gz", "tar.xz"] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run",
                    "--archive-timeout", "900");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // The publish child keeps the build Stage's bound, tar.xz alone reports the
            // enforced archive bound, and the managed-stream formats report none.
            await Assert.That(console.Split("timeout: 600s").Length - 1).IsEqualTo(1);
            await Assert.That(console.Split("timeout: 900s").Length - 1).IsEqualTo(1);
            await Assert.That(console.Split("timeout: none").Length - 1).IsEqualTo(2);
            await Assert.That(console).Contains("(zip)");
            await Assert.That(console).Contains("(tar.gz)");
            await Assert.That(console).Contains("(tar.xz)");
        });
    }

    [Test]
    public async Task A_declared_archive_name_renames_every_rid_and_format_archive()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveName": "{rid}-{project}-release" } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");

            // One template covers each (rid, format) pair. The format supplies the extension.
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "win-x64-Alpha-release.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "linux-x64-Alpha-release.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "linux-x64-Alpha-release.tar.gz"))).IsTrue();

            // No archive keeps the fixed default stem.
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsFalse();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.zip"))).IsFalse();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.tar.gz"))).IsFalse();
        });
    }

    [Test]
    public async Task A_dry_run_plans_the_templated_archive_name()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveName": "{project}-{rid}-release", "archiveFormats": "zip" } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run");

                await Assert.That(exitCode).IsEqualTo(0);
            });

            // Spectre wraps long lines, and a wrap can land inside the extension, so the
            // archive assertion runs on a whitespace-free copy.
            string compact = string.Concat(console.Where(static c => !char.IsWhiteSpace(c)));
            await Assert.That(compact).Contains("Alpha-win-x64-release.zip");
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(0);
        });
    }

    [Test]
    public async Task A_stale_renamed_archive_is_removed_on_a_rerun()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveName": "{project}-{rid}-release", "archiveFormats": "zip" } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        // Only zip is produced now. The stale tar.gz is gone, so cleanup used the renamed stem
        // across every stale extension.
        workspace.WriteFile("release/Alpha-win-x64-release.tar.gz", "stale");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64-release.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64-release.tar.gz"))).IsFalse();
        });
    }

    [Test]
    public async Task A_stale_default_named_archive_is_removed_on_a_rerun()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip" } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        workspace.WriteFile("release/Alpha-win-x64.tar.gz", "stale");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.tar.gz"))).IsFalse();
        });
    }

    [Test]
    public async Task Extra_files_are_zipped_at_their_destinations_and_stay_out_of_the_publish_folder()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteFile("config/app.json", "{ }");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "docs/LICENSE.txt" }, { "source": "config/app.json" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            await using ZipArchive zip = await ZipFile.OpenReadAsync(
                Path.Combine(workspace.Root, "release", "Alpha-win-x64.zip"));

            // The declared destination keeps its folder; an omitted destination uses the file name.
            await Assert.That(zip.Entries.Select(static entry => entry.FullName))
                .IsEquivalentTo(["publish-output.txt", "docs/LICENSE.txt", "app.json"]);

            await using Stream licenseStream = zip.GetEntry("docs/LICENSE.txt")!.Open();
            using StreamReader licenseReader = new(licenseStream);
            await Assert.That(await licenseReader.ReadToEndAsync()).IsEqualTo("license text");

            // The publish folder handed to later stages carries publish output alone.
            string publishFolder = Path.Combine(workspace.Root, "release", "win-x64", "Alpha");
            await Assert.That(Directory.GetFiles(publishFolder, "*", SearchOption.AllDirectories)
                    .Select(static file => Path.GetFileName(file)))
                .IsEquivalentTo(["publish-output.txt"]);
        });
    }

    [Test]
    public async Task Extra_files_are_written_into_a_tar_gz_archive()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "tar.gz", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "docs/LICENSE.txt" } ] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            await using FileStream stream = File.OpenRead(
                Path.Combine(workspace.Root, "release", "Alpha-linux-x64.tar.gz"));
            await using GZipStream gzip = new(stream, CompressionMode.Decompress);
            await using TarReader reader = new(gzip);

            List<string> entries = [];

            while (await reader.GetNextEntryAsync() is { } entry)
            {
                entries.Add(entry.Name);
            }

            await Assert.That(entries).IsEquivalentTo(["publish-output.txt", "docs/LICENSE.txt"]);
        });
    }

    [Test]
    public async Task A_missing_extra_file_source_fails_naming_the_target_rid_path_and_fix()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/missing.txt", "destination": "missing.txt" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("src/Alpha/Alpha.csproj");
            await Assert.That(console).Contains("win-x64");
            await Assert.That(console).Contains("docs/missing.txt");
            await Assert.That(console).Contains("does not exist");
            await Assert.That(console).Contains("Fix:");
        });
    }

    [Test]
    public async Task A_dry_run_surfaces_a_missing_extra_file_source_without_writing_anything()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/missing.txt" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("src/Alpha/Alpha.csproj");
            await Assert.That(console).Contains("win-x64");
            await Assert.That(console).Contains("docs/missing.txt");
            await Assert.That(console).Contains("Fix:");
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(0);
            await Assert.That(Directory.Exists(Path.Combine(workspace.Root, "release"))).IsFalse();
        });
    }

    [Test]
    public async Task An_extra_file_destination_colliding_with_publish_output_fails_naming_the_path_and_fix()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "publish-output.txt" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("src/Alpha/Alpha.csproj");
            await Assert.That(console).Contains("win-x64");
            await Assert.That(console).Contains("publish-output.txt");
            await Assert.That(console).Contains("collides");
            await Assert.That(console).Contains("Fix:");
        });
    }

    [Test]
    public async Task Package_kind_targets_ignore_extra_files()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["lib-package"], "extraFiles": [ { "source": "docs/missing.txt" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            // A package kind never archives, so its extras are never checked or staged.
            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(Directory.GetFiles(Path.Combine(workspace.Root, "release"), "*.zip"))
                .Count().IsEqualTo(0);
        });
    }

    [Test]
    public async Task Extra_files_are_not_checked_when_no_format_is_writable_for_the_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": ["none", "tar.xz"], "extraFiles": [ { "source": "docs/missing.txt" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                // 'none' writes nothing and tar.xz is skipped on a Windows rid, so this rid
                // produces no archive and its missing extra is never resolved.
                await Assert.That(exitCode).IsEqualTo(0);
            });

            await Assert.That(console).Contains("skips archive format 'tar.xz'");
            await Assert.That(Directory.Exists(Path.Combine(workspace.Root, "release", "win-x64", "Alpha"))).IsTrue();
            await Assert.That(Directory.GetFiles(Path.Combine(workspace.Root, "release"), "Alpha-win-x64*").Length).IsEqualTo(0);
        });
    }

    [Test]
    public async Task A_package_kind_target_sharing_the_stem_does_not_delete_an_executables_archive()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip" }, { "project": "src/Alpha/Alpha.csproj", "kinds": ["lib-package"] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            // The package-kind target publishes into the same folder and cleans it, but it
            // writes no archive and must not sweep the executables target's archive.
            await Assert.That(File.Exists(Path.Combine(workspace.Root, "release", "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(workspace.Root, "release", "win-x64", "Alpha", "publish-output.txt"))).IsTrue();
        });
    }

    [Test]
    public async Task Empty_published_directories_are_archived_as_directory_entries()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.gz"] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");
        ConfigureEmptyPublishDirectories();

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            await using ZipArchive zip = await ZipFile.OpenReadAsync(
                Path.Combine(workspace.Root, "release", "Alpha-linux-x64.zip"));
            await Assert.That(zip.Entries.Select(static entry => entry.FullName))
                .IsEquivalentTo(["publish-output.txt", "empty-dir/", "nested/", "nested/also-empty/"]);
        });
    }

    [Test]
    public async Task An_extra_file_destination_equal_to_an_empty_published_directory_fails()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "empty-dir" } ] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");
        ConfigureEmptyPublishDirectories();

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("'empty-dir'");
            await Assert.That(console).Contains("collides");
            await Assert.That(console).Contains("Fix:");
        });
    }

    [Test]
    public async Task An_extra_file_destination_above_an_empty_published_directory_fails()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "nested" } ] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");
        ConfigureEmptyPublishDirectories();

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("'nested'");
            await Assert.That(console).Contains("empty publish-output directory");
            await Assert.That(console).Contains("collides");
        });
    }

    [Test]
    public async Task An_extra_file_beneath_an_empty_published_directory_is_allowed()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "empty-dir/LICENSE.txt" } ] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");
        ConfigureEmptyPublishDirectories();

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            await using ZipArchive zip = await ZipFile.OpenReadAsync(
                Path.Combine(workspace.Root, "release", "Alpha-linux-x64.zip"));
            await Assert.That(zip.Entries.Select(static entry => entry.FullName))
                .IsEquivalentTo(["publish-output.txt", "empty-dir/", "nested/", "nested/also-empty/", "empty-dir/LICENSE.txt"]);
        });
    }

    [Test]
    public async Task An_extra_file_destination_colliding_by_case_with_publish_output_fails_for_a_windows_rid()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "PUBLISH-OUTPUT.TXT" } ] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            await Assert.That(console).Contains("PUBLISH-OUTPUT.TXT");
            await Assert.That(console).Contains("collides");
            await Assert.That(console).Contains("Fix:");
        });
    }

    [Test]
    public async Task An_extra_file_destination_that_is_a_publish_output_folder_fails()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteFile("docs/LICENSE.txt", "license text");
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": "zip", "extraFiles": [ { "source": "docs/LICENSE.txt", "destination": "docs" } ] } ], "build": { "runtimeIdentifiers": ["linux-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = configuration =>
        {
            RecordingProcessInvoker.MaterializePublishOutput(configuration);
            string outputDirectory = configuration.ArgumentList[ArgumentIndex(configuration.ArgumentList, "-o") + 1];
            Directory.CreateDirectory(Path.Combine(outputDirectory, "docs"));
            File.WriteAllText(Path.Combine(outputDirectory, "docs", "published.txt"), "published");
        };

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            string console = await ConsoleCapture.CaptureAsync(async () =>
            {
                int exitCode = await CliHarness.InvokeAsync(
                    new BuildCommand(_manifestLoader, _buildStageRunner), "build");

                await Assert.That(exitCode).IsEqualTo(1);
            });

            // The extra file claims the folder name that a publish-output file sits under.
            await Assert.That(console).Contains("'docs'");
            await Assert.That(console).Contains("docs/published.txt");
            await Assert.That(console).Contains("collides");
            await Assert.That(console).Contains("Fix:");
        });
    }

    [Test]
    public async Task A_debug_pass_publishes_binaries_only_into_the_debug_subtree()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"], "archiveFormats": ["zip", "tar.gz"] } ], "build": { "runtimeIdentifiers": ["win-x64", "linux-x64"], "debug": true }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string releaseRoot = Path.Combine(workspace.Root, "release");
            string debugRoot = Path.Combine(releaseRoot, "debug");

            // Each pair publishes Release first and Debug second, in manifest rid order.
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(4);
            string[] commands = _invoker.Invocations.Select(RecordingProcessInvoker.Render).ToArray();
            await Assert.That(commands[0]).Contains("-c Release");
            await Assert.That(commands[1]).Contains("-c Debug");
            await Assert.That(commands[2]).Contains("-c Release");
            await Assert.That(commands[3]).Contains("-c Debug");
            await Assert.That(commands[0]).Contains("win-x64");
            await Assert.That(commands[1]).Contains("win-x64");
            await Assert.That(commands[2]).Contains("linux-x64");
            await Assert.That(commands[3]).Contains("linux-x64");

            // Each rid gets a pure Release folder and a separate Debug folder with publish
            // binaries only. Neither folder holds an archive or a package.
            foreach (string rid in new[] { "win-x64", "linux-x64" })
            {
                string releaseFolder = Path.Combine(releaseRoot, rid, "Alpha");
                string debugFolder = Path.Combine(debugRoot, rid, "Alpha");

                await Assert.That(Directory.GetFiles(releaseFolder, "*", SearchOption.AllDirectories)
                        .Select(static file => Path.GetFileName(file)))
                    .IsEquivalentTo(["publish-output.txt"]);
                await Assert.That(Directory.GetFiles(debugFolder, "*", SearchOption.AllDirectories)
                        .Select(static file => Path.GetFileName(file)))
                    .IsEquivalentTo(["publish-output.txt"]);
            }

            // Release keeps its archives. The debug subtree has none, and no stage wrote a
            // package into the release tree.
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-win-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.zip"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(releaseRoot, "Alpha-linux-x64.tar.gz"))).IsTrue();

            string[] debugArchives = Directory.GetFiles(debugRoot, "*", SearchOption.AllDirectories)
                .Where(static file => file.EndsWith(".zip", StringComparison.Ordinal) ||
                                      file.EndsWith(".tar.gz", StringComparison.Ordinal) ||
                                      file.EndsWith(".tar.xz", StringComparison.Ordinal))
                .ToArray();
            await Assert.That(debugArchives.Length).IsEqualTo(0);
            await Assert.That(Directory.GetFiles(releaseRoot, "*.nupkg", SearchOption.AllDirectories)
                    .Length)
                .IsEqualTo(0);
        });
    }

    [Test]
    public async Task Without_the_debug_key_only_the_release_publish_runs()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"] }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(1);
            await Assert.That(RecordingProcessInvoker.Render(_invoker.Invocations[0]))
                .Contains("-c Release");
            await Assert.That(Directory.Exists(
                Path.Combine(workspace.Root, "release", "debug"))).IsFalse();
            await Assert.That(File.Exists(
                Path.Combine(workspace.Root, "release", "win-x64", "Alpha", "publish-output.txt")))
                .IsTrue();
        });
    }

    [Test]
    public async Task An_explicit_false_debug_key_keeps_the_release_only_layout()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"], "debug": false }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(1);
            await Assert.That(Directory.Exists(
                Path.Combine(workspace.Root, "release", "debug"))).IsFalse();
        });
    }

    [Test]
    public async Task Turning_debug_off_removes_the_stale_debug_output_from_an_earlier_run()
    {
        using TestWorkspace workspace = TestWorkspace.Create();
        workspace.WriteManifest(
            """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"], "debug": true }, "publish": { "sources": [] } }""");
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        string debugFolder = Path.Combine(workspace.Root, "release", "debug", "win-x64", "Alpha");

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(2);
            await Assert.That(File.Exists(Path.Combine(debugFolder, "publish-output.txt"))).IsTrue();

            workspace.WriteManifest(
                """{ "targets": [ { "project": "src/Alpha/Alpha.csproj", "kinds": ["executables"] } ], "build": { "runtimeIdentifiers": ["win-x64"], "debug": false }, "publish": { "sources": [] } }""");

            // A dry run writes nothing, so the stale Debug folder survives the plan.
            exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build", "--dry-run");

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(2);
            await Assert.That(Directory.Exists(debugFolder)).IsTrue();

            exitCode = await CliHarness.InvokeAsync(
                new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(_invoker.Invocations.Count).IsEqualTo(3);
            await Assert.That(RecordingProcessInvoker.Render(_invoker.Invocations[2]))
                .Contains("-c Release");
            await Assert.That(Directory.Exists(debugFolder)).IsFalse();
            await Assert.That(File.Exists(
                Path.Combine(workspace.Root, "release", "win-x64", "Alpha", "publish-output.txt")))
                .IsTrue();
        });
    }

    /// <summary>
    /// Runs one fake-published build (a recording invoker that materializes each <c>-o</c>
    /// output folder) against the workspace's executables-kind manifest, and returns the single
    /// archive path the declared-or-defaulted format produced.
    /// </summary>
    /// <param name="workspace">The workspace carrying the manifest.</param>
    /// <param name="manifestJson">The manifest driving the build.</param>
    /// <returns>The full path of the created archive.</returns>
    private async Task<string> RunBuildAsync(TestWorkspace workspace, string manifestJson)
    {
        workspace.WriteManifest(manifestJson);
        _invoker.OnInvocation = RecordingProcessInvoker.MaterializePublishOutput;

        string? archivePath = null;

        await TestWorkspace.InDirectoryAsync(workspace.Root, async () =>
        {
            int exitCode = await CliHarness.InvokeAsync(new BuildCommand(_manifestLoader, _buildStageRunner), "build");

            await Assert.That(exitCode).IsEqualTo(0);

            string[] archives =
            [
                .. Directory.GetFiles(Path.Combine(workspace.Root, "release"), "*.zip"),
                .. Directory.GetFiles(Path.Combine(workspace.Root, "release"), "*.tar.gz")
            ];

            await Assert.That(archives.Length).IsEqualTo(1);
            archivePath = archives[0];
        });

        await Assert.That(archivePath).IsNotNull();

        return archivePath!;
    }

    /// <summary>
    /// Makes the fake publish produce one empty output directory and a nested empty directory.
    /// </summary>
    private void ConfigureEmptyPublishDirectories()
    {
        _invoker.OnInvocation = configuration =>
        {
            RecordingProcessInvoker.MaterializePublishOutput(configuration);
            string outputDirectory = configuration.ArgumentList[ArgumentIndex(configuration.ArgumentList, "-o") + 1];
            Directory.CreateDirectory(Path.Combine(outputDirectory, "empty-dir"));
            Directory.CreateDirectory(Path.Combine(outputDirectory, "nested", "also-empty"));
        };
    }

    private static int ArgumentIndex(IReadOnlyList<string> arguments, string name)
    {
        for (int index = 0; index < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static DirectoryInfo SourceFolderWithContent(TestWorkspace workspace, out string[] expectedEntries)
    {
        DirectoryInfo source = new(workspace.CreateDirectory("release", "win-x64", "Alpha"));

        File.WriteAllText(Path.Combine(source.FullName, "Alpha.exe"), "binary payload");
        Directory.CreateDirectory(Path.Combine(source.FullName, "runtimes"));
        File.WriteAllText(Path.Combine(source.FullName, "runtimes", "native.dll"), "native payload");

        expectedEntries = ["Alpha.exe", "runtimes/native.dll"];
        return source;
    }
}