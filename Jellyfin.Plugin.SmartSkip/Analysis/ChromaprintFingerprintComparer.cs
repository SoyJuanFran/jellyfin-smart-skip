// SPDX-FileCopyrightText: 2022 ConfusedPolarBear
// SPDX-FileCopyrightText: 2024-2026 rlauuzo
// SPDX-FileCopyrightText: 2024-2026 AbandonedCart
// SPDX-FileCopyrightText: 2024-2026 Kilian von Pflugk
// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Numerics;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

/// <summary>
/// Compares raw chromaprint fingerprints (inverted index + shift search), adapted from Intro Skipper.
/// </summary>
public static class ChromaprintFingerprintComparer
{
    private const double StartSnapSeconds = 5;
    private const double BridgeMinimumRunDuration = 8.0;
    private const double BridgeMaximumGapShare = 0.5;

    public static (TimeRangeSeconds Lhs, TimeRangeSeconds Rhs) Compare(
        uint[] lhsPoints,
        uint[] rhsPoints,
        FingerprintComparisonMode mode,
        FingerprintComparisonOptions? options = null)
    {
        options ??= new FingerprintComparisonOptions();
        var fingerprintLength = Math.Min(lhsPoints.Length, rhsPoints.Length);
        var (lhsRanges, rhsRanges) = SearchInvertedIndex(lhsPoints, rhsPoints, mode, options, fingerprintLength);
        if (lhsRanges.Count == 0)
        {
            return (new TimeRangeSeconds(), new TimeRangeSeconds());
        }

        return SelectSharedRegion(lhsRanges, rhsRanges, mode, options, fingerprintLength);
    }

    public static TimeRangeSeconds MergeIntroCandidates(IEnumerable<TimeRangeSeconds> ranges, FingerprintComparisonOptions options) =>
        SelectIntroCandidate(ranges, options);

    public static TimeRangeSeconds SelectIntroCandidate(
        IEnumerable<TimeRangeSeconds> ranges,
        FingerprintComparisonOptions options,
        int seasonEpisodeCountWithFingerprints = 0,
        double? seasonMedianIntroDurationSeconds = null) =>
        SelectIntroCandidateWithVotes(ranges, options, seasonEpisodeCountWithFingerprints, seasonMedianIntroDurationSeconds).Range;

    public static (TimeRangeSeconds Range, int VoteCount) SelectIntroCandidateWithVotes(
        IEnumerable<TimeRangeSeconds> ranges,
        FingerprintComparisonOptions options,
        int seasonEpisodeCountWithFingerprints = 0,
        double? seasonMedianIntroDurationSeconds = null)
    {
        var valid = ranges
            .Where(r => r.Valid
                && r.Duration >= options.MinimumIntroDuration
                && r.Duration <= options.MaximumIntroDuration)
            .ToList();
        if (valid.Count == 0)
        {
            return (new TimeRangeSeconds(), 0);
        }

        var bestIndex = 0;
        var bestVotes = -1;
        for (var i = 0; i < valid.Count; i++)
        {
            var votes = CandidateDensityVoting.CountIntroVotes(valid, valid[i]);
            if (votes > bestVotes || (votes == bestVotes && IntroDensityTieBreak(valid, i, bestIndex, seasonMedianIntroDurationSeconds)))
            {
                bestVotes = votes;
                bestIndex = i;
            }
        }

        if (!CandidateDensityVoting.MeetsMinimumVotes(bestVotes, seasonEpisodeCountWithFingerprints))
        {
            return (new TimeRangeSeconds(), bestVotes);
        }

        var neighborhood = CandidateDensityVoting.IntroNeighborhood(valid, valid[bestIndex]);
        var pick = CandidateDensityVoting.MedianIntroRange(neighborhood);
        if (pick.Start <= StartSnapSeconds)
        {
            pick = new TimeRangeSeconds(0, pick.End);
        }

        return (pick, bestVotes);
    }

    public static TimeRangeSeconds SelectCreditsRange(
        IEnumerable<TimeRangeSeconds> ranges,
        double episodeDuration,
        FingerprintComparisonOptions options,
        int seasonEpisodeCountWithFingerprints = 0,
        double? seasonMedianCreditsStartSeconds = null) =>
        SelectCreditsRangeWithVotes(ranges, episodeDuration, options, seasonEpisodeCountWithFingerprints, seasonMedianCreditsStartSeconds).Range;

    public static (TimeRangeSeconds Range, int VoteCount) SelectCreditsRangeWithVotes(
        IEnumerable<TimeRangeSeconds> ranges,
        double episodeDuration,
        FingerprintComparisonOptions options,
        int seasonEpisodeCountWithFingerprints = 0,
        double? seasonMedianCreditsStartSeconds = null)
    {
        var valid = ranges
            .Where(r => r.Valid
                && r.Duration >= options.MinimumCreditsDuration
                && r.Duration <= options.MaximumCreditsDuration
                && r.Start < episodeDuration)
            .ToList();
        if (valid.Count == 0)
        {
            return (new TimeRangeSeconds(), 0);
        }

        var bestIndex = 0;
        var bestVotes = -1;
        for (var i = 0; i < valid.Count; i++)
        {
            var votes = CandidateDensityVoting.CountCreditsVotes(valid, valid[i]);
            if (votes > bestVotes || (votes == bestVotes && CreditsDensityTieBreak(valid, i, bestIndex, seasonMedianCreditsStartSeconds)))
            {
                bestVotes = votes;
                bestIndex = i;
            }
        }

        if (!CandidateDensityVoting.MeetsMinimumVotes(bestVotes, seasonEpisodeCountWithFingerprints))
        {
            return (new TimeRangeSeconds(), bestVotes);
        }

        var neighborhood = CandidateDensityVoting.CreditsNeighborhood(valid, valid[bestIndex]);
        var pick = CandidateDensityVoting.MedianCreditsRange(neighborhood);
        if (pick.Start < 0)
        {
            pick = new TimeRangeSeconds(0, pick.End);
        }

        var end = pick.End;
        if (end > episodeDuration)
        {
            end = episodeDuration;
        }

        if (pick.Start >= episodeDuration)
        {
            return (new TimeRangeSeconds(), bestVotes);
        }

        return (new TimeRangeSeconds(pick.Start, end), bestVotes);
    }

    private static bool IntroDensityTieBreak(
        IReadOnlyList<TimeRangeSeconds> valid,
        int challenger,
        int incumbent,
        double? seasonMedianIntroDurationSeconds)
    {
        var challengerMedian = CandidateDensityVoting.MedianIntroRange(
            CandidateDensityVoting.IntroNeighborhood(valid, valid[challenger]));
        var incumbentMedian = CandidateDensityVoting.MedianIntroRange(
            CandidateDensityVoting.IntroNeighborhood(valid, valid[incumbent]));

        if (seasonMedianIntroDurationSeconds is double consensus)
        {
            var challengerDistance = Math.Abs(challengerMedian.Duration - consensus);
            var incumbentDistance = Math.Abs(incumbentMedian.Duration - consensus);
            if (challengerDistance < incumbentDistance - 0.01)
            {
                return true;
            }

            if (incumbentDistance < challengerDistance - 0.01)
            {
                return false;
            }
        }

        return challengerMedian.Duration > incumbentMedian.Duration;
    }

    private static bool CreditsDensityTieBreak(
        IReadOnlyList<TimeRangeSeconds> valid,
        int challenger,
        int incumbent,
        double? seasonMedianCreditsStartSeconds)
    {
        var challengerMedian = CandidateDensityVoting.MedianCreditsRange(
            CandidateDensityVoting.CreditsNeighborhood(valid, valid[challenger]));
        var incumbentMedian = CandidateDensityVoting.MedianCreditsRange(
            CandidateDensityVoting.CreditsNeighborhood(valid, valid[incumbent]));

        if (seasonMedianCreditsStartSeconds is double consensus)
        {
            var challengerDistance = Math.Abs(challengerMedian.Start - consensus);
            var incumbentDistance = Math.Abs(incumbentMedian.Start - consensus);
            if (challengerDistance < incumbentDistance - 0.01)
            {
                return true;
            }

            if (incumbentDistance < challengerDistance - 0.01)
            {
                return false;
            }
        }

        return challengerMedian.Duration < incumbentMedian.Duration;
    }

    private static (List<TimeRangeSeconds> Lhs, List<TimeRangeSeconds> Rhs) SearchInvertedIndex(
        uint[] lhsPoints,
        uint[] rhsPoints,
        FingerprintComparisonMode mode,
        FingerprintComparisonOptions options,
        int fingerprintLength)
    {
        var lhsRanges = new List<TimeRangeSeconds>();
        var rhsRanges = new List<TimeRangeSeconds>();
        var lhsIndex = CreateInvertedIndex(lhsPoints);
        var rhsIndex = CreateInvertedIndex(rhsPoints);
        var indexShifts = new HashSet<int>();

        foreach (var (originalPoint, lhsPosition) in lhsIndex)
        {
            for (var i = -options.InvertedIndexShift; i <= options.InvertedIndexShift; i++)
            {
                if (rhsIndex.TryGetValue(originalPoint + (uint)i, out var rhsPosition))
                {
                    indexShifts.Add(rhsPosition - lhsPosition);
                }
            }
        }

        foreach (var shift in indexShifts)
        {
            var (lhsContiguous, rhsContiguous) = FindContiguous(lhsPoints, rhsPoints, shift, mode, options, fingerprintLength);
            if (lhsContiguous.Valid && rhsContiguous.Valid)
            {
                lhsRanges.Add(lhsContiguous);
                rhsRanges.Add(rhsContiguous);
            }
        }

        return (lhsRanges, rhsRanges);
    }

    private static (TimeRangeSeconds Lhs, TimeRangeSeconds Rhs) FindContiguous(
        uint[] lhs,
        uint[] rhs,
        int shiftAmount,
        FingerprintComparisonMode mode,
        FingerprintComparisonOptions options,
        int fingerprintLength)
    {
        var leftOffset = shiftAmount < 0 ? -shiftAmount : 0;
        var rightOffset = shiftAmount > 0 ? shiftAmount : 0;
        var upperLimit = Math.Min(lhs.Length - leftOffset, rhs.Length - rightOffset);
        List<(int Start, int End)> runs = [];

        for (var i = 0; i < upperLimit; i++)
        {
            var lhsPosition = i + leftOffset;
            if (BitOperations.PopCount(lhs[lhsPosition] ^ rhs[i + rightOffset]) > options.MaxFingerprintPointDifferences)
            {
                continue;
            }

            if (runs.Count > 0 && (lhsPosition - runs[^1].End) * ChromaprintConstants.SampleDuration <= options.MaxTimeSkipSeconds)
            {
                runs[^1] = (runs[^1].Start, lhsPosition);
            }
            else
            {
                runs.Add((lhsPosition, lhsPosition));
            }
        }

        var positionShift = rightOffset - leftOffset;
        var maximumDuration = MaximumRegionDuration(mode, options, fingerprintLength);
        var minimumDuration = MinimumRegionDuration(mode, options);
        var joined = true;
        while (joined)
        {
            joined = false;
            for (var i = 0; i + 1 < runs.Count; i++)
            {
                var (start, end) = (runs[i].Start, runs[i + 1].End);
                if (Bridges(runs[i], runs[i + 1])
                    && Math.Max(
                        SnappedDuration(start * ChromaprintConstants.SampleDuration, end * ChromaprintConstants.SampleDuration),
                        SnappedDuration((start + positionShift) * ChromaprintConstants.SampleDuration, (end + positionShift) * ChromaprintConstants.SampleDuration)) <= maximumDuration)
                {
                    runs[i] = (runs[i].Start, runs[i + 1].End);
                    runs.RemoveAt(i + 1);
                    joined = true;
                }
            }
        }

        var bestStart = -1;
        var bestEnd = -1;
        foreach (var (start, end) in runs)
        {
            if (bestStart < 0 || end - start > bestEnd - bestStart)
            {
                (bestStart, bestEnd) = (start, end);
            }
        }

        if (bestStart < 0 || (bestEnd - bestStart) * ChromaprintConstants.SampleDuration < minimumDuration)
        {
            return (new TimeRangeSeconds(), new TimeRangeSeconds());
        }

        (bestStart, bestEnd) = ExtendMatchedRun(lhs, rhs, leftOffset, rightOffset, bestStart, bestEnd, options);

        return (
            new TimeRangeSeconds(bestStart * ChromaprintConstants.SampleDuration, bestEnd * ChromaprintConstants.SampleDuration),
            new TimeRangeSeconds((bestStart + positionShift) * ChromaprintConstants.SampleDuration, (bestEnd + positionShift) * ChromaprintConstants.SampleDuration));
    }

    private static (int Start, int End) ExtendMatchedRun(
        uint[] lhs,
        uint[] rhs,
        int leftOffset,
        int rightOffset,
        int start,
        int end,
        FingerprintComparisonOptions options)
    {
        var upperLimit = Math.Min(lhs.Length - leftOffset, rhs.Length - rightOffset);
        var maxGap = (int)Math.Ceiling(options.MaxTimeSkipSeconds / ChromaprintConstants.SampleDuration);

        while (start > leftOffset)
        {
            var prevL = start - 1;
            var prevR = prevL - leftOffset + rightOffset;
            if (prevR < 0)
            {
                break;
            }

            if (PointsMatch(lhs, rhs, prevL, prevR, options))
            {
                start = prevL;
                continue;
            }

            var bridged = false;
            for (var gap = 1; gap <= maxGap && start - gap > leftOffset; gap++)
            {
                var gapL = start - gap - 1;
                var gapR = gapL - leftOffset + rightOffset;
                if (gapR < 0)
                {
                    break;
                }

                if (PointsMatch(lhs, rhs, gapL, gapR, options))
                {
                    start = gapL;
                    bridged = true;
                    break;
                }
            }

            if (!bridged)
            {
                break;
            }
        }

        while (end + 1 < upperLimit)
        {
            var nextL = end + 1;
            var nextR = nextL - leftOffset + rightOffset;
            if (nextR >= rhs.Length)
            {
                break;
            }

            if (PointsMatch(lhs, rhs, nextL, nextR, options))
            {
                end = nextL;
                continue;
            }

            var bridged = false;
            for (var gap = 1; gap <= maxGap && end + gap + 1 < upperLimit; gap++)
            {
                var gapL = end + gap + 1;
                var gapR = gapL - leftOffset + rightOffset;
                if (gapR >= rhs.Length)
                {
                    break;
                }

                if (PointsMatch(lhs, rhs, gapL, gapR, options))
                {
                    end = gapL;
                    bridged = true;
                    break;
                }
            }

            if (!bridged)
            {
                break;
            }
        }

        return (start, end);
    }

    private static bool PointsMatch(uint[] lhs, uint[] rhs, int lhsIndex, int rhsIndex, FingerprintComparisonOptions options) =>
        BitOperations.PopCount(lhs[lhsIndex] ^ rhs[rhsIndex]) <= options.MaxFingerprintPointDifferences;

    private static double MaximumRegionDuration(FingerprintComparisonMode mode, FingerprintComparisonOptions options, int fingerprintLength)
        => mode switch
        {
            FingerprintComparisonMode.Credits => Math.Min(
                options.MaximumCreditsDuration,
                (fingerprintLength * ChromaprintConstants.SampleDuration) - 1),
            _ => options.MaximumIntroDuration,
        };

    private static double MinimumRegionDuration(FingerprintComparisonMode mode, FingerprintComparisonOptions options)
        => mode switch
        {
            FingerprintComparisonMode.Credits => options.MinimumCreditsDuration,
            _ => options.MinimumIntroDuration,
        };

    private static double SnappedDuration(double start, double end)
        => end - (start <= StartSnapSeconds ? 0 : start);

    private static bool Bridges((int Start, int End) left, (int Start, int End) right)
    {
        var shorter = Math.Min(left.End - left.Start, right.End - right.Start) * ChromaprintConstants.SampleDuration;
        return shorter >= BridgeMinimumRunDuration
            && (right.Start - left.End) * ChromaprintConstants.SampleDuration <= shorter * BridgeMaximumGapShare;
    }

    private static (TimeRangeSeconds Lhs, TimeRangeSeconds Rhs) SelectSharedRegion(
        List<TimeRangeSeconds> lhsRanges,
        List<TimeRangeSeconds> rhsRanges,
        FingerprintComparisonMode mode,
        FingerprintComparisonOptions options,
        int fingerprintLength)
    {
        var pairCount = Math.Min(lhsRanges.Count, rhsRanges.Count);
        if (pairCount == 0)
        {
            return (new TimeRangeSeconds(), new TimeRangeSeconds());
        }

        var selected = 0;
        for (var i = 1; i < pairCount; i++)
        {
            if (lhsRanges[i].Duration > lhsRanges[selected].Duration)
            {
                selected = i;
            }
        }

        var lhs = new TimeRangeSeconds(lhsRanges[selected].Start, lhsRanges[selected].End);
        var rhs = new TimeRangeSeconds(rhsRanges[selected].Start, rhsRanges[selected].End);

        if (mode == FingerprintComparisonMode.Introduction)
        {
            if (lhs.Start <= StartSnapSeconds)
            {
                lhs.Start = 0;
            }

            if (rhs.Start <= StartSnapSeconds)
            {
                rhs.Start = 0;
            }
        }

        return (lhs, rhs);
    }

    private static Dictionary<uint, int> CreateInvertedIndex(uint[] fingerprint)
    {
        var invIndex = new Dictionary<uint, int>(fingerprint.Length);
        for (var i = 0; i < fingerprint.Length; i++)
        {
            invIndex[fingerprint[i]] = i;
        }

        return invIndex;
    }

    /// <summary>
    /// For each second offset from <paramref name="matchedIntroOnProbe"/>.Start, reports the fraction of
    /// <paramref name="peers"/> whose intro fingerprint matches the probe at that second (using the intro comparison shift).
    /// </summary>
    public static IReadOnlyList<(double OffsetSeconds, double PeerSupport)> ComputeIntroPeerSupportPerSecond(
        uint[] probe,
        IReadOnlyList<uint[]> peers,
        TimeRangeSeconds matchedIntroOnProbe,
        FingerprintComparisonOptions? options = null)
    {
        options ??= new FingerprintComparisonOptions();
        if (!matchedIntroOnProbe.Valid || peers.Count == 0 || probe.Length == 0)
        {
            return [];
        }

        var startIdx = (int)Math.Floor(matchedIntroOnProbe.Start / ChromaprintConstants.SampleDuration);
        var endIdx = (int)Math.Min(
            probe.Length,
            Math.Ceiling(matchedIntroOnProbe.End / ChromaprintConstants.SampleDuration));
        if (startIdx >= endIdx)
        {
            return [];
        }

        var seconds = (int)Math.Ceiling((endIdx - startIdx) * ChromaprintConstants.SampleDuration);
        if (seconds <= 0)
        {
            return [];
        }

        var peerMatched = new int[seconds];
        var peersCompared = 0;
        foreach (var peer in peers)
        {
            if (peer.Length == 0)
            {
                continue;
            }

            var (lhs, rhs) = Compare(probe, peer, FingerprintComparisonMode.Introduction, options);
            if (!lhs.Valid)
            {
                continue;
            }

            peersCompared++;
            var shift = (int)Math.Round((rhs.Start - lhs.Start) / ChromaprintConstants.SampleDuration);
            for (var i = startIdx; i < endIdx; i++)
            {
                var peerIdx = i + shift;
                if (peerIdx < 0 || peerIdx >= peer.Length)
                {
                    continue;
                }

                if (!PointsMatch(probe, peer, i, peerIdx, options))
                {
                    continue;
                }

                var offsetSec = (i - startIdx) * ChromaprintConstants.SampleDuration;
                var sec = (int)Math.Floor(offsetSec);
                if (sec >= 0 && sec < seconds)
                {
                    peerMatched[sec]++;
                }
            }
        }

        if (peersCompared == 0)
        {
            return [];
        }

        var result = new (double, double)[seconds];
        for (var s = 0; s < seconds; s++)
        {
            result[s] = (s, peerMatched[s] / (double)peersCompared);
        }

        return result;
    }
}