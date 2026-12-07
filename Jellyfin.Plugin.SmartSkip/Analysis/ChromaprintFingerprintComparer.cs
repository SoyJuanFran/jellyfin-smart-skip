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
    private const double CreditsClusterToleranceSeconds = 3.0;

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

    public static TimeRangeSeconds SelectIntroCandidate(IEnumerable<TimeRangeSeconds> ranges, FingerprintComparisonOptions options)
    {
        const double clusterToleranceSeconds = 3.0;
        var valid = ranges
            .Where(r => r.Valid
                && r.Duration >= options.MinimumIntroDuration
                && r.Duration <= options.MaximumIntroDuration)
            .ToList();
        if (valid.Count == 0)
        {
            return new TimeRangeSeconds();
        }

        var groups = new List<List<TimeRangeSeconds>>();
        foreach (var candidate in valid)
        {
            var group = groups.FirstOrDefault(g =>
                Math.Abs(g[0].Start - candidate.Start) <= clusterToleranceSeconds
                && Math.Abs(g[0].End - candidate.End) <= clusterToleranceSeconds);
            if (group is null)
            {
                groups.Add([candidate]);
            }
            else
            {
                group.Add(candidate);
            }
        }

        var bestGroup = groups
            .OrderByDescending(g => g.Count)
            .ThenByDescending(g => g.Max(r => r.Duration))
            .First();

        var pick = bestGroup.OrderByDescending(r => r.Duration).First();
        if (pick.Start <= StartSnapSeconds)
        {
            pick = new TimeRangeSeconds(0, pick.End);
        }

        return pick;
    }

    public static TimeRangeSeconds SelectCreditsRange(IEnumerable<TimeRangeSeconds> ranges, double episodeDuration, FingerprintComparisonOptions options)
    {
        var valid = ranges
            .Where(r => r.Valid
                && r.Duration >= options.MinimumCreditsDuration
                && r.Duration <= options.MaximumCreditsDuration
                && r.Start < episodeDuration)
            .ToList();
        if (valid.Count == 0)
        {
            return new TimeRangeSeconds();
        }

        var groups = new List<List<TimeRangeSeconds>>();
        foreach (var candidate in valid)
        {
            var group = groups.FirstOrDefault(g =>
                Math.Abs(g[0].Start - candidate.Start) <= CreditsClusterToleranceSeconds);
            if (group is null)
            {
                groups.Add([candidate]);
            }
            else
            {
                group.Add(candidate);
            }
        }

        var bestGroup = groups
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Min(r => r.Start))
            .First();

        var pick = bestGroup
            .OrderByDescending(r => r.Duration)
            .ThenBy(r => r.Start)
            .First();

        if (pick.Start < 0)
        {
            pick = new TimeRangeSeconds(0, pick.End);
        }

        var end = pick.End;
        if (episodeDuration - end <= CreditsAnalysisConstants.PostCreditsSceneThresholdSeconds)
        {
            end = episodeDuration;
        }

        if (pick.Start >= episodeDuration)
        {
            return new TimeRangeSeconds();
        }

        return new TimeRangeSeconds(pick.Start, end);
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

        return (
            new TimeRangeSeconds(bestStart * ChromaprintConstants.SampleDuration, bestEnd * ChromaprintConstants.SampleDuration),
            new TimeRangeSeconds((bestStart + positionShift) * ChromaprintConstants.SampleDuration, (bestEnd + positionShift) * ChromaprintConstants.SampleDuration));
    }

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
}