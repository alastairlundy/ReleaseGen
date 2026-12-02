namespace ReleaseGenLib;

using CliInvoke.Core;
/// <summary>
/// The runner boundary: executes one <see cref="PlannedCommand"/> or prints it, decided solely
/// by the <see cref="StageRunMode"/> argument, so one plan serves every mode. Printing never
/// runs the record's process or local side effect, never evaluates its runtime guard, and never
/// surfaces its diagnosis text - nothing has been verified. Executing prints the same command
/// line and artefact paths first (the evidence surface), runs the record's process or local side effect, and may
/// surface the diagnosis through a sink.
/// </summary>
public sealed class PlannedCommandRunner
{
    private readonly IProcessInvoker _processInvoker;

    /// <summary>
    /// The runner boundary: executes one <see cref="PlannedCommand"/> or prints it, decided solely
    /// by the <see cref="StageRunMode"/> argument, so one plan serves every mode.
    /// </summary>
    /// <param name="processInvoker">The CliInvoke process invoker behind spawned records.</param>
    public PlannedCommandRunner(IProcessInvoker processInvoker)
    {
        _processInvoker = processInvoker;
    }

    /// <summary>
    /// The exit configuration this Stage's records run under: the resolved timeout policy plus
    /// any buffered-output cap. Set per Stage by the caller from <see cref="StageTimeoutResolver"/>.
    /// The runner ships no default of its own, so a caller can never inherit another Stage's
    /// bound by omission.
    /// </summary>
    public required ProcessExitConfiguration ExitConfiguration { get; set; }

    /// <summary>
    /// The resolved timeout line the plan prints: the bound in seconds, or <c>none</c> when
    /// the policy is <see cref="ProcessTimeoutPolicy.None"/>. Both modes print it.
    /// </summary>
    private string TimeoutLine =>
        ExitConfiguration.TimeoutPolicy.Enabled
            ? $"timeout: {(int)ExitConfiguration.TimeoutPolicy.TimeoutThreshold.TotalSeconds}s"
            : "timeout: none";

    /// <summary>
    /// Runs <paramref name="command"/> per <paramref name="mode"/>: under
    /// <see cref="StageRunMode.Execute"/> it prints the plan, executes the record's process or
    /// local side effect, and returns the process result (null for a local side effect); under
    /// <see cref="StageRunMode.DryRun"/> it prints the same plan and returns null without
    /// touching the work, its guards, or its diagnosis.
    /// </summary>
    /// <param name="command">The planned work item, built by the stage identically in every mode.</param>
    /// <param name="mode">The runner's decision for this item.</param>
    /// <param name="writeLine">Sink for the plan's lines; null swallows them.</param>
    /// <param name="cancellationToken">The stage's cancellation token.</param>
    /// <param name="diagnosisSink">Receives the diagnosis line after a verified execution; null suppresses diagnoses.</param>
    /// <returns>The process result when a spawned record executed; otherwise null.</returns>
    public async Task<BufferedProcessResult?> RunAsync(
        PlannedCommand command,
        StageRunMode mode,
        Action<string>? writeLine,
        CancellationToken cancellationToken,
        Action<string>? diagnosisSink = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        // One string, both modes: the dry-run print and the real run's note read the same
        // record. A guarded item is marked conditional in the dry run, whose guard it never runs.
        writeLine?.Invoke(
            mode == StageRunMode.DryRun && command.Condition is { } condition
                ? $"{command.CommandLine} (conditional: {condition})"
                : command.CommandLine);

        foreach (string artifact in command.ArtifactPaths)
        {
            writeLine?.Invoke($"  artifact: {artifact}");
        }

        // The Stage's bound prints in both modes, before any child process runs.
        writeLine?.Invoke(TimeoutLine);

        if (mode == StageRunMode.DryRun)
        {
            return null;
        }

        BufferedProcessResult? processResult = null;

        if (command.TargetFilePath is not null)
        {
            // Init-only and non-nullable, so the record's environment is applied in the
            // initializer only when it carries one: null leaves the child on the environment
            // it inherits, and CliInvoke merges any supplied variables onto that.
            ProcessConfiguration configuration = command.EnvironmentVariables is null
                ? new(command.TargetFilePath, command.ArgumentList)
                {
                    WorkingDirectoryPath = command.WorkingDirectory ?? Environment.CurrentDirectory,
                }
                : new(command.TargetFilePath, command.ArgumentList)
                {
                    WorkingDirectoryPath = command.WorkingDirectory ?? Environment.CurrentDirectory,
                    EnvironmentVariables = command.EnvironmentVariables,
                };

            processResult = await _processInvoker.ExecuteBufferedAsync(
                configuration, ExitConfiguration, cancellationToken).ConfigureAwait(false);
        }
        else if (command.ExecuteAsync is not null)
        {
            await command.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }

        // Only an executed run has verified anything, so only it may surface a diagnosis.
        if (diagnosisSink is not null && command.Diagnosis is { } diagnose)
        {
            diagnosisSink(diagnose());
        }

        return processResult;
    }
}