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
    public void SelectCreditsRange_extends_to_runtime()
    {
        var options = new FingerprintComparisonOptions();
        var range = new Models.TimeRangeSeconds(3500, 3600);
        var cred = ChromaprintFingerprintComparer.SelectCreditsRange([range], 3800, options);
        Assert.True(cred.Valid);
        Assert.Equal(3800, cred.End);
    }
}