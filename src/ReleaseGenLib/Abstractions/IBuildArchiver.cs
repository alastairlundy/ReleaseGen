using System.Runtime.CompilerServices;
using CliInvoke.Core;
using ReleaseGenLib.Exceptions;

namespace ReleaseGenLib.Abstractions;

public interface IBuildArchiver
{
    /// <summary>
    /// Archives <paramref name="sourceDirectory"/>'s contents into <paramref name="archiveFile"/>
    /// in the given format. The archive format <see cref="ArchiveFormats.None"/> writes nothing.
    /// An existing archive file is replaced.
    /// </summary>
    /// <param name="sourceDirectory">The per-rid output folder to archive (its project-name folder under the rid folder).</param>
    /// <param name="archiveFile">The archive file to create beside the per-rid folder.</param>
    /// <param name="format">One of <see cref="ArchiveFormats.All"/>.</param>
    /// <param name="cancellationToken"></param>
    /// <param name="exitConfiguration">The bound for the <c>xz</c> child; null uses the 600-second default. Only tar.xz spawns a child.</param>
    /// <exception cref="BuildStageException">The directory to archive does not exist, the tar.xz step timed out, or it failed - most often the environment-not-tooled error naming a missing <c>xz</c> binary.</exception>
    /// <exception cref="ManifestException"><paramref name="format"/> is not a known archive format.</exception>
    // The priority keeps short calls (no entries argument) resolving to this original
    // five-parameter method instead of the six-parameter overload below, whose trailing
    // parameters are all optional.
    [OverloadResolutionPriority(1)]
    Task CreateArchiveAsync(
        DirectoryInfo sourceDirectory,
        FileInfo archiveFile,
        string format,
        CancellationToken cancellationToken,
        ProcessExitConfiguration? exitConfiguration = null);

    /// <summary>
    /// Archives the explicit <paramref name="entries"/> into <paramref name="archiveFile"/> in
    /// the given format, instead of <paramref name="sourceDirectory"/>'s file tree. The archive
    /// format <see cref="ArchiveFormats.None"/> writes nothing. An existing archive file is
    /// replaced. This overload is a default interface method: implementations that predate it
    /// keep working unchanged and simply archive the source folder, ignoring
    /// <paramref name="entries"/>.
    /// </summary>
    /// <param name="sourceDirectory">The per-rid output folder to archive (its project-name folder under the rid folder).</param>
    /// <param name="archiveFile">The archive file to create beside the per-rid folder.</param>
    /// <param name="format">One of <see cref="ArchiveFormats.All"/>.</param>
    /// <param name="cancellationToken"></param>
    /// <param name="exitConfiguration">The bound for the <c>xz</c> child; null uses the 600-second default. Only tar.xz spawns a child.</param>
    /// <param name="entries">The explicit archive entries, each pairing a source file or directory with its archive-root-relative name. Null archives every file under <paramref name="sourceDirectory"/> with a name relative to that folder.</param>
    /// <exception cref="BuildStageException">The directory to archive does not exist, the tar.xz step timed out, or it failed - most often the environment-not-tooled error naming a missing <c>xz</c> binary.</exception>
    /// <exception cref="ManifestException"><paramref name="format"/> is not a known archive format.</exception>
    Task CreateArchiveAsync(
        DirectoryInfo sourceDirectory,
        FileInfo archiveFile,
        string format,
        CancellationToken cancellationToken,
        ProcessExitConfiguration? exitConfiguration = null,
        IReadOnlyList<(string SourcePath, string EntryName)>? entries = null) =>
        CreateArchiveAsync(sourceDirectory, archiveFile, format, cancellationToken, exitConfiguration);
}
