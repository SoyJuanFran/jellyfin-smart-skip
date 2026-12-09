// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class ReferenceScoringTests
{
    [Fact]
    public void IsHarmfulOutro_when_extended_into_gap_beyond_is_end()
    {
        Assert.True(ReferenceScoring.IsHarmfulOutro(1278, 1440, 1278, 1366, ourPreviewStart: 1440, isPreviewStart: null, 1450));
    }

    [Fact]
    public void IsHarmfulOutro_false_when_ends_within_five_seconds_of_is()
    {
        Assert.False(ReferenceScoring.IsHarmfulOutro(1278, 1370, 1278, 1366, null, null, 1450));
    }

    [Fact]
    public void EnforceIntroConsensus_rejects_opening_that_misses_season_window()
    {
        var options = new Jellyfin.Plugin.SmartSkip.Analysis.FingerprintComparisonOptions();
        var intro = new Jellyfin.Plugin.SmartSkip.Models.TimeRangeSeconds(0, 87);
        var candidates = new[] { intro };

        var enforced = SeasonCandidateConsistency.EnforceIntroConsensus(
            intro,
            candidates,
            seasonMedianIntroStart: 104,
            seasonMedianIntroDuration: 55,
            options);

        Assert.True(enforced.Valid);
        Assert.InRange(enforced.Duration, 54, 56);
        var earlyOnly = new Jellyfin.Plugin.SmartSkip.Models.TimeRangeSeconds(50, 130);
        var kept = SeasonCandidateConsistency.EnforceIntroConsensus(
            earlyOnly,
            new[] { earlyOnly },
            104,
            55,
            options);
        Assert.True(kept.Valid);
    }
}