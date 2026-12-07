// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.FFmpeg;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class FfmpegOutputParserTests
{
    [Fact]
    public void ParseBlackFrames_reads_synthetic_lines()
    {
        const string raw = """
            [blackframe @ 0x0] frame:1 pblack:99 pts:43 t:0.043000 type:B last_keyframe:0
            [blackframe @ 0x0] frame:2 pblack:42 pts:85 t:1.250000 type:B last_keyframe:0
            """;

        var frames = FfmpegOutputParser.ParseBlackFrames(raw);
        Assert.Equal(2, frames.Length);
        Assert.Equal(99, frames[0].Percentage);
        Assert.Equal(0.043, frames[0].Time, 3);
        Assert.Equal(1, frames[0].Frame);
    }
}