// SPDX-FileCopyrightText: 2026 rlauuzo
// SPDX-FileCopyrightText: 2026 AbandonedCart
// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

/// <summary>
/// Shared black-frame threshold normalization helpers (from Intro Skipper).
/// </summary>
public static class BlackFrameThresholdHelper
{
    private const int MaximumFloor = 30;

    public static (int Minimum, int SceneChange) NormalizeThreshold(
        IReadOnlyList<BlackFrame> frames,
        int minimumPercentage)
    {
        ArgumentOutOfRangeException.ThrowIfZero(frames.Count, nameof(frames));

        var counts = new int[MaximumFloor + 1];
        foreach (var frame in frames)
        {
            counts[Math.Clamp(frame.Percentage, 0, MaximumFloor)]++;
        }

        var remaining = Math.Clamp((int)(frames.Count * 0.01), 0, frames.Count - 1);
        var floor = 0;
        while (remaining >= counts[floor])
        {
            remaining -= counts[floor];
            floor++;
        }

        var minimum = (minimumPercentage * (100 - floor) / 100) + floor;
        var sceneChange = (95 * (100 - floor) / 100) + floor;
        return (minimum, sceneChange);
    }
}