// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class BlackFrameOnlyCreditsFilterTests
{
    [Fact]
    public void Rejects_long_black_frame_only_outro()
    {
        var black = new TimeRangeSeconds(1200, 1400);
        Assert.False(BlackFrameOnlyCreditsFilter.IsPlausible(black, 2000, 90, 1300, episodeHasChromaprintCredits: false));
    }

    [Fact]
    public void Rejects_black_only_when_duration_exceeds_season_median_by_sixty_percent()
    {
        var black = new TimeRangeSeconds(1200, 1350);
        Assert.False(BlackFrameOnlyCreditsFilter.IsPlausible(black, 2000, 90, 1300, episodeHasChromaprintCredits: false));
    }

    [Fact]
    public void Accepts_plausible_tail_black_roll()
    {
        var black = new TimeRangeSeconds(1700, 1780);
        Assert.True(BlackFrameOnlyCreditsFilter.IsPlausible(black, 1800, 90, 1720, episodeHasChromaprintCredits: false));
    }

    [Fact]
    public void Rejects_black_only_when_start_far_before_season_median_at_preview()
    {
        var black = new TimeRangeSeconds(1034, 1175);
        Assert.False(BlackFrameOnlyCreditsFilter.IsPlausible(
            black,
            1205,
            90,
            1150,
            episodeHasChromaprintCredits: false,
            previewChapterStartSeconds: 1175,
            seasonMedianCreditsSegmentDurationSeconds: 24));
    }
}