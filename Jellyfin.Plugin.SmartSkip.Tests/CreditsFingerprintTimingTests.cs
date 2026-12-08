// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class CreditsFingerprintTimingTests
{
    [Fact]
    public void ToAbsoluteCreditsRange_keeps_match_end_when_post_credit_tail_exceeds_threshold()
    {
        var windowStart = 2100.0;
        var relative = new TimeRangeSeconds(12.5, 280.0);
        var absolute = CreditsFingerprintTiming.ToAbsoluteCreditsRange(windowStart, relative, 3000.0);
        Assert.True(absolute.Valid);
        Assert.Equal(2112.5, absolute.Start, 3);
        Assert.Equal(2380.0, absolute.End, 3);
    }

    [Fact]
    public void ToAbsoluteCreditsRange_keeps_match_end_when_tail_is_short()
    {
        var windowStart = 3300.0;
        var relative = new TimeRangeSeconds(12.5, 298.0);
        var absolute = CreditsFingerprintTiming.ToAbsoluteCreditsRange(windowStart, relative, 3600.0);
        Assert.True(absolute.Valid);
        Assert.Equal(3312.5, absolute.Start, 3);
        Assert.Equal(3598.0, absolute.End, 3);
    }

    [Fact]
    public void CreditsWindowStart_is_runtime_minus_window()
    {
        Assert.Equal(2550, CreditsFingerprintTiming.CreditsWindowStart(3000, 450));
        Assert.Equal(0, CreditsFingerprintTiming.CreditsWindowStart(120, 450));
    }
}