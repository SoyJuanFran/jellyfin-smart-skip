// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using SmartSkip.Cli;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class CliFfmpegTimeoutTests
{
    [Theory]
    [InlineData(30)]
    [InlineData(600)]
    [InlineData(200)]
    public void ComputeCallTimeout_scales_and_clamps(double durationSeconds)
    {
        var timeout = CliFfmpegService.ComputeCallTimeout(durationSeconds);
        Assert.True(timeout.TotalSeconds >= 90);
        Assert.True(timeout.TotalSeconds <= 360);
        if (durationSeconds <= 30)
        {
            Assert.Equal(90, timeout.TotalSeconds);
        }

        if (durationSeconds >= 600)
        {
            Assert.Equal(360, timeout.TotalSeconds);
        }
    }
}