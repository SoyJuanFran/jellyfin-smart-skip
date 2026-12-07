// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class IntroCandidateSelectionTests
{
    [Fact]
    public void SelectIntroCandidate_votes_by_cluster_not_longest_outlier()
    {
        var options = new FingerprintComparisonOptions();
        var candidates = new[]
        {
            new TimeRangeSeconds(0, 90),
            new TimeRangeSeconds(1, 88),
            new TimeRangeSeconds(2, 89),
            new TimeRangeSeconds(0, 180),
        };

        var selected = ChromaprintFingerprintComparer.SelectIntroCandidate(candidates, options);
        Assert.True(selected.Valid);
        Assert.Equal(0, selected.Start, 2);
        Assert.InRange(selected.Duration, 85, 92);
    }

    [Fact]
    public void SelectIntroCandidate_tie_breaks_with_longer_duration()
    {
        var options = new FingerprintComparisonOptions();
        var clusterA = new[]
        {
            new TimeRangeSeconds(0, 40),
            new TimeRangeSeconds(0.5, 41),
        };
        var clusterB = new[]
        {
            new TimeRangeSeconds(100, 160),
            new TimeRangeSeconds(101, 159),
        };
        var selected = ChromaprintFingerprintComparer.SelectIntroCandidate(clusterA.Concat(clusterB), options);
        Assert.InRange(selected.Start, 99, 101);
        Assert.True(selected.Duration >= 55);
    }
}