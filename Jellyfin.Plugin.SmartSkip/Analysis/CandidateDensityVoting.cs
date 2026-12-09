// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

internal static class CandidateDensityVoting
{
    public const double StartToleranceSeconds = 3.0;
    public const double IntroEndToleranceSeconds = 3.0;

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1
            ? sorted[mid]
            : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    public static double LowerQuartile(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.OrderBy(v => v).ToList();
        var index = (sorted.Count - 1) * 0.25;
        var lower = (int)Math.Floor(index);
        var upper = (int)Math.Ceiling(index);
        if (lower == upper)
        {
            return sorted[lower];
        }

        var weight = index - lower;
        return sorted[lower] + (sorted[upper] - sorted[lower]) * weight;
    }

    public static bool MeetsMinimumVotes(int voteCount, int seasonEpisodeCountWithFingerprints)
    {
        if (voteCount < 1)
        {
            return false;
        }

        return seasonEpisodeCountWithFingerprints < 4 || voteCount >= 2;
    }

    public static int CountIntroVotes(IReadOnlyList<TimeRangeSeconds> valid, in TimeRangeSeconds anchor)
    {
        var count = 0;
        foreach (var other in valid)
        {
            if (Math.Abs(other.Start - anchor.Start) <= IntroEndToleranceSeconds
                && Math.Abs(other.End - anchor.End) <= IntroEndToleranceSeconds)
            {
                count++;
            }
        }

        return count;
    }

    public static int CountCreditsVotes(IReadOnlyList<TimeRangeSeconds> valid, in TimeRangeSeconds anchor)
    {
        var count = 0;
        foreach (var other in valid)
        {
            if (Math.Abs(other.Start - anchor.Start) <= StartToleranceSeconds)
            {
                count++;
            }
        }

        return count;
    }

    public static List<TimeRangeSeconds> IntroNeighborhood(IReadOnlyList<TimeRangeSeconds> valid, in TimeRangeSeconds anchor)
    {
        var list = new List<TimeRangeSeconds>();
        foreach (var other in valid)
        {
            if (Math.Abs(other.Start - anchor.Start) <= IntroEndToleranceSeconds
                && Math.Abs(other.End - anchor.End) <= IntroEndToleranceSeconds)
            {
                list.Add(other);
            }
        }

        return list;
    }

    public static List<TimeRangeSeconds> CreditsNeighborhood(IReadOnlyList<TimeRangeSeconds> valid, in TimeRangeSeconds anchor)
    {
        var list = new List<TimeRangeSeconds>();
        foreach (var other in valid)
        {
            if (Math.Abs(other.Start - anchor.Start) <= StartToleranceSeconds)
            {
                list.Add(other);
            }
        }

        return list;
    }

    public static TimeRangeSeconds MedianIntroRange(IReadOnlyList<TimeRangeSeconds> neighborhood)
    {
        var start = Median(neighborhood.Select(r => r.Start).ToList());
        var end = Median(neighborhood.Select(r => r.End).ToList());
        return new TimeRangeSeconds(start, end);
    }

    public static TimeRangeSeconds MedianCreditsRange(IReadOnlyList<TimeRangeSeconds> neighborhood)
    {
        var start = Median(neighborhood.Select(r => r.Start).ToList());
        var end = Median(neighborhood.Select(r => r.End).ToList());
        return new TimeRangeSeconds(start, end);
    }
}