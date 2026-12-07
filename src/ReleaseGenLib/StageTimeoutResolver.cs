namespace ReleaseGenLib;

/// <summary>
/// Folds one Stage's three timeout inputs - command-line override, Manifest value, and code
/// default - into the effective <see cref="ProcessExitConfiguration"/>. Pure logic, no I/O
/// and no console, so the precedence rule is testable and implemented only here.
/// </summary>
public static class StageTimeoutResolver
{
    /// <summary>
    /// The Stage a timeout is resolved for; each member names one of the four Manifest-driven
    /// stages, so the per-Stage default is chosen in one place.
    /// </summary>
    public enum StageKind
    {
        /// <summary>The build Stage, driven by the Manifest's build section.</summary>
        Build,

        /// <summary>The test Stage, driven by the Manifest's optional test section.</summary>
        Test,

        /// <summary>The packaging Stage, driven by the Manifest's packaging section.</summary>
        Packaging,

        /// <summary>The publish Stage, driven by the Manifest's publish section.</summary>
        Publish,
    }

    /// <summary>The build Stage's Timeout default, in whole seconds.</summary>
    public const int BuildDefaultTimeoutSeconds = 600;

    /// <summary>The test Stage's Timeout default, in whole seconds.</summary>
    public const int TestDefaultTimeoutSeconds = 600;

    /// <summary>The packaging Stage's Timeout default, in whole seconds.</summary>
    public const int PackagingDefaultTimeoutSeconds = 300;

    /// <summary>The publish Stage's Timeout default, in whole seconds.</summary>
    public const int PublishDefaultTimeoutSeconds = 300;

    /// <summary>
    /// The largest bound any channel may set, in whole seconds (twelve hours). Shared with the
    /// Manifest's declared-value cap so a Timeout override cannot exceed what a Manifest may
    /// declare. The resolver refuses larger values before building the forceful timeout policy.
    /// </summary>
    public const int MaxStageTimeoutSeconds = ManifestLoader.MaxStageTimeoutSeconds;

    /// <summary>The archive compression child's Timeout default, in whole seconds.</summary>
    public const int ArchiveDefaultTimeoutSeconds = 600;

    /// <summary>The largest bound the archive compression child may carry, in whole seconds.</summary>
    public const int MaxArchiveTimeoutSeconds = 3600;

    /// <summary>
    /// Resolves the effective exit configuration for one Stage. A Timeout override wins over
    /// the Manifest value, which wins over the Stage default. An explicit 0 on the winning
    /// channel means no bound (<see cref="ProcessTimeoutPolicy.None"/>); an absent value falls
    /// through to the next channel, and a bound default is always the last resort.
    /// </summary>
    /// <param name="stage">The Stage being resolved.</param>
    /// <param name="manifestTimeoutSeconds">The Manifest's timeout in seconds, or null when the section omits the key.</param>
    /// <param name="overrideTimeoutSeconds">The command-line override in seconds, or null when none was given.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is unknown, the winning value is negative, or it exceeds <see cref="MaxStageTimeoutSeconds"/>.</exception>
    public static ProcessExitConfiguration Resolve(
        StageKind stage,
        int? manifestTimeoutSeconds,
        int? overrideTimeoutSeconds)
    {
        int seconds = overrideTimeoutSeconds ?? manifestTimeoutSeconds ?? DefaultTimeoutSeconds(stage);

        if (seconds < 0)
        {
            // Only the winning channel must be sane; a lower-priority value that loses to a
            // valid override is never used.
            throw new ArgumentOutOfRangeException(null, seconds, "A Stage timeout cannot be negative; use 0 for no bound.");
        }

        if (seconds > MaxStageTimeoutSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(overrideTimeoutSeconds),
                seconds,
                $"A Stage timeout cannot exceed {MaxStageTimeoutSeconds} seconds; use 0 for no bound.");
        }

        ProcessTimeoutPolicy policy = seconds == 0
            ? ProcessTimeoutPolicy.None
            : ProcessTimeoutPolicy.FromTimeSpan(
                TimeSpan.FromSeconds(seconds),
                ProcessExitBehaviour.ForcefulExit);

        // A graceful timeout returns a canceled result (exit code -1) even when cancellation
        // exceptions are enabled, so a Stage boundary cannot tell a fired timer from a user
        // cancellation. Kill forcefully and propagate the exception instead.
        return new ProcessExitConfiguration(
            policy,
            ProcessExitBehaviour.GracefulExit,
            ProcessExceptionBehaviour.AllowExceptions,
            cancellationThrowsException: true);
    }

    /// <summary>
    /// Resolves the build Stage's <c>xz</c> child bound. A Timeout override wins over the
    /// Manifest value, which wins over the 600-second default. Unlike a Stage bound, 0 is
    /// refused: a compression child is always bounded so a stalled <c>xz</c> cannot hold the
    /// build Stage indefinitely.
    /// </summary>
    /// <param name="manifestArchiveSeconds">The Manifest's <c>archiveTimeout</c>, or null when absent.</param>
    /// <param name="overrideArchiveSeconds">The command-line override, or null when none was given.</param>
    /// <exception cref="ArgumentOutOfRangeException">The winning value is outside 1 through <see cref="MaxArchiveTimeoutSeconds"/>.</exception>
    public static ProcessExitConfiguration ResolveArchive(int? manifestArchiveSeconds, int? overrideArchiveSeconds)
    {
        int seconds = overrideArchiveSeconds ?? manifestArchiveSeconds ?? ArchiveDefaultTimeoutSeconds;

        if (seconds < 1 || seconds > MaxArchiveTimeoutSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(overrideArchiveSeconds),
                seconds,
                $"An archive timeout must be 1 through {MaxArchiveTimeoutSeconds} whole seconds.");
        }

        return new ProcessExitConfiguration(
            ProcessTimeoutPolicy.FromTimeSpan(TimeSpan.FromSeconds(seconds), ProcessExitBehaviour.ForcefulExit),
            ProcessExitBehaviour.GracefulExit,
            ProcessExceptionBehaviour.AllowExceptions,
            cancellationThrowsException: true);
    }

    /// <summary>
    /// The Timeout default for <paramref name="stage"/>, in seconds: build and test 600,
    /// packaging and publish 300. Every default is a bound, never no bound.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is not a known Stage.</exception>
    public static int DefaultTimeoutSeconds(StageKind stage) => stage switch
    {
        StageKind.Build => BuildDefaultTimeoutSeconds,
        StageKind.Test => TestDefaultTimeoutSeconds,
        StageKind.Packaging => PackagingDefaultTimeoutSeconds,
        StageKind.Publish => PublishDefaultTimeoutSeconds,
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown Stage."),
    };

    /// <summary>
    /// Renders the bound carried by a resolved exit configuration: the threshold in seconds
    /// with an 's' suffix, or <c>none</c> for an unbounded Stage.
    /// </summary>
    public static string FormatBound(ProcessExitConfiguration exitConfiguration)
    {
        ArgumentNullException.ThrowIfNull(exitConfiguration);

        return exitConfiguration.TimeoutPolicy.Enabled
            ? $"{(int)exitConfiguration.TimeoutPolicy.TimeoutThreshold.TotalSeconds}s"
            : "none";
    }
}
