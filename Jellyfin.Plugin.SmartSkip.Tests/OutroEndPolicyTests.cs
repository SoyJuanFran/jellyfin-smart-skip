// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class OutroEndPolicyTests
{
    [Fact]
    public void Apply_does_not_extend_outro_end_to_preview_chapter()
    {
        var outro = new TimeRangeSeconds(1278, 1366);
        var clamped = OutroEndPolicy.Apply(outro, matchedCreditsEndSeconds: 1366, previewChapterStartSeconds: 1440, runtimeSeconds: 1450);

        Assert.Equal(1366, clamped.End, 1);
    }

    [Fact]
    public void ClipOutroEndAtPreview_shortens_when_end_past_preview()
    {
        var outro = new TimeRangeSeconds(1278, 1450);
        var clipped = CreditsSegmentMerge.ClipOutroEndAtPreview(outro, 1440, 1450);

        Assert.Equal(1440, clipped.End, 1);
    }

    [Fact]
    public void Apply_allows_short_tail_extension_to_file_end()
    {
        var outro = new TimeRangeSeconds(100, 1190);
        var clamped = OutroEndPolicy.Apply(outro, matchedCreditsEndSeconds: 1190, previewChapterStartSeconds: null, runtimeSeconds: 1200);

        Assert.Equal(1200, clamped.End, 1);
    }
}