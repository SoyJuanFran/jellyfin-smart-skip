// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class BlackLeadDensity
{
    public const double SampleIntervalSeconds = 0.5;

    public const double MaximumDarkGapSeconds = 2.0;

    public static double? ComputeSustainedDensity(
        IReadOnlyList<BlackFrame> samples,
        double scanDurationSeconds,
        int minimumBlackPercentage)
    {
        if (scanDurationSeconds < 3 || samples.Count == 0)
        {
            return null;
        }

        var ordered = samples.OrderBy(frame => frame.Time).ToList();
        if (ordered.Count < 2)
        {
            return null;
        }

        var blackSamples = ordered.Count(frame => frame.Percentage >= minimumBlackPercentage);
        var density = (double)blackSamples / ordered.Count;

        var maxDarkRun = 0.0;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Percentage < minimumBlackPercentage)
            {
                continue;
            }

            var runStart = ordered[i].Time;
            var j = i;
            while (j + 1 < ordered.Count && ordered[j + 1].Percentage < minimumBlackPercentage)
            {
                j++;
            }

            if (j + 1 < ordered.Count)
            {
                var gap = ordered[j + 1].Time - ordered[j].Time;
                if (gap > maxDarkRun)
                {
                    maxDarkRun = gap;
                }
            }

            i = j;
        }

        if (maxDarkRun > MaximumDarkGapSeconds)
        {
            return Math.Min(density, CreditsSegmentMerge.UniformBlackLeadDensityThreshold - 0.01);
        }

        return density;
    }
}