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
    public void CreditsSegmentMerge_extends_start_with_black_run()
    {
        var chroma = new TimeRangeSeconds(2317, 2415);
        var black = new TimeRangeSeconds(2225, 2414);
        var merged = CreditsSegmentMerge.CombineChromaprintAndBlackFrame(chroma, black);
        Assert.Equal(2225, merged.Start, 1);
        Assert.Equal(2415, merged.End, 1);
    }
}