// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class SeasonCandidateConsistency
{
    private const double CreditsLengthOvershootSeconds = 45.0;
    private const double CreditsAlternateLengthToleranceSeconds = 20.0;
    private const double CreditsLateStartMedianThresholdSeconds = 40.0;
    private const double CreditsAlternateStartToleranceSeconds = 30.0;
    private const double IntroLengthUndershootSeconds = 20.0;
    private const double IntroAlternateDurationToleranceSeconds = 5.0;
    private const double IntroConsensusStartSlackSeconds = 45.0;
    private const double IntroConsensusEndOvershootSeconds = 5.0;
    private const double IntroConsensusOverlapSlackSeconds = 15.0;

    public static TimeRangeSeconds RefineCreditsSelection(
        TimeRangeSeconds selected,
        int voteCount,
        IReadOnlyList<TimeRangeSeconds> candidates,
        double episodeRuntime,
        double seasonMedianCreditsLength,
        double? seasonMedianCreditsStart,
        FingerprintComparisonOptions options)
    {
        if (!selected.Valid)
        {
            return selected;
        }

        var refined = selected;
        if (seasonMedianCreditsLength > 0)
        {
            var selectedLength = episodeRuntime - selected.Start;
            if (selectedLength > seasonMedianCreditsLength + CreditsLengthOvershootSeconds)
            {
                var alternate = TrySelectCreditsClusterNearLength(
                    candidates,
                    episodeRuntime,
                    seasonMedianCreditsLength,
                    CreditsAlternateLengthToleranceSeconds,
                    options);
                if (alternate.Valid)
                {
                    refined = alternate;
                }
                else if (voteCount < 3)
                {
                    return new TimeRangeSeconds();
                }
            }
        }

        if (seasonMedianCreditsStart is > 0
            && refined.Start > seasonMedianCreditsStart + CreditsLateStartMedianThresholdSeconds)
        {
            var lateBy = refined.Start - seasonMedianCreditsStart.Value;
            var startTolerance = Math.Max(CreditsAlternateStartToleranceSeconds, Math.Min(120, lateBy + 15));
            var earlier = TrySelectCreditsClusterNearStart(
                candidates,
                seasonMedianCreditsStart.Value,
                startTolerance,
                options);
            if (earlier.Valid && refined.Start - earlier.Start >= 10)
            {
                refined = earlier;
            }
        }

        return refined;
    }

    public static TimeRangeSeconds TrySelectCreditsClusterNearStart(
        IReadOnlyList<TimeRangeSeconds> candidates,
        double targetStartSeconds,
        double startToleranceSeconds,
        FingerprintComparisonOptions options)
    {
        var valid = candidates
            .Where(r => r.Valid
                && r.Duration >= options.MinimumCreditsDuration
                && r.Duration <= options.MaximumCreditsDuration
                && r.Start < targetStartSeconds + startToleranceSeconds)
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
            var distance = Math.Abs(median.Start - targetStartSeconds);
            if (distance > startToleranceSeconds)
            {
                continue;
            }

            if (distance < bestDistance - 0.01
                || (Math.Abs(distance - bestDistance) <= 0.01 && median.Start < (best?.Start ?? double.MaxValue)))
            {
                bestDistance = distance;
                best = median;
            }
        }

        return best ?? new TimeRangeSeconds();
    }

    public static TimeRangeSeconds TrimIntroToConsensus(
        TimeRangeSeconds intro,
        IReadOnlyList<TimeRangeSeconds> candidates,
        double? seasonMedianIntroStart,
        double? seasonMedianIntroDuration,
        FingerprintComparisonOptions options)
    {
        if (!intro.Valid
            || seasonMedianIntroStart is not double medianStart
            || seasonMedianIntroDuration is not double medianDuration
            || medianDuration <= 0)
        {
            return intro;
        }

        if (intro.End <= medianStart && intro.Start < medianStart - IntroConsensusStartSlackSeconds)
        {
            var alternate = TrySelectIntroClusterNearDuration(
                candidates,
                medianDuration,
                IntroAlternateDurationToleranceSeconds,
                options);
            if (alternate.Valid && alternate.End > medianStart)
            {
                intro = alternate;
            }
            else
            {
                return new TimeRangeSeconds();
            }
        }

        var consensusEnd = medianStart + medianDuration;
        var end = Math.Min(intro.End, consensusEnd + IntroConsensusEndOvershootSeconds);
        return end <= intro.Start ? new TimeRangeSeconds() : new TimeRangeSeconds(intro.Start, end);
    }

    public static TimeRangeSeconds EnforceIntroConsensus(
        TimeRangeSeconds intro,
        IReadOnlyList<TimeRangeSeconds> candidates,
        double? seasonMedianIntroStart,
        double? seasonMedianIntroDuration,
        FingerprintComparisonOptions options)
    {
        if (!intro.Valid
            || seasonMedianIntroStart is not double medianStart
            || seasonMedianIntroDuration is not double medianDuration
            || medianDuration <= 0)
        {
            return intro;
        }

        var consensusEnd = medianStart + medianDuration;
        if (intro.End < medianStart - IntroConsensusOverlapSlackSeconds)
        {
            var alternate = TrySelectIntroClusterNearDuration(
                candidates,
                medianDuration,
                IntroAlternateDurationToleranceSeconds,
                options);
            if (alternate.Valid && alternate.End >= medianStart - IntroConsensusOverlapSlackSeconds)
            {
                intro = alternate;
            }
            else
            {
                return new TimeRangeSeconds();
            }
        }

        if (intro.Start < medianStart - IntroConsensusStartSlackSeconds
            && intro.End < medianStart + IntroConsensusOverlapSlackSeconds)
        {
            return new TimeRangeSeconds();
        }

        var end = Math.Min(intro.End, consensusEnd + IntroConsensusEndOvershootSeconds);
        if (end <= intro.Start)
        {
            return new TimeRangeSeconds();
        }

        return new TimeRangeSeconds(intro.Start, end);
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