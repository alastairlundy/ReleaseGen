using ReleaseGenLib.Exceptions;

namespace ReleaseGenLib;

using System.ComponentModel;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CliInvoke.Core.Exceptions;
using Models;

/// <summary>
/// Creates the per-(target, rid) release archives from an explicit entry list, or from the
/// source folder's file tree when the caller supplies no list. Zip and tar.gz are the defaults
/// per the rid OS family, tar.xz is an explicit opt-in whose compression is the system <c>xz</c>
/// binary rather than a managed stream, and none leaves the per-rid folder unarchived. The caller
/// supplies each concrete archive path under the local output root. This type holds no naming
/// logic. Archives are never uploaded. The tar and gzip APIs are in-box for net10.0, so no
/// package is added; tar.xz adds no package either, only a dependency on the machine's toolchain.
/// </summary>
public class BuildArchiver : IBuildArchiver
{
    /// <summary>
    /// The compression binary tar.xz hands its tar stream to, resolved on PATH per run. The
    /// name is overridable so a test can prove the environment-not-tooled error names the
    /// missing tool without depending on what this machine has installed.
    /// </summary>
    private const string DefaultXzBinary = "xz";

    /// <summary>
    /// The <c>xz</c> child's bound when the caller does not supply one: the same 600-second
    /// default the build Stage uses for archive compression. A fired bound kills forcefully
    /// and throws, so a stalled child cannot read as a successful archive or a user cancellation.
    /// </summary>
    private static readonly ProcessExitConfiguration DefaultArchiveExitConfiguration =
        StageTimeoutResolver.ResolveArchive(null, null);

    private readonly IProcessInvoker _processInvoker;
    private readonly string _xzBinary;

    /// <summary>
    /// Creates the archiver.
    /// </summary>
    /// <param name="processInvoker">The CliInvoke invoker behind the <c>xz</c> step.</param>
    /// <param name="xzBinary">The compression binary tar.xz runs; defaults to <c>xz</c> on PATH.</param>
    public BuildArchiver(IProcessInvoker processInvoker, string xzBinary = DefaultXzBinary)
    {
        ArgumentNullException.ThrowIfNull(processInvoker);

        _processInvoker = processInvoker;
        _xzBinary = string.IsNullOrWhiteSpace(xzBinary) ? DefaultXzBinary : xzBinary;
    }

    /// <summary>
    /// Archives <paramref name="sourceDirectory"/>'s file tree into <paramref name="archiveFile"/>
    /// in the given format. Kept with its original five-parameter shape so binaries and
    /// <see cref="IBuildArchiver"/> implementations compiled against it keep resolving; explicit
    /// entries go through the six-parameter overload.
    /// </summary>
    /// <param name="sourceDirectory">The per-rid output folder to archive (its project-name folder under the rid folder).</param>
    /// <param name="archiveFile">The concrete archive file to write, named by the caller.</param>
    /// <param name="format">One of <see cref="ArchiveFormats.All"/>.</param>
    /// <param name="cancellationToken"></param>
    /// <param name="exitConfiguration">The bound for the <c>xz</c> child; null uses the 600-second default.</param>
    /// <exception cref="BuildStageException">The directory to archive does not exist, the tar.xz step timed out, or it failed - most often the environment-not-tooled error naming a missing <c>xz</c> binary.</exception>
    /// <exception cref="ManifestException"><paramref name="format"/> is not a known archive format.</exception>
    // The priority keeps short calls (no entries argument) resolving to this original
    // five-parameter method instead of the six-parameter overload below.
    [OverloadResolutionPriority(1)]
    public Task CreateArchiveAsync(
        DirectoryInfo sourceDirectory,
        FileInfo archiveFile,
        string format,
        CancellationToken cancellationToken,
        ProcessExitConfiguration? exitConfiguration = null) =>
        CreateArchiveAsync(sourceDirectory, archiveFile, format, cancellationToken, exitConfiguration, entries: null);

    /// <summary>
    /// Archives an explicit entry list, or <paramref name="sourceDirectory"/>'s file tree when
    /// no list is given, into <paramref name="archiveFile"/> in the given format. The archive
    /// format <see cref="ArchiveFormats.None"/> writes nothing. An existing archive file is
    /// replaced.
    /// </summary>
    /// <param name="sourceDirectory">The per-rid output folder to archive (its project-name folder under the rid folder).</param>
    /// <param name="archiveFile">The concrete archive file to write, named by the caller.</param>
    /// <param name="format">One of <see cref="ArchiveFormats.All"/>.</param>
    /// <param name="cancellationToken"></param>
    /// <param name="exitConfiguration">The bound for the <c>xz</c> child; null uses the 600-second default.</param>
    /// <param name="entries">The archive entries to write, each pairing a source file with its archive-root-relative name. Null uses every file under <paramref name="sourceDirectory"/> with a name relative to that folder.</param>
    /// <exception cref="BuildStageException">The directory to archive does not exist, the tar.xz step timed out, or it failed - most often the environment-not-tooled error naming a missing <c>xz</c> binary.</exception>
    /// <exception cref="ManifestException"><paramref name="format"/> is not a known archive format.</exception>
    public async Task CreateArchiveAsync(
        DirectoryInfo sourceDirectory,
        FileInfo archiveFile,
        string format,
        CancellationToken cancellationToken,
        ProcessExitConfiguration? exitConfiguration = null,
        IReadOnlyList<(string SourcePath, string EntryName)>? entries = null)
    {
        ArgumentNullException.ThrowIfNull(sourceDirectory);
        ArgumentNullException.ThrowIfNull(archiveFile);

        if (!EnsureWritableFormat(format, archiveFile))
        {
            return;
        }

        // Observe cancellation before deleting or creating anything, so a cancelled run
        // cannot modify the output. An uncanceled run (including an empty zip) is unaffected.
        cancellationToken.ThrowIfCancellationRequested();

        // Fresh OS-level checks: DirectoryInfo/FileInfo cache their state on first access, and
        // the runner queried these paths before dotnet publish created them (stale-cache guard).
        if (!Directory.Exists(sourceDirectory.FullName))
        {
            throw new BuildStageException(
                $"build: cannot create archive '{archiveFile.FullName}': output folder '{sourceDirectory.FullName}' does not exist.");
        }

        if (File.Exists(archiveFile.FullName))
        {
            File.Delete(archiveFile.FullName);
        }

        DirectoryInfo? parent = archiveFile.Directory;

        if (parent is not null && !Directory.Exists(parent.FullName))
        {
            parent.Create();
        }

        if (string.Equals(format, ArchiveFormats.Zip, StringComparison.OrdinalIgnoreCase))
        {
            if (entries is null)
            {
                // The caller names the archive file. The entries sit at the archive root, with no
                // wrapping project folder.
                await ZipFile.CreateFromDirectoryAsync(
                        sourceDirectory.FullName, archiveFile.FullName, CompressionLevel.Optimal, includeBaseDirectory: false,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                // Explicit entries use the same root-relative names as includeBaseDirectory:
                // false and add no wrapping project folder.
                await WriteZipEntries(archiveFile.FullName, entries, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (string.Equals(format, ArchiveFormats.TarXz, StringComparison.OrdinalIgnoreCase))
        {
            await CreateTarXz(
                entries ?? EnumerateEntries(sourceDirectory), archiveFile, cancellationToken, exitConfiguration).ConfigureAwait(false);
        }
        else
        {
            await CreateTarGz(
                entries ?? EnumerateEntries(sourceDirectory), archiveFile, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Lists every file under the source folder with its name relative to that folder. This is
    /// the default entry list for callers that supply no explicit entries, and it keeps the
    /// folder-tree path of the archiver unchanged.
    /// </summary>
    /// <param name="sourceDirectory">The per-rid output folder to enumerate.</param>
    /// <returns>One entry per file, with a forward-slash entry name.</returns>
    private static List<(string SourcePath, string EntryName)> EnumerateEntries(DirectoryInfo sourceDirectory)
    {
        List<(string SourcePath, string EntryName)> entries = [];

        foreach (string file in Directory.EnumerateFiles(sourceDirectory.FullName, "*", SearchOption.AllDirectories))
        {
            string entryName = Path.GetRelativePath(sourceDirectory.FullName, file).Replace('\\', '/');
            entries.Add((file, entryName));
        }

        return entries;
    }

    /// <summary>
    /// Writes the explicit entries into a zip at the archive root, with no wrapping project
    /// folder. Each entry name already carries its archive-root-relative path.
    /// </summary>
    /// <param name="archivePath">The zip file to write.</param>
    /// <param name="entries">The source file and entry name pairs to write.</param>
    /// <param name="cancellationToken"></param>
    private static async Task WriteZipEntries(
        string archivePath,
        IReadOnlyList<(string SourcePath, string EntryName)> entries,
        CancellationToken cancellationToken)
    {
        // Observe cancellation before creating (truncating) the output, so a cancelled run
        // modifies nothing. An uncanceled empty entry list still writes a valid empty zip.
        cancellationToken.ThrowIfCancellationRequested();

#pragma warning disable MA0004
        await using FileStream archiveStream = new(
            archivePath, FileMode.Create, FileAccess.Write, FileShare.None,
            bufferSize: 4096, useAsync: true);
#pragma warning restore MA0004
        using ZipArchive archive = new(archiveStream, ZipArchiveMode.Create, leaveOpen: false);

        foreach ((string sourcePath, string entryName) in entries)
        {
            // Observe cancellation before processing each entry, directories included, so a
            // cancelled run stops instead of silently writing directory entries.
            cancellationToken.ThrowIfCancellationRequested();

            // A directory source is an empty-directory entry. Its name ends in a slash and it
            // carries no content.
            bool isDirectory = Directory.Exists(sourcePath);

            if (!isDirectory && IsUnsupportedUnixFileType(sourcePath))
            {
                // Reject FIFOs, sockets, and devices the way ZipFile.CreateFromDirectory does,
                // before opening the source: opening a FIFO for reading would block until a
                // writer appears, so cancellation could never be observed.
                throw new IOException($"The file type of '{sourcePath}' is not supported for zip archiving.");
            }
            string zipEntryName = isDirectory && !entryName.EndsWith('/')
                ? entryName + '/'
                : entryName;

            ZipArchiveEntry entry = archive.CreateEntry(zipEntryName, CompressionLevel.Optimal);

            // Keep the source timestamp, as CreateFromDirectory does, instead of stamping the
            // entry with the time this run creates it. A timestamp outside the DOS range the
            // zip format stores (1980-01-01 through 2107-12-31) would make the setter throw
            // and leave a partial zip, so it falls back to 1980-01-01.
            entry.LastWriteTime = ZipTimestamp(sourcePath);

            // Preserve the source Unix mode in the upper external-attribute bits, executable
            // bits included, as CreateEntryFromFile does. Windows has no Unix mode to read.
            if (!OperatingSystem.IsWindows())
            {
                entry.ExternalAttributes = (int)File.GetUnixFileMode(sourcePath) << 16;
            }

            if (isDirectory)
            {
                continue;
            }

            using Stream entryStream = entry.Open();
#pragma warning disable MA0004
            await using FileStream sourceStream = new(
                sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, useAsync: true);
#pragma warning restore MA0004
            await sourceStream.CopyToAsync(entryStream, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns the source timestamp for a zip entry. A clock year inside the 1980 through 2107
    /// range the zip format stores passes through. A clock year outside that range returns
    /// 1980-01-01 local time, the earliest value the format stores. The check uses the wall-clock
    /// value that ZipArchiveEntry.LastWriteTime validates, so a timezone offset cannot push a
    /// valid local year outside the range.
    /// </summary>
    /// <param name="sourcePath">The source file or directory.</param>
    /// <returns>The timestamp to store on the zip entry.</returns>
    private static DateTimeOffset ZipTimestamp(string sourcePath)
    {
        DateTimeOffset timestamp = new(File.GetLastWriteTime(sourcePath));

        if (timestamp.LocalDateTime.Year is < 1980 or > 2107)
        {
            return new DateTimeOffset(new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Local));
        }

        return timestamp;
    }

    /// <summary>
    /// Reports whether <paramref name="sourcePath"/> is a Unix file that is neither a regular
    /// file nor a directory (a FIFO, socket, or block/character device), following symbolic
    /// links like the zip writer behind <see cref="ZipFile.CreateFromDirectoryAsync"/> does.
    /// The public <see cref="UnixFileMode"/> carries permissions only, never the file type, so
    /// the type bits come from a libc <c>stat</c> call. A path <c>stat</c> cannot resolve
    /// (missing, broken link) is not unsupported here: the existing open keeps raising its own
    /// error for it. Windows and Unix flavors without a known <c>stat</c> layout are never
    /// flagged.
    /// </summary>
    /// <param name="sourcePath">The source file to classify.</param>
    /// <returns><see langword="true"/> when the resolved type is neither regular file nor directory.</returns>
    private static bool IsUnsupportedUnixFileType(string sourcePath)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        // The st_mode offset inside struct stat differs per OS and architecture; only the
        // layouts below are consulted, everything else keeps the previous behaviour.
        int modeOffset;
        bool modeIsShort;

        if (OperatingSystem.IsLinux())
        {
            modeIsShort = false;
            modeOffset = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => 24,
                Architecture.Arm64 => 16,
                _ => -1,
            };
        }
        else if (OperatingSystem.IsMacOS())
        {
            modeIsShort = true;
            modeOffset = 4;
        }
        else
        {
            return false;
        }

        if (modeOffset < 0)
        {
            return false;
        }

        byte[] statBuffer = new byte[256];

        int result = Stat(sourcePath, statBuffer);

        if (result != 0)
        {
            return false;
        }

        uint mode = modeIsShort
            ? BitConverter.ToUInt16(statBuffer, modeOffset)
            : BitConverter.ToUInt32(statBuffer, modeOffset);
        uint fileType = mode & 0xF000;

        // S_IFREG (0x8000) and S_IFDIR (0x4000) archive as before; links are already resolved
        // by stat, so anything else (FIFO, socket, device) is unsupported.
        return fileType is not (0x8000 or 0x4000);
    }

    [DllImport("libc", EntryPoint = "stat", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int Stat(string pathname, byte[] statbuf);

    /// <summary>
    /// Confirms <paramref name="format"/> is one the archiver writes, so an unknown value fails
    /// naming the bad value and the allowed set. Every other known format - zip, tar.gz, and
    /// tar.xz, which the system <c>xz</c> binary writes - produces an archive; only
    /// <see cref="ArchiveFormats.None"/> writes nothing. The build stage already skips tar.xz
    /// per Windows-family and portable any-* rid, so only a Unix-based rid reaches that branch.
    /// </summary>
    /// <param name="format">One of <see cref="ArchiveFormats.All"/>.</param>
    /// <param name="archiveFile">The archive file the error message names.</param>
    /// <returns><see langword="true"/> when the format writes an archive; <see langword="false"/> for <see cref="ArchiveFormats.None"/>.</returns>
    /// <exception cref="ManifestException"><paramref name="format"/> is not a known archive format.</exception>
    private static bool EnsureWritableFormat(string format, FileInfo archiveFile)
    {
        switch (format)
        {
            case ArchiveFormats.None:
                return false;

            case ArchiveFormats.Zip:
            case ArchiveFormats.TarGz:
            case ArchiveFormats.TarXz:
                return true;

            default:
                throw new ManifestException(
                    $"Unknown archive format '{format}'. Known formats: {string.Join(", ", ArchiveFormats.All)}.");
        }
    }

    /// <summary>
    /// Writes the explicit entries as an xz-compressed tar archive by staging the tar and its
    /// compressed product in a unique directory beside the target archive, handing the tar to
    /// the system <c>xz</c> binary, and installing the compressed result as the archive. The
    /// compression is xz's, never a managed stream, so a machine without xz on PATH fails with
    /// an environment-not-tooled error naming the binary instead of silently shipping another
    /// format. The staging directory is a directory, so none of its files can take an archive
    /// path in <c>release/</c>, and its unique name keeps two archives from sharing staged
    /// files. The finally block removes the whole directory before the call returns.
    /// </summary>
    /// <param name="entries">The source file and entry name pairs to write.</param>
    /// <param name="archiveFile">The .tar.xz file to create.</param>
    /// <param name="cancellationToken"></param>
    /// <param name="exitConfiguration">The bound for the <c>xz</c> child.</param>
    /// <exception cref="BuildStageException"><c>xz</c> is missing from PATH, exited nonzero, or wrote no output.</exception>
    private async Task CreateTarXz(
        IReadOnlyList<(string SourcePath, string EntryName)> entries,
        FileInfo archiveFile,
        CancellationToken cancellationToken,
        ProcessExitConfiguration? exitConfiguration)
    {
        // A unique directory beside the archive keeps the final move on one volume and keeps
        // intermediate files out of the archive namespace. A directory cannot be an archive
        // path, and the unique name gives each call its own staged files. No stem check is
        // needed for the staging paths to stay distinct.
        string archiveDirectory =
            Path.GetDirectoryName(archiveFile.FullName) ?? Environment.CurrentDirectory;
        string stagingDirectory = Path.Combine(
            archiveDirectory, $".releasegen-staging-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        string stagedTar = Path.Combine(stagingDirectory, "archive.tar");
        string stagedXz = stagedTar + ".xz";

        try
        {
            await WriteTar(stagedTar, entries, cancellationToken).ConfigureAwait(false);
            await CompressWithSystemXz(
                    stagedTar, stagedXz, archiveFile, cancellationToken, exitConfiguration)
                .ConfigureAwait(false);
        }
        finally
        {
            DeleteDirectoryIfPresent(stagingDirectory);
        }
    }

    /// <summary>
    /// Runs the system <c>xz</c> over the staged tar and installs its product as the archive.
    /// The binary is spawned like every other external command the stages run: its exit code is
    /// surfaced, and a binary the machine does not have fails as environment-not-tooled naming
    /// the missing tool rather than as an archive-format problem.
    /// </summary>
    /// <param name="stagedTar">The staged .tar file xz compresses in place.</param>
    /// <param name="stagedXz">The .xz file xz writes beside the staged tar.</param>
    /// <param name="archiveFile">The archive file the errors name.</param>
    /// <param name="cancellationToken"></param>
    /// <exception cref="BuildStageException"><c>xz</c> is missing from PATH or cannot be launched, exited nonzero, or wrote no output.</exception>
    private async Task CompressWithSystemXz(
        string stagedTar,
        string stagedXz,
        FileInfo archiveFile,
        CancellationToken cancellationToken,
        ProcessExitConfiguration? exitConfiguration)
    {
        DeleteIfPresent(stagedXz);

        ProcessExitConfiguration effectiveExitConfiguration =
            exitConfiguration ?? DefaultArchiveExitConfiguration;
        BufferedProcessResult result;

        try
        {
            result = await _processInvoker.ExecuteBufferedAsync(
                    new ProcessConfiguration(_xzBinary, [stagedTar]),
                    effectiveExitConfiguration,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CliInvokeTimeoutException)
        {
            throw new BuildStageException(
                $"build: cannot create archive '{archiveFile.FullName}': '{_xzBinary}' timed out at the archive Stage's {StageTimeoutResolver.FormatBound(effectiveExitConfiguration)} bound.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or Win32Exception)
        {
            // The message carries the OS's own detail so a permission problem does not read
            // as "not installed".
            throw new BuildStageException(
                $"build: cannot create archive '{archiveFile.FullName}': the '{_xzBinary}' binary was not found on PATH or could not be launched ({ex.Message}). Install xz (for example 'apt-get install xz-utils', 'brew install xz', or 'pacman -S xz') to produce '{ArchiveFormats.TarXz}' archives, or declare '{ArchiveFormats.Zip}' or '{ArchiveFormats.TarGz}' instead.");
        }

        if (result.ExitCode != 0)
        {
            throw new BuildStageException(
                $"build: cannot create archive '{archiveFile.FullName}': '{_xzBinary}' exited with code {result.ExitCode}{ErrorDetail(result.StandardError)}.");
        }

        if (!File.Exists(stagedXz))
        {
            throw new BuildStageException(
                $"build: cannot create archive '{archiveFile.FullName}': '{_xzBinary}' reported success but wrote no output at '{stagedXz}'.");
        }

        File.Move(stagedXz, archiveFile.FullName, overwrite: true);
    }

    /// <summary>
    /// Writes the explicit entries as a gzip-compressed tar archive, with names relative to
    /// the archive root.
    /// </summary>
    /// <param name="entries">The source file and entry name pairs to write.</param>
    /// <param name="archiveFile">The .tar.gz file to create.</param>
    /// <param name="cancellationToken"></param>
    private async Task CreateTarGz(
        IReadOnlyList<(string SourcePath, string EntryName)> entries,
        FileInfo archiveFile,
        CancellationToken cancellationToken)
    {
        // useAsync: true - the archive write path only awaits (TarWriter.WriteEntryAsync), so the
        // stream must be opened for true async I/O rather than the sync-on-threadpool emulation.
#pragma warning disable MA0004
        await using FileStream fileStream = new(
            archiveFile.FullName, FileMode.Create, FileAccess.Write, FileShare.None,
            bufferSize: 4096, useAsync: true);
        await using GZipStream gzipStream = new(fileStream, CompressionLevel.Optimal, false);
        await using TarWriter writer = new(gzipStream, false);
#pragma warning restore MA0004

        await WriteTarEntries(writer, entries, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the raw tar to <paramref name="stagedTar"/>, the unmanaged-compression half of the
    /// tar.xz path, where the tar bytes are staged for the system <c>xz</c> binary to compress.
    /// </summary>
    /// <param name="stagedTar">The staged .tar file to write.</param>
    /// <param name="entries">The source file and entry name pairs to write.</param>
    /// <param name="cancellationToken"></param>
    private static async Task WriteTar(
        string stagedTar,
        IReadOnlyList<(string SourcePath, string EntryName)> entries,
        CancellationToken cancellationToken)
    {
#pragma warning disable MA0004
        await using FileStream fileStream = new(
            stagedTar, FileMode.Create, FileAccess.Write, FileShare.None,
            bufferSize: 4096, useAsync: true);
        await using TarWriter writer = new(fileStream, false);
#pragma warning restore MA0004

        await WriteTarEntries(writer, entries, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes every explicit entry into the open tar. Shared by the gzip and xz paths so both
    /// formats archive the identical entry list.
    /// </summary>
    /// <param name="writer">The open tar writer.</param>
    /// <param name="entries">The source file and entry name pairs to write.</param>
    /// <param name="cancellationToken"></param>
    private static async Task WriteTarEntries(
        TarWriter writer,
        IReadOnlyList<(string SourcePath, string EntryName)> entries,
        CancellationToken cancellationToken)
    {
        foreach ((string sourcePath, string entryName) in entries)
        {
            await writer.WriteEntryAsync(sourcePath, entryName, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Renders the first non-empty line of a child process's captured stderr for an error
    /// message, or an empty string when it captured nothing.
    /// </summary>
    /// <param name="standardError">The captured stderr text.</param>
    /// <returns>The detail suffix, already prefixed with a colon and space, or empty.</returns>
    private static string ErrorDetail(string? standardError)
    {
        if (string.IsNullOrWhiteSpace(standardError))
        {
            return string.Empty;
        }

        using StringReader reader = new(standardError);

        while (reader.ReadLine() is { } line)
        {
            if (line.Trim().Length > 0)
            {
                return $": {line.Trim()}";
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Deletes a staging leftover if one is present; a missing file is the normal state, and a
    /// cleanup failure never masks the failure the caller is already reporting.
    /// </summary>
    /// <param name="path">The staging path to clear.</param>
    private static void DeleteIfPresent(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Removes a staging directory and everything in it. A missing directory is the normal
    /// state after a successful move, and a cleanup failure never masks the failure the caller
    /// is already reporting.
    /// </summary>
    /// <param name="path">The staging directory to clear.</param>
    private static void DeleteDirectoryIfPresent(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
