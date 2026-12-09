// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Configuration;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class ChapterSegmentAnalyzerTests
{
    [Fact]
    public void Matches_credits_and_clips_at_preview()
    {
        var analyzer = new ChapterSegmentAnalyzer(new PluginConfiguration());
        var chapters = new List<EpisodeChapter>
        {
            new() { Name = "Scene", StartSeconds = 0 },
            new() { Name = "Ending", StartSeconds = 1500 },
            new() { Name = "Next Episode", StartSeconds = 1530 },
        };
        var options = new FingerprintComparisonOptions();
        var credits = analyzer.ResolveCreditsFromChapters(chapters, 1540, options);
        Assert.NotNull(credits);
        Assert.True(credits!.Valid);
        Assert.Equal(1500, credits.Start);
        Assert.Equal(1530, credits.End);
    }

    [Fact]
    public void Matches_short_tail_credits_chapter()
    {
        var analyzer = new ChapterSegmentAnalyzer(new PluginConfiguration());
        var chapters = new List<EpisodeChapter>
        {
            new() { Name = "Scene 01", StartSeconds = 0 },
            new() { Name = "Credits", StartSeconds = 3344 },
        };
        var credits = analyzer.ResolveCreditsFromChapters(chapters, 3365, new FingerprintComparisonOptions());
        Assert.NotNull(credits);
        Assert.True(credits!.Valid);
        Assert.Equal(3344, credits.Start);
    }

    [Fact]
    public void CreditsSegmentMerge_extends_start_with_black_run_within_cap()
    {
        var chroma = new TimeRangeSeconds(100, 200);
        var black = new TimeRangeSeconds(85, 199);
        var merged = CreditsSegmentMerge.CombineChromaprintAndBlackFrame(chroma, black);
        Assert.Equal(95, merged.Start, 1);
        Assert.Equal(200, merged.End, 1);
    }

    [Fact]
    public void CreditsSegmentMerge_does_not_extend_when_black_lead_exceeds_cap()
    {
        var chroma = new TimeRangeSeconds(2317, 2415);
        var black = new TimeRangeSeconds(2225, 2414);
        var merged = CreditsSegmentMerge.CombineChromaprintAndBlackFrame(chroma, black);
        Assert.Equal(2317, merged.Start, 1);
        Assert.Equal(2415, merged.End, 1);
    }

    [Fact]
    public void CreditsSegmentMerge_allows_long_lead_when_density_is_uniform()
    {
        var chroma = new TimeRangeSeconds(2317, 2415);
        var black = new TimeRangeSeconds(2225, 2414);
        var merged = CreditsSegmentMerge.CombineChromaprintAndBlackFrame(chroma, black, blackLeadDensity: 0.95);
        Assert.Equal(2312, merged.Start, 1);
    }
}