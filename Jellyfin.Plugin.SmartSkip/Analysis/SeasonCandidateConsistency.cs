// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class SeasonCandidateConsistency
{
    private const double CreditsLengthOvershootSeconds = 45.0;
    private const double CreditsAlternateLengthToleranceSeconds = 20.0;
    private const double IntroLengthUndershootSeconds = 20.0;
    private const double IntroAlternateDurationToleranceSeconds = 5.0;

    public static TimeRangeSeconds RefineCreditsSelection(
        TimeRangeSeconds selected,
        int voteCount,
        IReadOnlyList<TimeRangeSeconds> candidates,
        double episodeRuntime,
        double seasonMedianCreditsLength,
        FingerprintComparisonOptions options)
    {
        if (!selected.Valid || seasonMedianCreditsLength <= 0)
        {
            return selected;
        }

        var selectedLength = episodeRuntime - selected.Start;
        if (selectedLength <= seasonMedianCreditsLength + CreditsLengthOvershootSeconds)
        {
            return selected;
        }

        var alternate = TrySelectCreditsClusterNearLength(
            candidates,
            episodeRuntime,
            seasonMedianCreditsLength,
            CreditsAlternateLengthToleranceSeconds,
            options);
        if (alternate.Valid)
        {
            return alternate;
        }

        return voteCount >= 3 ? selected : new TimeRangeSeconds();
    }

    public static TimeRangeSeconds RefineIntroSelection(
        TimeRangeSeconds selected,
        IReadOnlyList<TimeRangeSeconds> candidates,
        double seasonMedianIntroDuration,
        FingerprintComparisonOptions options)
    {
        if (!selected.Valid || seasonMedianIntroDuration <= 0)
        {
            return selected;
        }

        if (selected.Duration >= seasonMedianIntroDuration - IntroLengthUndershootSeconds)
        {
            return selected;
        }

        var alternate = TrySelectIntroClusterNearDuration(
            candidates,
            seasonMedianIntroDuration,
            IntroAlternateDurationToleranceSeconds,
            options);
        return alternate.Valid ? alternate : selected;
    }

    public static TimeRangeSeconds TrySelectCreditsClusterNearLength(
        IReadOnlyList<TimeRangeSeconds> candidates,
        double episodeRuntime,
        double targetCreditsLength,
        double lengthToleranceSeconds,
        FingerprintComparisonOptions options)
    {
        var valid = candidates
            .Where(r => r.Valid
                && r.Duration >= options.MinimumCreditsDuration
                && r.Duration <= options.MaximumCreditsDuration
                && r.Start < episodeRuntime)
            .ToList();
        if (valid.Count == 0)
        {
            return new TimeRangeSeconds();
        }

        TimeRangeSeconds? best = null;
        var bestDistance = double.MaxValue;
        foreach (var anchor in valid)
        {
            var neighborhood = CandidateDensityVoting.CreditsNeighborhood(valid, anchor);
            var median = CandidateDensityVoting.MedianCreditsRange(neighborhood);
            var length = episodeRuntime - median.Start;
            var distance = Math.Abs(length - targetCreditsLength);
            if (distance > lengthToleranceSeconds)
            {
                continue;
            }

            if (distance < bestDistance - 0.01
                || (Math.Abs(distance - bestDistance) <= 0.01 && median.Duration < (best?.Duration ?? double.MaxValue)))
            {
                bestDistance = distance;
                best = median;
            }
        }

        return best ?? new TimeRangeSeconds();
    }

    public static TimeRangeSeconds TrySelectIntroClusterNearDuration(
        IReadOnlyList<TimeRangeSeconds> candidates,
        double targetDuration,
        double durationToleranceSeconds,
        FingerprintComparisonOptions options)
    {
        var valid = candidates
            .Where(r => r.Valid
                && r.Duration >= options.MinimumIntroDuration
                && r.Duration <= options.MaximumIntroDuration)
            .ToList();
        if (valid.Count == 0)
        {
            return new TimeRangeSeconds();
        }

        TimeRangeSeconds? best = null;
        var bestDistance = double.MaxValue;
        foreach (var anchor in valid)
        {
            var neighborhood = CandidateDensityVoting.IntroNeighborhood(valid, anchor);
            var median = CandidateDensityVoting.MedianIntroRange(neighborhood);
            var distance = Math.Abs(median.Duration - targetDuration);
            if (distance > durationToleranceSeconds)
            {
                continue;
            }

            if (distance < bestDistance - 0.01
                || (Math.Abs(distance - bestDistance) <= 0.01 && median.Duration > (best?.Duration ?? 0)))
            {
                bestDistance = distance;
                best = median;
            }
        }

        return best ?? new TimeRangeSeconds();
    }
}