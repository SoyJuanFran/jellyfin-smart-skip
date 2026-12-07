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
    public void SelectIntroCandidate_density_voting_ignores_jittered_outlier()
    {
        var options = new FingerprintComparisonOptions();
        var candidates = new[]
        {
            new TimeRangeSeconds(0, 90),
            new TimeRangeSeconds(2.5, 88),
            new TimeRangeSeconds(2, 89),
            new TimeRangeSeconds(1, 91),
            new TimeRangeSeconds(150, 240),
        };

        var selected = ChromaprintFingerprintComparer.SelectIntroCandidate(candidates, options, seasonEpisodeCountWithFingerprints: 8);
        Assert.True(selected.Valid);
        Assert.InRange(selected.Start, 0, 3);
        Assert.InRange(selected.Duration, 85, 95);
    }

    [Fact]
    public void SelectIntroCandidate_rejects_single_vote_when_season_has_many_episodes()
    {
        var options = new FingerprintComparisonOptions();
        var candidates = new[] { new TimeRangeSeconds(0, 90) };

        var selected = ChromaprintFingerprintComparer.SelectIntroCandidate(
            candidates,
            options,
            seasonEpisodeCountWithFingerprints: 6);

        Assert.False(selected.Valid);
    }

    [Fact]
    public void SelectIntroCandidate_allows_single_vote_for_short_season()
    {
        var options = new FingerprintComparisonOptions();
        var candidates = new[] { new TimeRangeSeconds(0, 90) };

        var selected = ChromaprintFingerprintComparer.SelectIntroCandidate(
            candidates,
            options,
            seasonEpisodeCountWithFingerprints: 3);

        Assert.True(selected.Valid);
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