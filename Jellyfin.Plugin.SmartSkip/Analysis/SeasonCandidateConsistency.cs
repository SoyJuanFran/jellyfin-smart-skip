// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public readonly record struct IntroConsensusModel(
    bool UseDurationOnly,
    double MedianDuration,
    double MedianStart,
    int AgreeingEpisodeCount,
    int ConsensusVoteCount);

public static class SeasonCandidateConsistency
{
    private const double CreditsLengthOvershootSeconds = 45.0;
    private const double CreditsAlternateLengthToleranceSeconds = 20.0;
    private const double CreditsLateStartMedianThresholdSeconds = 40.0;
    private const double CreditsAlternateStartToleranceSeconds = 30.0;
    private const double IntroLengthUndershootSeconds = 20.0;
    private const double IntroAlternateDurationToleranceSeconds = 5.0;
    private const double IntroConsensusAgreementSeconds = 3.0;
    private const double IntroConsensusStartSpreadForDurationOnlySeconds = 6.0;
    private const double IntroConsensusEndTrimOvershootSeconds = 3.0;
    private const double IntroConsensusMaxDurationMultiplier = 1.4;
    private const double CreditsSegmentEndTrimOvershootSeconds = 5.0;
    private const double CreditsSegmentDurationMaxMultiplier = 1.35;
    private const double CreditsAtFileTailToleranceSeconds = 12.0;
    private const double IntroMedianEndSnapWindowSeconds = 8.0;
    private const double IntroMedianEndOvershootBeforeSnapSeconds = 5.0;

    /// <summary>
    /// Minimum seconds our intro end must extend past a peer/candidate end before trimming to that peer end.
    /// Matches the ~5s intro end disagreement margin used in reference scoring, but owned by analysis so
    /// detection stays independent of reference scoring thresholds.
    /// </summary>
    private const double IntroPeerEndTrimMinGapSeconds = 5.0;

    /// <inheritdoc cref="IntroPeerEndTrimMinGapSeconds"/>
    private const double CreditsStartVsSeasonMedianMinGapSeconds = 5.0;

    public static TimeRangeSeconds RefineCreditsSelection(
        TimeRangeSeconds selected,
        int voteCount,
        IReadOnlyList<TimeRangeSeconds> candidates,
        double episodeRuntime,
        double seasonMedianCreditsLength,
        double? seasonMedianCreditsStart,
        FingerprintComparisonOptions options,
        double? seasonMedianCreditsSegmentDuration = null)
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

        if (seasonMedianCreditsStart is > 0
            && refined.Start < seasonMedianCreditsStart - CreditsStartVsSeasonMedianMinGapSeconds)
        {
            var medianStart = seasonMedianCreditsStart.Value;
            var nearer = TrySelectCreditsClusterNearStart(
                candidates,
                medianStart,
                CreditsAlternateStartToleranceSeconds,
                options);
            if (nearer.Valid
                && nearer.Start >= medianStart - CreditsStartVsSeasonMedianMinGapSeconds
                && Math.Abs(nearer.Start - medianStart)
                    <= Math.Abs(refined.Start - medianStart))
            {
                refined = nearer;
            }
        }

        return TrimCreditsSegmentEnd(
            refined,
            episodeRuntime,
            seasonMedianCreditsLength,
            seasonMedianCreditsStart,
            seasonMedianCreditsSegmentDuration);
    }

    public static TimeRangeSeconds TrimCreditsSegmentEnd(
        TimeRangeSeconds credits,
        double episodeRuntime,
        double seasonMedianCreditsLength,
        double? seasonMedianCreditsStart,
        double? seasonMedianCreditsSegmentDuration = null)
    {
        if (!credits.Valid
            || seasonMedianCreditsSegmentDuration is not double medianSegDur
            || medianSegDur <= 0)
        {
            return credits;
        }

        if (seasonMedianCreditsStart is > 0
            && Math.Abs(credits.Start - seasonMedianCreditsStart.Value) > CreditsAlternateStartToleranceSeconds)
        {
            var durationFarFromMedian = credits.End - credits.Start;
            var overshootsAtTail = durationFarFromMedian > medianSegDur * CreditsSegmentDurationMaxMultiplier
                && credits.End >= episodeRuntime - CreditsAtFileTailToleranceSeconds;
            if (!overshootsAtTail)
            {
                return credits;
            }
        }

        var duration = credits.End - credits.Start;
        if (duration <= medianSegDur + CreditsSegmentEndTrimOvershootSeconds)
        {
            return credits;
        }

        var atFileTail = credits.End >= episodeRuntime - CreditsAtFileTailToleranceSeconds;
        var overshootsSegmentDuration = duration > medianSegDur * CreditsSegmentDurationMaxMultiplier;
        var overshootsTailLength = seasonMedianCreditsLength > 0
            && episodeRuntime - credits.Start > seasonMedianCreditsLength + CreditsLengthOvershootSeconds;

        if (overshootsSegmentDuration || overshootsTailLength)
        {
            if (atFileTail)
            {
                var anchoredStart = credits.End - medianSegDur;
                if (anchoredStart > credits.Start + 0.5)
                {
                    return new TimeRangeSeconds(anchoredStart, credits.End);
                }
            }

            return new TimeRangeSeconds(credits.Start, credits.Start + medianSegDur);
        }

        return credits;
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

    public static IntroConsensusModel? TryComputeIntroConsensus(IReadOnlyList<TimeRangeSeconds> pass1Intros)
    {
        var valid = pass1Intros.Where(range => range.Valid).ToList();
        if (valid.Count < 3)
        {
            return null;
        }

        List<TimeRangeSeconds> bestDurationCluster = [];
        var bestDurationCount = 0;
        foreach (var anchor in valid)
        {
            var cluster = valid
                .Where(range => Math.Abs(range.Duration - anchor.Duration) <= IntroConsensusAgreementSeconds)
                .ToList();
            if (cluster.Count > bestDurationCount)
            {
                bestDurationCount = cluster.Count;
                bestDurationCluster = cluster;
            }
        }

        if (bestDurationCount < 3)
        {
            return null;
        }

        var medianDuration = CandidateDensityVoting.Median(bestDurationCluster.Select(range => range.Duration).ToList());
        if (medianDuration <= 0)
        {
            return null;
        }

        var starts = bestDurationCluster.Select(range => range.Start).ToList();
        var startSpread = starts.Max() - starts.Min();
        var useDurationOnly = startSpread > IntroConsensusStartSpreadForDurationOnlySeconds;
        var medianStart = CandidateDensityVoting.Median(starts);
        var consensusVotes = bestDurationCount;

        if (!useDurationOnly)
        {
            var consensusEnd = medianStart + medianDuration;
            var positionCluster = bestDurationCluster
                .Where(range =>
                    Math.Abs(range.Start - medianStart) <= IntroConsensusAgreementSeconds
                    && range.End >= consensusEnd - IntroConsensusAgreementSeconds
                    && range.End <= consensusEnd + IntroConsensusAgreementSeconds)
                .ToList();
            if (positionCluster.Count >= 3)
            {
                medianStart = CandidateDensityVoting.Median(positionCluster.Select(range => range.Start).ToList());
                medianDuration = CandidateDensityVoting.Median(positionCluster.Select(range => range.Duration).ToList());
                consensusVotes = positionCluster.Count;
            }
            else
            {
                useDurationOnly = true;
            }
        }

        return new IntroConsensusModel(
            useDurationOnly,
            medianDuration,
            medianStart,
            bestDurationCount,
            consensusVotes);
    }

    public static TimeRangeSeconds ApplyIntroConsensus(
        TimeRangeSeconds intro,
        IReadOnlyList<TimeRangeSeconds> candidates,
        IntroConsensusModel consensus,
        int selectedVoteCount,
        FingerprintComparisonOptions options,
        IReadOnlyList<TimeRangeSeconds>? seasonPass1Intros = null)
    {
        if (!intro.Valid || consensus.MedianDuration <= 0)
        {
            return intro;
        }

        if (IntroMatchesConsensus(intro, consensus))
        {
            return TrimIntroOvershoots(intro, consensus, candidates, seasonPass1Intros);
        }

        if (consensus.AgreeingEpisodeCount < 3)
        {
            return intro;
        }

        var alternate = FindCandidateMatchingConsensus(candidates, consensus, options);
        if (alternate.Valid)
        {
            return TrimIntroOvershoots(alternate, consensus, candidates, seasonPass1Intros);
        }

        // Never drop without a consensus-overlapping replacement; trimming the end is enough.
        return TrimIntroOvershoots(intro, consensus, candidates, seasonPass1Intros);
    }

    public static TimeRangeSeconds TrimIntroToConsensus(
        TimeRangeSeconds intro,
        IReadOnlyList<TimeRangeSeconds> candidates,
        double? seasonMedianIntroStart,
        double? seasonMedianIntroDuration,
        FingerprintComparisonOptions options) =>
        intro;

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

        var model = new IntroConsensusModel(false, medianDuration, medianStart, 3, 3);
        var votes = CandidateDensityVoting.CountIntroVotes(
            candidates.Where(range => range.Valid).ToList(),
            intro);
        return ApplyIntroConsensus(intro, candidates, model, votes, options);
    }

    private static bool ShouldRejectIntroOutsideConsensus(TimeRangeSeconds intro, IntroConsensusModel consensus)
    {
        if (consensus.UseDurationOnly)
        {
            return Math.Abs(intro.Duration - consensus.MedianDuration) > IntroConsensusAgreementSeconds * 2;
        }

        var windowEnd = consensus.MedianStart + consensus.MedianDuration;
        return intro.End < consensus.MedianStart - IntroConsensusAgreementSeconds
            || intro.Start > windowEnd + IntroConsensusAgreementSeconds;
    }

    private static bool IntroMatchesConsensus(TimeRangeSeconds intro, IntroConsensusModel consensus)
    {
        if (consensus.UseDurationOnly)
        {
            return Math.Abs(intro.Duration - consensus.MedianDuration) <= IntroConsensusAgreementSeconds;
        }

        var windowEnd = consensus.MedianStart + consensus.MedianDuration;
        return intro.End > consensus.MedianStart - IntroConsensusAgreementSeconds
            && intro.Start < windowEnd + IntroConsensusAgreementSeconds;
    }

    private static TimeRangeSeconds TrimIntroOvershoots(
        TimeRangeSeconds intro,
        IntroConsensusModel consensus,
        IReadOnlyList<TimeRangeSeconds>? candidates = null,
        IReadOnlyList<TimeRangeSeconds>? seasonPass1Intros = null)
    {
        if (!intro.Valid)
        {
            return intro;
        }

        var start = intro.Start;
        var end = intro.End;
        var trimEndsWithConsensusStart = Math.Abs(start - consensus.MedianStart)
            <= IntroConsensusStartSpreadForDurationOnlySeconds;
        if (trimEndsWithConsensusStart
            && TryShortestAlignedCandidateEnd(start, candidates, IntroConsensusStartSpreadForDurationOnlySeconds)
                is double shortestCandidateEnd
            && end - shortestCandidateEnd >= 2.0)
        {
            end = shortestCandidateEnd;
        }

        if (candidates is { Count: > 0 })
        {
            var shorterEnds = candidates
                .Where(range => range.Valid
                    && Math.Abs(range.Start - start) <= IntroConsensusStartSpreadForDurationOnlySeconds
                    && range.End < end - 0.01)
                .Select(range => range.End)
                .ToList();
            if (shorterEnds.Count > 0)
            {
                var peerMinEnd = shorterEnds.Min();
                if (end - peerMinEnd >= IntroConsensusEndTrimOvershootSeconds
                    && peerMinEnd >= start + FingerprintComparisonOptions.DefaultMinimumIntroDuration)
                {
                    end = peerMinEnd;
                }
            }
        }

        if (seasonPass1Intros is { Count: > 0 })
        {
            var alignedPeerEnds = seasonPass1Intros
                .Where(range => range.Valid
                    && Math.Abs(range.Start - start) <= IntroConsensusStartSpreadForDurationOnlySeconds)
                .Select(range => range.End)
                .ToList();
            if (alignedPeerEnds.Count >= 2)
            {
                var peerLqEnd = CandidateDensityVoting.LowerQuartile(alignedPeerEnds);
                if (end - peerLqEnd >= IntroPeerEndTrimMinGapSeconds
                    && peerLqEnd >= start + FingerprintComparisonOptions.DefaultMinimumIntroDuration)
                {
                    end = peerLqEnd;
                }
            }
        }

        var consistentShortEnd = TryConsistentShortIntroEnd(start, candidates, seasonPass1Intros);
        if (consistentShortEnd is double peerEnd
            && end - peerEnd >= IntroPeerEndTrimMinGapSeconds)
        {
            end = peerEnd;
        }

        if (seasonPass1Intros is { Count: > 0 })
        {
            var alignedDurations = seasonPass1Intros
                .Where(range => range.Valid
                    && Math.Abs(range.Start - start) <= IntroConsensusAgreementSeconds)
                .Select(range => range.Duration)
                .ToList();
            if (alignedDurations.Count >= 2)
            {
                var shortDuration = CandidateDensityVoting.LowerQuartile(alignedDurations);
                var durationCapEnd = start + shortDuration;
                if (end > durationCapEnd + IntroConsensusEndTrimOvershootSeconds
                    && (consistentShortEnd is not double peerEndFromCandidates
                        || durationCapEnd < peerEndFromCandidates - 0.01))
                {
                    end = durationCapEnd;
                }
            }
        }

        var consensusEnd = consensus.MedianStart + consensus.MedianDuration;
        if (!consensus.UseDurationOnly
            && Math.Abs(start - consensus.MedianStart) <= IntroConsensusAgreementSeconds
            && end > consensusEnd + IntroConsensusEndTrimOvershootSeconds
            && consistentShortEnd is not double shortEnd)
        {
            end = consensusEnd;
        }

        if (end - start > consensus.MedianDuration * IntroConsensusMaxDurationMultiplier)
        {
            end = start + consensus.MedianDuration;
        }

        if (consensus.UseDurationOnly
            && end > start + consensus.MedianDuration + IntroConsensusEndTrimOvershootSeconds
            && consistentShortEnd is not double)
        {
            end = start + consensus.MedianDuration;
        }

        if (start <= 1.5)
        {
            var trimmed = TrimColdOpenFingerprintOvershoot(new TimeRangeSeconds(start, end), candidates);
            if (trimmed.Valid)
            {
                end = trimmed.End;
            }
        }

        return end >= start + FingerprintComparisonOptions.DefaultMinimumIntroDuration
            ? new TimeRangeSeconds(start, end)
            : intro;
    }

    public static double? TryMedianSameStartPeerIntroDuration(
        double anchorStart,
        IReadOnlyList<TimeRangeSeconds>? seasonPass1Intros,
        double startSpreadSeconds = IntroConsensusStartSpreadForDurationOnlySeconds,
        int minimumPeerCount = 3)
    {
        if (seasonPass1Intros is not { Count: > 0 })
        {
            return null;
        }

        var alignedDurations = seasonPass1Intros
            .Where(range => range.Valid
                && Math.Abs(range.Start - anchorStart) <= startSpreadSeconds)
            .Select(range => range.Duration)
            .ToList();
        return alignedDurations.Count >= minimumPeerCount
            ? CandidateDensityVoting.Median(alignedDurations)
            : null;
    }

    private static double? TryShortestAlignedCandidateEnd(
        double anchorStart,
        IReadOnlyList<TimeRangeSeconds>? candidates,
        double startSpreadSeconds = IntroConsensusAgreementSeconds)
    {
        if (candidates is not { Count: > 0 })
        {
            return null;
        }

        var aligned = candidates
            .Where(range => range.Valid
                && Math.Abs(range.Start - anchorStart) <= startSpreadSeconds)
            .ToList();
        if (aligned.Count == 0)
        {
            return null;
        }

        var minDuration = aligned.Min(range => range.Duration);
        var shortest = aligned
            .Where(range => range.Duration <= minDuration + IntroConsensusAgreementSeconds)
            .ToList();
        return shortest.Count > 0 ? shortest.Min(range => range.End) : null;
    }

    private static double? TryConsistentShortIntroEnd(
        double anchorStart,
        IReadOnlyList<TimeRangeSeconds>? candidates,
        IReadOnlyList<TimeRangeSeconds>? seasonPass1Intros)
    {
        double? fromCandidates = null;
        if (candidates is { Count: > 0 })
        {
            var alignedEnds = candidates
                .Where(range => range.Valid
                    && Math.Abs(range.Start - anchorStart) <= IntroConsensusAgreementSeconds)
                .Select(range => range.End)
                .ToList();
            if (alignedEnds.Count >= 2)
            {
                fromCandidates = CandidateDensityVoting.LowerQuartile(alignedEnds);
            }
        }

        double? fromSeason = null;
        if (seasonPass1Intros is { Count: > 0 })
        {
            var seasonEnds = seasonPass1Intros
                .Where(range => range.Valid
                    && Math.Abs(range.Start - anchorStart) <= IntroConsensusAgreementSeconds)
                .Select(range => range.End)
                .ToList();
            if (seasonEnds.Count >= 2)
            {
                fromSeason = CandidateDensityVoting.LowerQuartile(seasonEnds);
            }
        }

        if (fromCandidates is double c && fromSeason is double s)
        {
            return Math.Min(c, s);
        }

        return fromCandidates ?? fromSeason;
    }

    private static TimeRangeSeconds FindCandidateMatchingConsensus(
        IReadOnlyList<TimeRangeSeconds> candidates,
        IntroConsensusModel consensus,
        FingerprintComparisonOptions options)
    {
        var valid = candidates
            .Where(range => range.Valid
                && range.Duration >= options.MinimumIntroDuration
                && range.Duration <= options.MaximumIntroDuration)
            .ToList();
        if (valid.Count == 0)
        {
            return new TimeRangeSeconds();
        }

        TimeRangeSeconds? best = null;
        var bestVotes = -1;
        foreach (var candidate in valid)
        {
            if (!IntroMatchesConsensus(candidate, consensus))
            {
                continue;
            }

            var votes = CandidateDensityVoting.CountIntroVotes(valid, candidate);
            if (votes > bestVotes)
            {
                bestVotes = votes;
                best = candidate;
            }
        }

        return best ?? new TimeRangeSeconds();
    }

    public const double IntroFingerprintSupportMinPeerFraction = 0.34;

    public static TimeRangeSeconds TrimIntroEndByFingerprintPeerSupport(
        TimeRangeSeconds intro,
        uint[] probeIntroFingerprint,
        IReadOnlyList<uint[]> peerIntroFingerprints,
        double? seasonMedianIntroDurationSeconds,
        FingerprintComparisonOptions options)
    {
        if (!intro.Valid || peerIntroFingerprints.Count == 0 || probeIntroFingerprint.Length == 0)
        {
            return intro;
        }

        var support = ChromaprintFingerprintComparer.ComputeIntroPeerSupportPerSecond(
            probeIntroFingerprint,
            peerIntroFingerprints,
            intro,
            options);
        if (support.Count == 0)
        {
            return intro;
        }

        var minFraction = peerIntroFingerprints.Count >= 3
            ? IntroFingerprintSupportMinPeerFraction
            : 0.5;
        var lastSupported = -1;
        foreach (var (offset, fraction) in support)
        {
            if (fraction + 1e-6 >= minFraction)
            {
                lastSupported = (int)Math.Floor(offset);
            }
        }

        if (lastSupported < 0)
        {
            return intro;
        }

        var trimmedEnd = intro.Start + lastSupported + 1;
        var appliedDurationCap = false;
        if (seasonMedianIntroDurationSeconds is double medianDur && medianDur > 0)
        {
            var capEnd = intro.Start + medianDur;
            var capOffset = (int)Math.Floor(medianDur);
            if (intro.End > capEnd + IntroConsensusEndTrimOvershootSeconds
                && capOffset >= 0
                && capOffset < support.Count
                && support[capOffset].Item2 + 1e-6 >= minFraction)
            {
                trimmedEnd = Math.Min(trimmedEnd, capEnd);
                appliedDurationCap = true;
            }
        }

        var minTrimSeconds = appliedDurationCap ? 0.5 : IntroConsensusEndTrimOvershootSeconds;
        if (trimmedEnd < intro.End - minTrimSeconds
            && trimmedEnd - intro.Start >= options.MinimumIntroDuration)
        {
            return new TimeRangeSeconds(intro.Start, trimmedEnd);
        }

        return intro;
    }

    public static TimeRangeSeconds SnapIntroEndNearSeasonMedianBoundary(
        TimeRangeSeconds intro,
        double seasonMedianIntroDuration,
        double seasonMedianIntroStart,
        IReadOnlyList<EpisodeChapter>? chapters,
        FingerprintComparisonOptions options)
    {
        if (!intro.Valid || seasonMedianIntroDuration <= 0)
        {
            return intro;
        }

        var alignedToSeasonStart = Math.Abs(intro.Start - seasonMedianIntroStart)
            <= IntroConsensusStartSpreadForDurationOnlySeconds;
        var targetEnd = alignedToSeasonStart
            ? seasonMedianIntroStart + seasonMedianIntroDuration
            : intro.Start + seasonMedianIntroDuration;
        if (intro.End <= targetEnd + IntroMedianEndOvershootBeforeSnapSeconds)
        {
            return intro;
        }

        if (chapters is not { Count: > 0 })
        {
            return intro;
        }

        var windowLow = targetEnd - IntroMedianEndSnapWindowSeconds;
        var boundary = chapters
            .Select(chapter => chapter.StartSeconds)
            .Where(time => time >= windowLow
                && time <= intro.End
                && time - intro.Start >= options.MinimumIntroDuration)
            .OrderBy(time => Math.Abs(time - targetEnd))
            .FirstOrDefault();
        if (boundary <= intro.Start
            || intro.End <= boundary + IntroConsensusEndTrimOvershootSeconds)
        {
            return intro;
        }

        return new TimeRangeSeconds(intro.Start, boundary);
    }

    public static TimeRangeSeconds TrimColdOpenFingerprintOvershoot(
        TimeRangeSeconds intro,
        IReadOnlyList<TimeRangeSeconds>? candidates)
    {
        if (!intro.Valid || intro.Start > 1.5 || candidates is not { Count: > 0 })
        {
            return intro;
        }

        var logoEnds = candidates
            .Where(range => range.Valid && range.Start <= 1.5)
            .Select(range => range.End)
            .ToList();
        if (logoEnds.Count == 0)
        {
            return intro;
        }

        var logoCap = logoEnds.Count >= 2
            ? CandidateDensityVoting.LowerQuartile(logoEnds)
            : logoEnds.Min();
        if (intro.End > logoCap + IntroPeerEndTrimMinGapSeconds)
        {
            return new TimeRangeSeconds(intro.Start, logoCap);
        }

        return intro;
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