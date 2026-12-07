/*
    ReleaseGen
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using ReleaseGen.Cli.Localizations;

namespace ReleaseGen.Cli.Commands;

/// <summary>
/// The chained run: <c>releasegen run</c> executes the stages the manifest names in manifest
/// order, aborting the chain at the first failed stage with a one-line error naming it
/// and its exit code, and reporting each skipped unnamed stage with a console
/// note. Each stage runs through its own stage command invoked in-process (the stage commands
/// remain the separately invocable implementations), so the chained run and separate
/// stage invocations share one behaviour surface and write the identical <c>release/</c>
/// artefact tree documented by the cross-process handoff contract. init is a
/// one-shot command and takes no part in the chain. The <c>--preset</c> flag overrides
/// the manifest's <c>build.preset</c> for this invocation only and never writes the file;
/// <c>--dry-run</c> forwards to every stage, so the chain prints each stage's plan stage by
/// stage and writes nothing anywhere; <c>--verbose</c> forwards for the same reason, so each
/// named stage prints its command lines, raw output, and cause lines, and passing it together
/// with <c>--quiet</c> fails the chain before the first stage starts; <c>--skip-duplicate</c>
/// forwards to the publish stage in the exact shape it was passed, so the chain and a
/// separate <c>releasegen publish</c> invocation resolve one skip decision. The repeatable
/// <c>--timeout &lt;stage&gt;=&lt;seconds&gt;</c> overrides one named Stage's bound for this
/// invocation only: each value is forwarded to that stage as its own single
/// <c>--timeout &lt;seconds&gt;</c>, where it beats the manifest and the default.
/// <c>--archive-timeout &lt;seconds&gt;</c> forwards the separate <c>xz</c> compression bound
/// to the build stage. Retry logic stays out of v1.
/// </summary>
/// <remarks>
/// Stage selection follows the manifest: build always runs; test is named by a declared test
/// section; package and publish are named by targets declaring package kinds.
/// The test stage's gate outcome is recorded in <see cref="StageContext"/> so the
/// publish stage consumes it instead of re-running tests inside the same chain.
/// </remarks>
public sealed class RunCommand : Command
{
    private readonly IManifestLoader _manifestLoader;
    private readonly IProcessInvoker _processInvoker;
    private readonly IBuildStageRunner _buildStageRunner;

    public RunCommand(IManifestLoader manifestLoader, IProcessInvoker processInvoker, IBuildStageRunner buildStageRunner) : base("run",
        "Runs the manifest's stages in manifest order (chained run).")
    {
        _manifestLoader = manifestLoader;
        _processInvoker = processInvoker;
        _buildStageRunner = buildStageRunner;
        Option<string?> presetOption = new("--preset")
        {
            Description = "Override the manifest's build.preset for this invocation only. Does not write the manifest.",
        };

        // Tri-state like the publish command's switch: absent forwards nothing, so an
        // ordinary chain run never becomes an explicit channel and can never conflict
        // with the manifest.
        Option<bool?> skipDuplicateOption = new("--skip-duplicate")
        {
            Description =
                "Forwarded to the publish stage: skip a push the source declares a duplicate instead of failing the stage. Overrides publish.skipDuplicates for this invocation; a conflict with the manifest prints one line to standard error and this switch wins.",
        };

        Option<bool> dryRunOption = CliOptions.CreateDryRun();
        Option<bool> verboseOption = CliOptions.CreateVerbose();
        Option<string[]> timeoutOption = CliOptions.CreateRepeatableTimeout();
        Option<int?> archiveTimeoutOption = CliOptions.CreateArchiveTimeout();

        Add(presetOption);
        Add(skipDuplicateOption);
        Add(dryRunOption);
        Add(verboseOption);
        Add(timeoutOption);
        Add(archiveTimeoutOption);

        SetAction(async (parseResult, cancellationToken) =>
        {
            if (!CliOutput.ApplyOutputModes(parseResult, verboseOption))
            {
                return 1;
            }

            // System.CommandLine swallows exceptions thrown by async action handlers and prints
            // them with a raw stack trace, so every failure surface - manifest error, refused
            // preset, failed stage - is caught here and rendered as the one-line error.
            try
            {
                // Preset precedence: --preset beats the manifest key for this invocation only.
                string? flagPreset = parseResult.GetValue(presetOption);
                bool? flagSkipDuplicate = parseResult.GetValue(skipDuplicateOption);
                bool dryRun = parseResult.GetValue(dryRunOption);
                bool verbose = parseResult.GetValue(verboseOption);

                if (!string.IsNullOrWhiteSpace(flagPreset) && !BuildPreset.TryParse(flagPreset, out _))
                {
                    CliOutput.Error(
                        $"Unknown preset '{flagPreset}'. Known presets: {string.Join(", ", BuildPreset.All)}.");
                    return 1;
                }

                // Refuse a malformed override before any stage starts, the same way an
                // unknown preset is refused: one line, and no partial chain.
                if (!TryParseTimeoutOverrides(
                        parseResult.GetValue(timeoutOption),
                        out Dictionary<string, int> timeoutOverrides,
                        out string? timeoutRefusal))
                {
                    CliOutput.Error(timeoutRefusal);
                    return 1;
                }

                if (!CliOptions.TryValidateArchiveTimeoutOverride(
                        parseResult.GetValue(archiveTimeoutOption), out string? archiveTimeoutRefusal))
                {
                    CliOutput.Error(archiveTimeoutRefusal);
                    return 1;
                }

                FileInfo manifestFile = manifestLoader.FindManifestFile(new DirectoryInfo(Environment.CurrentDirectory));
                Manifest manifest = manifestLoader.LoadFromFile(manifestFile);

                List<string> presetArguments = string.IsNullOrWhiteSpace(flagPreset)
                    ? [] : ["--preset", flagPreset];

                // Forward the switch in the exact shape the user passed it: absent means
                // no argument at all (the publish stage then reads its own tri-state as
                // "never asked"), bare or true forwards the flag, and an explicit false
                // forwards its value so "declared off" survives the hop.
                List<string> skipDuplicateArguments = flagSkipDuplicate switch
                {
                    null => [],
                    true => ["--skip-duplicate"],
                    false => ["--skip-duplicate", "false"],
                };

                List<StagePlan> stages =
                [
                    // Build is always named: every stage reads the same manifest.
                    new("build", Included: true, SkipReason: null,
                        Arguments:
                        [
                            .. presetArguments,
                            .. TimeoutArguments(timeoutOverrides, "build"),
                            .. ArchiveTimeoutArguments(parseResult.GetValue(archiveTimeoutOption)),
                        ]),

                    // The test stage is named by a declared test section.
                    new("test",
                        manifest.Test is not null,
                        SkipReason: "the manifest declares no test section",
                        [.. TimeoutArguments(timeoutOverrides, "test")]),

                    // Package and publish are named by targets declaring package kinds.
                    new("package",
                        DeclaresPackageKinds(manifest),
                        SkipReason: "no target declares a package kind",
                        [.. TimeoutArguments(timeoutOverrides, "package")]),
                    new("publish",
                        DeclaresPackageKinds(manifest),
                        SkipReason: "no target declares a package kind",
                        [.. skipDuplicateArguments, .. TimeoutArguments(timeoutOverrides, "publish")]),
                ];

                CliOutput.Note(
                    dryRun
                        ? $"run: dry run: chained plan starting; stages in manifest order: {string.Join(", ", stages.Where(static s => s.Included).Select(static s => s.Name))}."
                        : $"run: chained run starting; stages in manifest order: {string.Join(", ", stages.Where(static s => s.Included).Select(static s => s.Name))}.");

                // A stale in-process gate outcome must never leak into this chain.
                StageContext.Reset();

                bool quiet = CliOutput.Quiet;
                int executedCount = 0;

                foreach (StagePlan stage in stages)
                {
                    if (!stage.Included)
                    {
                        // Skip notes: the executed stage set stays honest on the console.
                        CliOutput.Note($"run: skipping the {stage.Name} stage; {stage.SkipReason}.");
                        continue;
                    }

                    int exitCode = await InvokeStageAsync(
                        stage.Name, stage.Arguments, quiet, dryRun, verbose, cancellationToken).ConfigureAwait(true);

                    if (exitCode != 0)
                    {
                        // Fail-fast: the first failed stage aborts the chain, so later
                        // stages - notably publish behind a failed test stage - never run.
                        CliOutput.Error(
                            $"run: the {stage.Name} stage failed (exit code {exitCode}); aborting the run before the remaining stages.");
                        return exitCode;
                    }

                    if (!dryRun && string.Equals(stage.Name, "test", StringComparison.Ordinal))
                    {
                        // Gate handoff: the chain already ran the test stage, so the
                        // publish stage consults this outcome instead of re-running it.
                        // A dry run executed no tests, so it records no outcome - its
                        // publish stage prints the would-be consult from the manifest.
                        StageContext.TestGate = TestGateResult.FromStage(exitCode, hasTestSection: true);
                    }

                    executedCount++;
                }

                CliOutput.Note(
                    dryRun
                        ? $"run: dry run: {executedCount} stage(s) planned; nothing was written anywhere."
                        : $"run: {executedCount} stage(s) completed successfully.");
                return 0;
            }
            catch (Exception ex)
            {
                CliOutput.Error(ex.Message);
                return 1;
            }
        });
    }

    /// <summary>
    /// Returns whether any target declares a package kind, which names the package and
    /// publish stages for the chain; executables-kind-only manifests have nothing to package or
    /// push.
    /// </summary>
    /// <param name="manifest">The loaded manifest.</param>
    private static bool DeclaresPackageKinds(Manifest manifest) =>
        manifest.Targets.Exists(static target =>
            target.Kinds.Any(static kind =>
                kind is ArtifactKinds.LibPackage or ArtifactKinds.ToolPackage));

    /// <summary>
    /// The Stage tokens accepted by the chained run's override. They match the stage command
    /// names; the manifest names the packaging Stage, so <c>packaging</c> is accepted as an
    /// alias for the <c>package</c> command.
    /// </summary>
    private static readonly string[] TimeoutStageNames = ["build", "test", "package", "publish"];

    /// <summary>
    /// Parses the chained run's repeatable <c>--timeout &lt;stage&gt;=&lt;seconds&gt;</c> values
    /// into per-command overrides. Seconds are strict whole numbers within the shared cap: an
    /// absent flag leaves the dictionary empty, an explicit 0 is a real no-bound override, and
    /// anything else - including a value above <see cref="StageTimeoutResolver.MaxStageTimeoutSeconds"/> -
    /// is refused before the chain starts. A repeated Stage token refreshes that Stage's value.
    /// </summary>
    /// <returns>True when every value parsed; false when the caller must refuse the chain.</returns>
    private static bool TryParseTimeoutOverrides(
        string[]? values,
        out Dictionary<string, int> overrides,
        [NotNullWhen(false)] out string? refusal)
    {
        overrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        refusal = null;

        foreach (string value in values ?? [])
        {
            int separator = value.IndexOf('=');
            string stage = separator < 0 ? value : value[..separator].Trim();
            string secondsText = separator < 0 ? string.Empty : value[(separator + 1)..].Trim();
            string? commandName = ResolveTimeoutStageName(stage);

            if (commandName is null)
            {
                refusal =
                    $"--timeout '{value}' names unknown stage '{stage}'; known stages: {string.Join(", ", TimeoutStageNames)}.";
                return false;
            }

            if (!int.TryParse(secondsText, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds))
            {
                refusal =
                    $"--timeout '{value}' names '{secondsText}' seconds for the {commandName} stage; provide whole seconds (0 means no bound).";
                return false;
            }

            if (seconds > StageTimeoutResolver.MaxStageTimeoutSeconds)
            {
                refusal =
                    $"--timeout '{value}' names '{seconds}' seconds for the {commandName} stage; a Stage timeout cannot exceed {StageTimeoutResolver.MaxStageTimeoutSeconds} seconds (0 means no bound).";
                return false;
            }

            overrides[commandName] = seconds;
        }

        return true;
    }

    /// <summary>
    /// Maps a Stage token to the stage command that carries it, case-insensitively; null means
    /// the token names no Stage of the chain.
    /// </summary>
    private static string? ResolveTimeoutStageName(string stage) =>
        string.Equals(stage, "packaging", StringComparison.OrdinalIgnoreCase)
            ? "package"
            : TimeoutStageNames.FirstOrDefault(name => string.Equals(stage, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The single-form arguments forwarded to one stage command: its override becomes
    /// <c>--timeout &lt;seconds&gt;</c>, or nothing when the chain did not override this Stage.
    /// </summary>
    private static string[] TimeoutArguments(IReadOnlyDictionary<string, int> overrides, string stageName) =>
        overrides.TryGetValue(stageName, out int seconds)
            ? ["--timeout", seconds.ToString(CultureInfo.InvariantCulture)]
            : [];

    /// <summary>
    /// The chain's archive bound forwarded to the build stage as its own single-form flag, or
    /// nothing when the chain did not override it.
    /// </summary>
    private static string[] ArchiveTimeoutArguments(int? seconds) =>
        seconds is int value
            ? ["--archive-timeout", value.ToString(CultureInfo.InvariantCulture)]
            : [];

    /// <summary>
    /// Runs one stage in-process through its stage command, so the chain and a separate
    /// invocation of the same stage share one behaviour surface. The stage re-resolves the
    /// manifest itself; the chain's flags, including this Stage's <c>--timeout</c> override,
    /// forward so the stage sees them as if a user had passed them.
    /// </summary>
    /// <param name="stageName">The stage command to invoke: build, test, package, or publish.</param>
    /// <param name="extraArguments">Extra stage flags for this invocation.</param>
    /// <param name="quiet">Whether the chain runs under <c>--quiet</c>; forwarded to the stage.</param>
    /// <param name="dryRun">Whether the chain runs under <c>--dry-run</c>; forwarded to the stage.</param>
    /// <param name="verbose">Whether the chain runs under <c>--verbose</c>; forwarded to the stage.</param>
    /// <param name="cancellationToken">The chain's cancellation token.</param>
    /// <returns>The stage command's exit code.</returns>
    private async Task<int> InvokeStageAsync(
        string stageName,
        IReadOnlyList<string> extraArguments,
        bool quiet,
        bool dryRun,
        bool verbose,
        CancellationToken cancellationToken)
    {
        Command stageCommand = stageName switch
        {
            "build" => new BuildCommand(_manifestLoader, _buildStageRunner),
            "test" => new TestCommand(_manifestLoader, _processInvoker),
            "package" => new PackageCommand(_manifestLoader, _processInvoker),
            "publish" => new PublishCommand(_manifestLoader, _processInvoker),
            _ => throw new ArgumentOutOfRangeException(
                nameof(stageName), stageName, Resources.Exceptions_Stages_UnknownStageName),
        };

        RootCommand temporaryRoot = new("ReleaseGen stage invocation root.")
        {
            stageCommand,
            CliOptions.Quiet,
        };

        List<string> argv = [stageName, .. extraArguments];

        if (quiet)
        {
            argv.Add("--quiet");
        }

        // The flag reaches each stage the same way a user would pass it, so the chain and a
        // separate invocation of the stage share one behaviour surface.
        if (dryRun)
        {
            argv.Add("--dry-run");
        }

        if (verbose)
        {
            argv.Add("--verbose");
        }

        ParseResult result = temporaryRoot.Parse(argv);

        return await result.InvokeAsync(cancellationToken: cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// One planned chain stage: whether the manifest names it, why it is skipped when
    /// not, and the extra stage flags the chain forwards.
    /// </summary>
    /// <param name="Name">The stage command name.</param>
    /// <param name="Included">Whether the manifest names this stage.</param>
    /// <param name="SkipReason">The console-note reason the stage is skipped, or null when included.</param>
    /// <param name="Arguments">Extra stage flags for this invocation.</param>
    private sealed record StagePlan(string Name, bool Included, string? SkipReason, List<string> Arguments);
}
