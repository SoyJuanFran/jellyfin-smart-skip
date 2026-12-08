// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

/// <summary>
/// Converts credits chromaprint match times from a per-episode window to absolute file times.
/// </summary>
public static class CreditsFingerprintTiming
{
    public static double CreditsWindowStart(double runtimeSeconds, double creditsWindowSeconds) =>
        Math.Max(0, runtimeSeconds - creditsWindowSeconds);

    public static double CreditsWindowStart(double runtimeSeconds) =>
        CreditsWindowStart(runtimeSeconds, CreditsWindow.WindowSeconds(runtimeSeconds));

    public static TimeRangeSeconds ToAbsoluteCreditsRange(
        double creditsWindowStartSeconds,
        TimeRangeSeconds windowRelative,
        double episodeRuntimeSeconds)
    {
        if (!windowRelative.Valid || episodeRuntimeSeconds <= 0)
        {
            return new TimeRangeSeconds();
        }

        var start = creditsWindowStartSeconds + windowRelative.Start;
        if (start < 0)
        {
            start = 0;
        }

        if (start >= episodeRuntimeSeconds)
        {
            return new TimeRangeSeconds();
        }

        var end = creditsWindowStartSeconds + windowRelative.End;
        if (episodeRuntimeSeconds - end > CreditsAnalysisConstants.PostCreditsSceneThresholdSeconds)
        {
            return new TimeRangeSeconds(start, end);
        }

        return new TimeRangeSeconds(start, episodeRuntimeSeconds);
    }
}