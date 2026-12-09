// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class SeasonCandidateConsistencyTests
{
    [Fact]
    public void TrySelectCreditsClusterNearLength_finds_neighbourhood_matching_median_tail()
    {
        var options = new FingerprintComparisonOptions();
        const double runtime = 3800;
        const double consensusStart = 3437;
        var candidates = new[]
        {
            new TimeRangeSeconds(3435, 3510),
            new TimeRangeSeconds(3438, 3512),
            new TimeRangeSeconds(3437, 3508),
        };

        var alternate = SeasonCandidateConsistency.TrySelectCreditsClusterNearLength(
            candidates,
            runtime,
            runtime - consensusStart,
            20,
            options);

        Assert.True(alternate.Valid);
        Assert.InRange(alternate.Start, 3434, 3440);
    }

    [Fact]
    public void RefineCreditsSelection_switches_to_cluster_near_median_length()
    {
        var options = new FingerprintComparisonOptions();
        const double runtime = 3800;
        const double consensusStart = 3437;
        const double medianLength = runtime - consensusStart;
        var selected = new TimeRangeSeconds(3100, 3510);
        var candidates = new[]
        {
            selected,
            new TimeRangeSeconds(3435, 3510),
            new TimeRangeSeconds(3438, 3512),
            new TimeRangeSeconds(3437, 3508),
        };

        var refined = SeasonCandidateConsistency.RefineCreditsSelection(
            selected,
            1,
            candidates,
            runtime,
            medianLength,
            consensusStart,
            options);

        Assert.True(refined.Valid);
        Assert.InRange(refined.Start, 3434, 3440);
    }

    [Fact]
    public void TrimCreditsSegmentEnd_shortens_harmful_long_ed_to_season_median_duration()
    {
        var longEd = new TimeRangeSeconds(736, 1175);
        var trimmed = SeasonCandidateConsistency.TrimCreditsSegmentEnd(
            longEd,
            episodeRuntime: 1200,
            seasonMedianCreditsLength: 450,
            seasonMedianCreditsStart: 750,
            seasonMedianCreditsSegmentDuration: 63);

        Assert.True(trimmed.Valid);
        Assert.InRange(trimmed.Start, 735, 737);
        Assert.InRange(trimmed.End, 798, 800);
    }

    [Fact]
    public void TrimCreditsSegmentEnd_anchors_start_from_end_when_early_black_lead_overshoots_median_segment()
    {
        var earlyBlackRoll = new TimeRangeSeconds(3914, 4050);
        var trimmed = SeasonCandidateConsistency.TrimCreditsSegmentEnd(
            earlyBlackRoll,
            episodeRuntime: 4050,
            seasonMedianCreditsLength: 80,
            seasonMedianCreditsStart: 3700,
            seasonMedianCreditsSegmentDuration: 77);

        Assert.True(trimmed.Valid);
        Assert.InRange(trimmed.Start, 3972, 3974);
        Assert.InRange(trimmed.End, 4049, 4051);
    }

    [Fact]
    public void RefineCreditsSelection_drops_outlier_when_low_votes_and_no_alternate_cluster()
    {
        var options = new FingerprintComparisonOptions();
        const double runtime = 3800;
        const double medianLength = runtime - 3437;
        var selected = new TimeRangeSeconds(3100, 3510);
        var candidates = new[] { selected };

        var refined = SeasonCandidateConsistency.RefineCreditsSelection(
            selected,
            1,
            candidates,
            runtime,
            medianLength,
            null,
            options);

        Assert.False(refined.Valid);
    }

    [Fact]
    public void RefineCreditsSelection_keeps_outlier_with_enough_votes()
    {
        var options = new FingerprintComparisonOptions();
        const double runtime = 3800;
        const double medianLength = runtime - 3437;
        var selected = new TimeRangeSeconds(3100, 3510);
        var candidates = new[]
        {
            selected,
            new TimeRangeSeconds(3101, 3508),
            new TimeRangeSeconds(3099, 3512),
        };

        var refined = SeasonCandidateConsistency.RefineCreditsSelection(
            selected,
            3,
            candidates,
            runtime,
            medianLength,
            null,
            options);

        Assert.True(refined.Valid);
        Assert.InRange(refined.Start, 3098, 3102);
    }

    [Fact]
    public void RefineIntroSelection_prefers_cluster_near_median_duration()
    {
        var options = new FingerprintComparisonOptions();
        const double medianDuration = 90;
        var selected = new TimeRangeSeconds(0, 50);
        var candidates = new[]
        {
            selected,
            new TimeRangeSeconds(0, 88),
            new TimeRangeSeconds(0, 89),
            new TimeRangeSeconds(0, 91),
        };

        var refined = SeasonCandidateConsistency.RefineIntroSelection(
            selected,
            candidates,
            medianDuration,
            options);

        Assert.True(refined.Valid);
        Assert.InRange(refined.Duration, 85, 95);
    }
}