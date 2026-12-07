// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class ChromaprintFingerprintComparerTests
{
    [Fact]
    public void Detects_shifted_shared_region()
    {
        var shared = Enumerable.Repeat(0x12345678u, 150).ToArray();
        var lhs = Enumerable.Repeat(0xAAAAAAAAu, 30).Concat(shared).ToArray();
        var rhs = Enumerable.Repeat(0xBBBBBBBBu, 15).Concat(shared).ToArray();

        var (l, r) = ChromaprintFingerprintComparer.Compare(lhs, rhs, FingerprintComparisonMode.Introduction);
        Assert.True(l.Valid);
        Assert.True(r.Valid);
        Assert.True(l.Duration >= FingerprintComparisonOptions.DefaultMinimumIntroDuration);
    }

    [Fact]
    public void Unrelated_fingerprints_produce_no_match()
    {
        var lhs = Enumerable.Range(0, 200).Select(i => (uint)i).ToArray();
        var rhs = Enumerable.Range(0, 200).Select(i => (uint)(i ^ 0xFFFFFFFF)).ToArray();
        var (l, r) = ChromaprintFingerprintComparer.Compare(lhs, rhs, FingerprintComparisonMode.Introduction);
        Assert.False(l.Valid);
        Assert.False(r.Valid);
    }

    [Fact]
    public void MergeIntroCandidates_enforces_length_bounds()
    {
        var options = new FingerprintComparisonOptions();
        var shortRange = new Models.TimeRangeSeconds(0, 5);
        var merged = ChromaprintFingerprintComparer.MergeIntroCandidates([shortRange], options);
        Assert.False(merged.Valid);

        var good = new Models.TimeRangeSeconds(0, 30);
        merged = ChromaprintFingerprintComparer.MergeIntroCandidates([good], options);
        Assert.True(merged.Valid);
        Assert.Equal(0, merged.Start);
    }

    [Fact]
    public void SelectCreditsRange_keeps_match_end_for_long_post_credit_tail()
    {
        var options = new FingerprintComparisonOptions();
        var range = new Models.TimeRangeSeconds(3500, 3600);
        var cred = ChromaprintFingerprintComparer.SelectCreditsRange([range], 3800, options);
        Assert.True(cred.Valid);
        Assert.Equal(3600, cred.End);
    }

    [Fact]
    public void SelectCreditsRange_density_voting_rejects_early_long_outlier()
    {
        var options = new FingerprintComparisonOptions();
        var candidates = new[]
        {
            new Models.TimeRangeSeconds(3437.5, 3795),
            new Models.TimeRangeSeconds(3440, 3800),
            new Models.TimeRangeSeconds(3435, 3790),
            new Models.TimeRangeSeconds(3438, 3798),
            new Models.TimeRangeSeconds(3100, 3800),
        };

        var cred = ChromaprintFingerprintComparer.SelectCreditsRange(candidates, 3800, options, seasonEpisodeCountWithFingerprints: 10);
        Assert.True(cred.Valid);
        Assert.InRange(cred.Start, 3434, 3442);
    }

    [Fact]
    public void SelectCreditsRange_rejects_single_vote_when_season_is_large()
    {
        var options = new FingerprintComparisonOptions();
        var candidates = new[] { new Models.TimeRangeSeconds(3500, 3600) };
        var cred = ChromaprintFingerprintComparer.SelectCreditsRange(candidates, 3800, options, seasonEpisodeCountWithFingerprints: 5);
        Assert.False(cred.Valid);
    }

    [Fact]
    public void SelectCreditsRange_votes_by_start_cluster()
    {
        var options = new FingerprintComparisonOptions();
        var candidates = new[]
        {
            new Models.TimeRangeSeconds(3500, 3600),
            new Models.TimeRangeSeconds(3501, 3595),
            new Models.TimeRangeSeconds(3502, 3590),
            new Models.TimeRangeSeconds(3100, 3600),
        };
        var cred = ChromaprintFingerprintComparer.SelectCreditsRange(candidates, 3800, options);
        Assert.True(cred.Valid);
        Assert.InRange(cred.Start, 3499, 3503);
    }

    [Fact]
    public void Credits_mode_allows_runs_longer_than_intro_maximum()
    {
        var pointCount = (int)Math.Ceiling(150 / ChromaprintConstants.SampleDuration);
        var shared = Enumerable.Repeat(0x12345678u, pointCount).ToArray();
        var lhs = Enumerable.Repeat(0xAAAAAAAAu, 5).Concat(shared).ToArray();
        var rhs = Enumerable.Repeat(0xBBBBBBBBu, 3).Concat(shared).ToArray();

        var (l, r) = ChromaprintFingerprintComparer.Compare(lhs, rhs, FingerprintComparisonMode.Credits);
        Assert.True(l.Valid);
        Assert.True(l.Duration > FingerprintComparisonOptions.DefaultMaximumIntroDuration);
    }
}