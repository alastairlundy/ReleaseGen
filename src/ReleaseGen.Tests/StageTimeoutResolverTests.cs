namespace ReleaseGen.Tests;

using CliInvoke.Core;
using ReleaseGenLib;

/// <summary>
/// The Stage timeout resolver's precedence contract, tested as pure logic: the command-line
/// override beats the Manifest, the Manifest beats the Stage's code default, and only an
/// explicitly declared zero on the winning channel yields an unbounded policy. These tests
/// would fail against a resolver that used a different order, treated an absent key as zero,
/// or fell back to no bound.
/// </summary>
public class StageTimeoutResolverTests
{
    [Test]
    public async Task Argument_override_beats_the_manifest_value_and_the_default()
    {
        ProcessExitConfiguration overridden = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Build,
            manifestTimeoutSeconds: 60,
            overrideTimeoutSeconds: 120);

        await Assert.That(overridden.TimeoutPolicy.Enabled).IsTrue();
        await Assert.That(overridden.TimeoutPolicy.TimeoutThreshold.TotalSeconds).IsEqualTo(120d);

        // An absent Manifest key cannot change the winner: the argument still wins.
        ProcessExitConfiguration argumentOnly = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Build,
            manifestTimeoutSeconds: null,
            overrideTimeoutSeconds: 120);

        await Assert.That(argumentOnly.TimeoutPolicy.TimeoutThreshold.TotalSeconds).IsEqualTo(120d);
    }

    [Test]
    public async Task Manifest_value_beats_the_stage_default()
    {
        ProcessExitConfiguration resolved = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Test,
            manifestTimeoutSeconds: 45,
            overrideTimeoutSeconds: null);

        await Assert.That(resolved.TimeoutPolicy.Enabled).IsTrue();
        await Assert.That(resolved.TimeoutPolicy.TimeoutThreshold.TotalSeconds).IsEqualTo(45d);
    }

    [Test]
    public async Task Absent_manifest_key_and_argument_fall_to_the_stage_default()
    {
        foreach (StageTimeoutResolver.StageKind stage in Enum.GetValues<StageTimeoutResolver.StageKind>())
        {
            ProcessExitConfiguration resolved = StageTimeoutResolver.Resolve(stage, null, null);

            await Assert.That(resolved.TimeoutPolicy.Enabled).IsTrue();
            await Assert.That(resolved.TimeoutPolicy.TimeoutThreshold.TotalSeconds)
                .IsEqualTo((double)StageTimeoutResolver.DefaultTimeoutSeconds(stage));
        }

        // The defaults themselves stay bounded and Stage-specific.
        await Assert.That(StageTimeoutResolver.DefaultTimeoutSeconds(StageTimeoutResolver.StageKind.Build)).IsEqualTo(600);
        await Assert.That(StageTimeoutResolver.DefaultTimeoutSeconds(StageTimeoutResolver.StageKind.Test)).IsEqualTo(600);
        await Assert.That(StageTimeoutResolver.DefaultTimeoutSeconds(StageTimeoutResolver.StageKind.Packaging)).IsEqualTo(300);
        await Assert.That(StageTimeoutResolver.DefaultTimeoutSeconds(StageTimeoutResolver.StageKind.Publish)).IsEqualTo(300);
    }

    [Test]
    public async Task Explicit_zero_on_the_argument_resolves_to_the_none_policy()
    {
        ProcessExitConfiguration resolved = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Build,
            manifestTimeoutSeconds: 90,
            overrideTimeoutSeconds: 0);

        await Assert.That(resolved.TimeoutPolicy.Enabled).IsFalse();
        await Assert.That(StageTimeoutResolver.FormatBound(resolved)).IsEqualTo("none");
    }

    [Test]
    public async Task Explicit_zero_on_the_manifest_resolves_to_the_none_policy()
    {
        ProcessExitConfiguration resolved = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Publish,
            manifestTimeoutSeconds: 0,
            overrideTimeoutSeconds: null);

        await Assert.That(resolved.TimeoutPolicy.Enabled).IsFalse();
        await Assert.That(StageTimeoutResolver.FormatBound(resolved)).IsEqualTo("none");
    }

    [Test]
    public async Task Only_the_winning_channel_is_validated()
    {
        // A lower-priority value that loses to a valid override is never used, so it cannot
        // fail the resolution. The winner's own negative value is still refused.
        ProcessExitConfiguration resolved = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Build,
            manifestTimeoutSeconds: -1,
            overrideTimeoutSeconds: 30);

        await Assert.That(resolved.TimeoutPolicy.TimeoutThreshold.TotalSeconds).IsEqualTo(30d);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Task.Run(() =>
            StageTimeoutResolver.Resolve(
                StageTimeoutResolver.StageKind.Build,
                manifestTimeoutSeconds: -1,
                overrideTimeoutSeconds: null)));
    }

    [Test]
    public async Task An_override_above_the_shared_cap_is_refused_before_a_child_starts()
    {
        // The resolver cap is the Manifest's declared-value cap, so neither channel can set a
        // bound the other would refuse.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Task.Run(() =>
            StageTimeoutResolver.Resolve(
                StageTimeoutResolver.StageKind.Build,
                manifestTimeoutSeconds: null,
                overrideTimeoutSeconds: StageTimeoutResolver.MaxStageTimeoutSeconds + 1)));

        // The largest accepted bound still resolves with its full value.
        ProcessExitConfiguration largest = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Build,
            manifestTimeoutSeconds: null,
            overrideTimeoutSeconds: StageTimeoutResolver.MaxStageTimeoutSeconds);

        await Assert.That(largest.TimeoutPolicy.TimeoutThreshold.TotalSeconds)
            .IsEqualTo((double)StageTimeoutResolver.MaxStageTimeoutSeconds);
    }

    [Test]
    public async Task The_resolved_configuration_propagates_timer_driven_exceptions()
    {
        // CliInvoke otherwise returns a canceled result for a fired timer, which a Stage
        // boundary cannot tell apart from a user cancellation.
        ProcessExitConfiguration resolved = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Build,
            manifestTimeoutSeconds: 30,
            overrideTimeoutSeconds: null);

        await Assert.That(resolved.CancellationThrowsException).IsTrue();
    }

    [Test]
    public async Task Archive_timeout_defaults_to_six_hundred_seconds()
    {
        ProcessExitConfiguration resolved = StageTimeoutResolver.ResolveArchive(null, null);

        await Assert.That(resolved.TimeoutPolicy.Enabled).IsTrue();
        await Assert.That(resolved.TimeoutPolicy.TimeoutThreshold.TotalSeconds).IsEqualTo(600d);
        await Assert.That(StageTimeoutResolver.FormatBound(resolved)).IsEqualTo("600s");
    }

    [Test]
    public async Task Archive_override_beats_the_manifest_value()
    {
        ProcessExitConfiguration resolved = StageTimeoutResolver.ResolveArchive(900, 1200);

        await Assert.That(resolved.TimeoutPolicy.TimeoutThreshold.TotalSeconds).IsEqualTo(1200d);
    }

    [Test]
    public async Task Archive_timeout_is_always_bounded_within_one_hour()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Task.Run(() =>
            StageTimeoutResolver.ResolveArchive(null, StageTimeoutResolver.MaxArchiveTimeoutSeconds + 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Task.Run(() =>
            StageTimeoutResolver.ResolveArchive(0, null)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Task.Run(() =>
            StageTimeoutResolver.ResolveArchive(null, -1)));

        // The largest legal value still resolves with its full value.
        ProcessExitConfiguration largest = StageTimeoutResolver.ResolveArchive(
            null, StageTimeoutResolver.MaxArchiveTimeoutSeconds);

        await Assert.That(largest.TimeoutPolicy.TimeoutThreshold.TotalSeconds).IsEqualTo(3600d);
    }

    [Test]
    public async Task Format_bound_names_the_resolved_seconds()
    {
        ProcessExitConfiguration resolved = StageTimeoutResolver.Resolve(
            StageTimeoutResolver.StageKind.Packaging,
            manifestTimeoutSeconds: 20,
            overrideTimeoutSeconds: null);

        await Assert.That(StageTimeoutResolver.FormatBound(resolved)).IsEqualTo("20s");
    }
}
