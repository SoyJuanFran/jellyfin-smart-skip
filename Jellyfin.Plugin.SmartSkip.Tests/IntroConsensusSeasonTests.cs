// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class IntroConsensusSeasonTests
{
    [Fact]
    public void NarutoShippuden_s1e32_outlier_short_intro_rejected_by_enforce()
    {
        var options = new FingerprintComparisonOptions();
        const double medianStart = 203;
        const double medianDuration = 100;
        var outlier = new TimeRangeSeconds(39, 60);
        var typical = new TimeRangeSeconds(203, 303);
        var candidates = new[] { outlier, typical, new TimeRangeSeconds(205, 305), new TimeRangeSeconds(200, 300) };

        var enforced = SeasonCandidateConsistency.EnforceIntroConsensus(
            outlier,
            candidates,
            medianStart,
            medianDuration,
            options);

        Assert.True(enforced.Valid);
        Assert.InRange(enforced.Start, medianStart - 45, medianStart + 10);
        Assert.InRange(enforced.Duration, medianDuration - 10, medianDuration + 10);
    }

    [Fact]
    public void NarutoShippuden_typical_intro_survives_enforce_and_trim()
    {
        var options = new FingerprintComparisonOptions();
        const double medianStart = 203;
        const double medianDuration = 100;
        var typical = new TimeRangeSeconds(203, 303);
        var candidates = new[] { typical, new TimeRangeSeconds(205, 308) };

        var enforced = SeasonCandidateConsistency.EnforceIntroConsensus(
            typical,
            candidates,
            medianStart,
            medianDuration,
            options);
        var trimmed = SeasonCandidateConsistency.TrimIntroToConsensus(
            enforced,
            candidates,
            medianStart,
            medianDuration,
            options);

        Assert.True(trimmed.Valid);
        Assert.InRange(trimmed.End, 303, 308);
    }

    [Fact]
    public void OnePiece_s28_early_outlier_0_87_rejected_when_consensus_104_159()
    {
        var options = new FingerprintComparisonOptions();
        const double medianStart = 104;
        const double medianDuration = 55;
        var outlier = new TimeRangeSeconds(0, 87);
        var aligned = new TimeRangeSeconds(104, 159);
        var candidates = new[] { outlier, aligned, new TimeRangeSeconds(105, 158), new TimeRangeSeconds(0, 54) };

        var enforced = SeasonCandidateConsistency.EnforceIntroConsensus(
            outlier,
            candidates,
            medianStart,
            medianDuration,
            options);

        Assert.True(enforced.Valid);
        Assert.True(enforced.End >= medianStart - 15);
        Assert.InRange(enforced.End, medianStart + medianDuration - 5, medianStart + medianDuration + 5);
        var shortOpen = new TimeRangeSeconds(104, 159);
        var kept = SeasonCandidateConsistency.TrimIntroToConsensus(
            shortOpen,
            candidates,
            medianStart,
            medianDuration,
            options);
        Assert.True(kept.Valid);
        Assert.InRange(kept.End, 159, 165);
    }
}