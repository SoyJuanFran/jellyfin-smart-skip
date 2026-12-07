// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class CreditsFingerprintTimingTests
{
    [Fact]
    public void ToAbsoluteCreditsRange_adds_window_start_and_uses_runtime_as_end()
    {
        var windowStart = 3300.0;
        var relative = new TimeRangeSeconds(12.5, 180.0);
        var absolute = CreditsFingerprintTiming.ToAbsoluteCreditsRange(windowStart, relative, 3600.0);
        Assert.True(absolute.Valid);
        Assert.Equal(3312.5, absolute.Start, 3);
        Assert.Equal(3600.0, absolute.End);
    }

    [Fact]
    public void CreditsWindowStart_is_runtime_minus_window()
    {
        Assert.Equal(2700, CreditsFingerprintTiming.CreditsWindowStart(3000, 300));
        Assert.Equal(0, CreditsFingerprintTiming.CreditsWindowStart(120, 300));
    }
}