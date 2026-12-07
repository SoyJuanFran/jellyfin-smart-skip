// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class BlackFrameThresholdHelperTests
{
    [Fact]
    public void NormalizeThreshold_adjusts_minimum()
    {
        var frames = Enumerable.Range(0, 100)
            .Select(i => new BlackFrame(i < 95 ? 90 : 20, i * 0.04, i + 1))
            .ToArray();
        var (minimum, sceneChange) = BlackFrameThresholdHelper.NormalizeThreshold(frames, 85);
        Assert.True(minimum >= 85);
        Assert.True(sceneChange >= minimum);
    }
}