// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class OutroEvidenceCapTests
{
    [Fact]
    public void ResolveMatchedCreditsEnd_prefers_chromaprint_when_chapter_runs_to_preview()
    {
        var chroma = new TimeRangeSeconds(1278, 1366);
        var chapter = new TimeRangeSeconds(1278, 1440);
        var matched = OutroEndPolicy.ResolveMatchedCreditsEnd(chroma, chapter, chapter);
        Assert.Equal(1366, matched, 1);
    }

    [Fact]
    public void CombineChromaprintAndBlackFrame_does_not_extend_end_past_chromaprint_cap()
    {
        var chroma = new TimeRangeSeconds(1278, 1366);
        var black = new TimeRangeSeconds(1270, 1440);
        var merged = CreditsSegmentMerge.CombineChromaprintAndBlackFrame(chroma, black);
        Assert.Equal(1376, merged.End, 1);
    }

    [Fact]
    public void Duration_only_consensus_trims_intro_end_overshoot()
    {
        var options = new FingerprintComparisonOptions();
        var model = new IntroConsensusModel(true, 63, 0, 3, 3);
        var longEnd = new TimeRangeSeconds(43, 112);
        var trimmed = SeasonCandidateConsistency.ApplyIntroConsensus(
            longEnd,
            new[] { longEnd },
            model,
            selectedVoteCount: 2,
            options);
        Assert.True(trimmed.Valid);
        Assert.InRange(trimmed.End, 105, 107);
    }
}