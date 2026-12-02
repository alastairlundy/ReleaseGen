/*
    ReleaseGen
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

namespace ReleaseGen.Cli;

using System.Diagnostics.CodeAnalysis;
using ReleaseGenLib;

/// <summary>
/// Shared command-line options for the ReleaseGen CLI.
/// </summary>
public static class CliOptions
{
    /// <summary>
    /// Suppresses stage notes and progress while warnings and errors stay visible.
    /// </summary>
    public static readonly Option<bool> Quiet = new("--quiet")
    {
        Description = "Suppress stage notes and progress. Warnings and errors stay visible.",
        Recursive = true,
    };

    /// <summary>
    /// The dry-run switch every stage command and the chained run registers. A System.CommandLine
    /// symbol belongs to the command that adds it, so each command asks for its own instance;
    /// the spelling and description stay shared here so the flag cannot drift between stages.
    /// </summary>
    /// <returns>A fresh <c>--dry-run</c> option for one stage command.</returns>
    public static Option<bool> CreateDryRun() =>
        new("--dry-run")
        {
            Description =
                "Print the stage's would-be actions (spawned command lines and artifact paths) and write nothing anywhere, including release/ and TestResults/. The exit code reflects manifest validation errors only; a zero-exit dry run is a plan, not a certification.",
        };

    /// <summary>
    /// The verbose switch every stage command and the chained run registers, for the same
    /// reason as <see cref="CreateDryRun"/>: the symbol belongs to the command that adds it,
    /// so each command asks for its own instance while the spelling and description stay
    /// shared here. Under it a real run shows each spawned command line, its raw output, and a
    /// ReleaseGen cause line; combining it with <c>--quiet</c> is an error rather than a
    /// silently chosen output mode.
    /// </summary>
    /// <returns>A fresh <c>--verbose</c> option for one stage command.</returns>
    public static Option<bool> CreateVerbose() =>
        new("--verbose")
        {
            Description =
                "Show each spawned command line, its raw output, and a ReleaseGen cause line during a real run. Errors print without the hint line. Cannot be combined with --quiet.",
        };

    /// <summary>
    /// The one flag spelling shared by the chained run's repeatable form and every stage
    /// command's single form. Both forms come from this class, so the flag cannot drift into
    /// per-Stage spellings such as <c>--build-timeout</c>.
    /// </summary>
    private const string TimeoutOptionName = "--timeout";

    /// <summary>
    /// The part of the Timeout override description both forms share: whole seconds, matching
    /// the Manifest, with 0 as the explicit no-bound spelling and precedence over the Manifest
    /// and the Timeout default.
    /// </summary>
    private const string TimeoutDescription =
        "Override a Stage's timeout for this invocation in whole seconds (0 means no bound). Takes precedence over the manifest and the default.";

    /// <summary>
    /// The per-command-instance Timeout override for one stage command: a single whole-seconds
    /// value applying only to the Stage that command runs. Nullable so an absent flag stays
    /// absent and the resolver falls through to the Manifest and the Timeout default, while an
    /// explicit 0 reaches the resolver as a real no-bound override.
    /// </summary>
    /// <returns>A fresh <c>--timeout</c> option for one stage command.</returns>
    public static Option<int?> CreateTimeout() =>
        new(TimeoutOptionName)
        {
            Description = TimeoutDescription + " Applies to the Stage this command runs.",
            HelpName = "seconds",
        };

    /// <summary>
    /// The repeatable Timeout override for the chained run: one or more
    /// <c>--timeout &lt;stage&gt;=&lt;seconds&gt;</c> values, each naming one Stage of the chain.
    /// It shares the spelling and the common description with <see cref="CreateTimeout"/>, so a
    /// stage command's single value and the chain's per-Stage values stay one flag to a user.
    /// </summary>
    /// <returns>A fresh repeatable <c>--timeout</c> option for the chained run.</returns>
    public static Option<string[]> CreateRepeatableTimeout() =>
        new(TimeoutOptionName)
        {
            Description = TimeoutDescription + " Repeatable as --timeout <stage>=<seconds> to set several Stages.",
            // The help formatter wraps HelpName in its own angle brackets, so the inner pair
            // is spelled here to render the documented --timeout <stage>=<seconds> form.
            HelpName = "stage>=<seconds",
            Arity = ArgumentArity.OneOrMore,
        };

    /// <summary>
    /// Validates one stage command's single-form override. A negative value is refused with
    /// the same one-line shape the chained run's parser refuses its values with, so both
    /// forms fail alike instead of surfacing the resolver's exception.
    /// </summary>
    /// <param name="seconds">The option's parsed value, or null when the flag was absent.</param>
    /// <param name="refusal">The one-line refusal for a negative value, otherwise null.</param>
    /// <returns>True when the value is null or non-negative.</returns>
    public static bool TryValidateTimeoutOverride(int? seconds, [NotNullWhen(false)] out string? refusal)
    {
        if (seconds is < 0)
        {
            refusal = $"--timeout {seconds} is not whole seconds; provide whole seconds (0 means no bound).";
            return false;
        }

        refusal = null;
        return true;
    }

    /// <summary>
    /// The build command's override for the <c>tar.xz</c> compression child. Whole seconds,
    /// 1 through <see cref="StageTimeoutResolver.MaxArchiveTimeoutSeconds"/>, with no no-bound
    /// spelling: an archive child is always bounded.
    /// </summary>
    /// <returns>A fresh <c>--archive-timeout</c> option for the build command.</returns>
    public static Option<int?> CreateArchiveTimeout() =>
        new("--archive-timeout")
        {
            Description =
                "Override the build section's archiveTimeout for the tar.xz compression child, in whole seconds (1 through 3600). Takes precedence over the manifest and the 600-second default.",
            HelpName = "seconds",
        };

    /// <summary>
    /// Validates the archive timeout override before any stage starts, in the same one-line
    /// shape the Stage timeout override uses.
    /// </summary>
    /// <param name="seconds">The parsed value, or null when the flag was absent.</param>
    /// <param name="refusal">The one-line refusal for an out-of-range value, otherwise null.</param>
    /// <returns>True when the value is absent or within 1 through the archive cap.</returns>
    public static bool TryValidateArchiveTimeoutOverride(int? seconds, [NotNullWhen(false)] out string? refusal)
    {
        if (seconds is int value && (value < 1 || value > StageTimeoutResolver.MaxArchiveTimeoutSeconds))
        {
            refusal =
                $"--archive-timeout {value} is outside the allowed 1 through {StageTimeoutResolver.MaxArchiveTimeoutSeconds} whole seconds.";
            return false;
        }

        refusal = null;
        return true;
    }
}