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

        var model = new IntroConsensusModel(false, medianDuration, medianStart, 3, 3);
        var enforced = SeasonCandidateConsistency.ApplyIntroConsensus(
            outlier,
            candidates,
            model,
            selectedVoteCount: 1,
            options);

        Assert.True(enforced.Valid);
        Assert.InRange(enforced.Start, medianStart - 3, medianStart + 10);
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

        var model = new IntroConsensusModel(false, medianDuration, medianStart, 3, 3);
        var trimmed = SeasonCandidateConsistency.ApplyIntroConsensus(
            typical,
            candidates,
            model,
            selectedVoteCount: 3,
            options);

        Assert.True(trimmed.Valid);
        Assert.InRange(trimmed.End, 303, 308);
    }

    [Fact]
    public void Duration_only_consensus_preserves_intros_at_different_starts()
    {
        var options = new FingerprintComparisonOptions();
        var pass1 = new[]
        {
            new TimeRangeSeconds(165, 228),
            new TimeRangeSeconds(213, 276),
            new TimeRangeSeconds(115, 178),
        };
        var model = SeasonCandidateConsistency.TryComputeIntroConsensus(pass1);
        Assert.NotNull(model);
        Assert.True(model.Value.UseDurationOnly);

        var kept = SeasonCandidateConsistency.ApplyIntroConsensus(
            new TimeRangeSeconds(115, 178),
            pass1,
            model!.Value,
            selectedVoteCount: 2,
            options);

        Assert.True(kept.Valid);
        Assert.InRange(kept.Start, 114, 116);
        Assert.InRange(kept.End, 177, 179);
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

        var model = new IntroConsensusModel(false, medianDuration, medianStart, 3, 3);
        var enforced = SeasonCandidateConsistency.ApplyIntroConsensus(
            outlier,
            candidates,
            model,
            selectedVoteCount: 1,
            options);

        Assert.True(enforced.Valid);
        Assert.True(enforced.End >= medianStart - 3);
        Assert.InRange(enforced.End, medianStart + medianDuration - 5, medianStart + medianDuration + 5);
        var shortOpen = new TimeRangeSeconds(104, 159);
        var kept = SeasonCandidateConsistency.ApplyIntroConsensus(
            shortOpen,
            candidates,
            model,
            selectedVoteCount: 3,
            options);
        Assert.True(kept.Valid);
        Assert.InRange(kept.End, 159, 165);
    }

    [Fact]
    public void Duration_only_start_bucket_trims_via_lower_quartile_duration_among_aligned_starts()
    {
        var options = new FingerprintComparisonOptions();
        var pass1 = new[]
        {
            new TimeRangeSeconds(20, 112.7),
            new TimeRangeSeconds(20, 112.5),
            new TimeRangeSeconds(19.8, 112.6),
            new TimeRangeSeconds(21, 106.8),
            new TimeRangeSeconds(20, 107.0),
        };
        var model = SeasonCandidateConsistency.TryComputeIntroConsensus(pass1);
        Assert.NotNull(model);
        var longIntro = new TimeRangeSeconds(19.8, 112.7);
        var trimmed = SeasonCandidateConsistency.ApplyIntroConsensus(
            longIntro,
            new[] { longIntro },
            model!.Value,
            selectedVoteCount: 3,
            options,
            pass1);

        Assert.True(trimmed.Valid);
        Assert.InRange(trimmed.End, 105.5, 108.5);
    }

    [Fact]
    public void Chapter_style_intro_without_fingerprint_candidates_is_never_dropped()
    {
        var options = new FingerprintComparisonOptions();
        var pass1 = new[]
        {
            new TimeRangeSeconds(200, 300),
            new TimeRangeSeconds(202, 302),
            new TimeRangeSeconds(198, 298),
        };
        var model = SeasonCandidateConsistency.TryComputeIntroConsensus(pass1);
        Assert.NotNull(model);
        var chapterIntro = new TimeRangeSeconds(5, 95);
        var kept = SeasonCandidateConsistency.ApplyIntroConsensus(
            chapterIntro,
            [],
            model!.Value,
            selectedVoteCount: 0,
            options,
            pass1);

        Assert.True(kept.Valid);
        Assert.InRange(kept.Start, 4.5, 5.5);
    }

    [Fact]
    public void Sailor_Moon_style_shared_overshoot_trimmed_via_season_lower_quartile_end()
    {
        var options = new FingerprintComparisonOptions();
        var pass1 = new[]
        {
            new TimeRangeSeconds(48, 112.7),
            new TimeRangeSeconds(48, 112.5),
            new TimeRangeSeconds(48, 112.6),
            new TimeRangeSeconds(49, 106.8),
            new TimeRangeSeconds(48, 107.0),
        };
        var model = SeasonCandidateConsistency.TryComputeIntroConsensus(pass1);
        Assert.NotNull(model);
        var longIntro = new TimeRangeSeconds(48, 112.7);
        var candidates = new[]
        {
            longIntro,
            new TimeRangeSeconds(48, 112.5),
            new TimeRangeSeconds(48, 107.0),
        };
        var trimmed = SeasonCandidateConsistency.ApplyIntroConsensus(
            longIntro,
            candidates,
            model!.Value,
            selectedVoteCount: 3,
            options,
            pass1);

        Assert.True(trimmed.Valid);
        Assert.InRange(trimmed.End, 105.5, 108.5);
    }
}