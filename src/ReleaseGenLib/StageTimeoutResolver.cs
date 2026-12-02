namespace ReleaseGenLib;

/// <summary>
/// The single Stage timeout resolver: folds one Stage's three inputs - the command-line
/// Timeout override, the Manifest's declared timeout, and the code's Timeout default - into
/// the effective <see cref="ProcessExitConfiguration"/>. Pure logic, no I/O and no console,
/// so the precedence rule is directly testable and is implemented only here.
/// </summary>
public static class StageTimeoutResolver
{
    /// <summary>
    /// The Stage a Stage timeout is resolved for. Each member names one of the four stages
    /// driven by a Manifest section, so every caller passes the same Stage identity to the
    /// resolver and the per-Stage Timeout default is chosen in one place.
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
    /// Resolves the effective exit configuration for one Stage. A Timeout override wins over
    /// the Manifest value, which wins over the Stage's Timeout default. An explicitly declared
    /// <c>0</c> on the winning channel means no bound and yields
    /// <see cref="ProcessTimeoutPolicy.None"/>; an absent value is never treated as <c>0</c> -
    /// it falls through to the next channel, and a bound default is always the last resort.
    /// A bound fires a forceful kill whose cancellation surfaces as a timeout at the Stage
    /// boundary rather than as a canceled process result.
    /// </summary>
    /// <param name="stage">The Stage being resolved.</param>
    /// <param name="manifestTimeoutSeconds">
    /// The Manifest's timeout in whole seconds, or null when the section omits the key (also
    /// how a caller passes an absent test section).
    /// </param>
    /// <param name="overrideTimeoutSeconds">
    /// The command-line Timeout override in whole seconds, or null when no override was given.
    /// </param>
    /// <returns>The exit configuration carrying the resolved timeout policy.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="stage"/> is not a known Stage, or the winning value is negative.
    /// </exception>
    public static ProcessExitConfiguration Resolve(
        StageKind stage,
        int? manifestTimeoutSeconds,
        int? overrideTimeoutSeconds)
    {
        int seconds = overrideTimeoutSeconds ?? manifestTimeoutSeconds ?? DefaultTimeoutSeconds(stage);

        if (seconds < 0)
        {
            // The winning channel is the one that must be sane; a lower-priority value that
            // loses to a valid override never gets used and never fails the resolution.
            throw new ArgumentOutOfRangeException(null, seconds, "A Stage timeout cannot be negative; use 0 for no bound.");
        }

        ProcessTimeoutPolicy policy = seconds == 0
            ? ProcessTimeoutPolicy.None
            : ProcessTimeoutPolicy.FromTimeSpan(
                TimeSpan.FromSeconds(seconds),
                ProcessExitBehaviour.ForcefulExit);

        // A graceful timeout returns a canceled result (exit code -1) even when cancellation
        // exceptions are enabled, so a Stage boundary cannot tell a fired timer from a user
        // cancellation. Kill forcefully at the bound and propagate the cancellation exception:
        // the Stage's timeout catch then reports the bound while user cancellations keep theirs.
        return new ProcessExitConfiguration(
            policy,
            ProcessExitBehaviour.GracefulExit,
            ProcessExceptionBehaviour.AllowExceptions,
            cancellationThrowsException: true);
    }

    /// <summary>
    /// The Timeout default for <paramref name="stage"/>, in whole seconds: build and test are
    /// 600, packaging and publish are 300. Every default is a bound, never no bound.
    /// </summary>
    /// <param name="stage">The Stage whose default is requested.</param>
    /// <returns>The Stage's default timeout in whole seconds.</returns>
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
    /// Renders the bound carried by a resolved exit configuration for a Stage-timeout failure
    /// message: the threshold in whole seconds with an 's' suffix, or <c>none</c> for an unbounded
    /// Stage. A timer cannot fire under an unbounded policy, but naming it keeps the report honest
    /// if a caller forces one.
    /// </summary>
    /// <param name="exitConfiguration">The Stage's resolved exit configuration.</param>
    /// <returns>The bound the Stage's children ran under.</returns>
    public static string FormatBound(ProcessExitConfiguration exitConfiguration)
    {
        ArgumentNullException.ThrowIfNull(exitConfiguration);

        return exitConfiguration.TimeoutPolicy.Enabled
            ? $"{(int)exitConfiguration.TimeoutPolicy.TimeoutThreshold.TotalSeconds}s"
            : "none";
    }
}
