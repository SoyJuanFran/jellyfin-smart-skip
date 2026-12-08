// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using SmartSkip.Cli;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class AnalyzeResumeTests
{
    [Fact]
    public void IsSeasonComplete_when_all_item_ids_present()
    {
        var episodes = new[]
        {
            new ReferenceEpisode { ItemId = "a", SeasonId = "s1" },
            new ReferenceEpisode { ItemId = "b", SeasonId = "s1" },
        };
        var completed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a", "b" };
        Assert.True(AnalyzeResume.IsSeasonComplete(episodes, completed));
    }

    [Fact]
    public void IsSeasonComplete_false_when_episode_missing()
    {
        var episodes = new[]
        {
            new ReferenceEpisode { ItemId = "a", SeasonId = "s1" },
            new ReferenceEpisode { ItemId = "b", SeasonId = "s1" },
        };
        var completed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a" };
        Assert.False(AnalyzeResume.IsSeasonComplete(episodes, completed));
    }

    [Fact]
    public void MergeSeasonResults_replaces_prior_season_rows()
    {
        var accumulated = new List<AnalysisEpisodeResult>
        {
            new() { ItemId = "x", SeasonId = "s1", Episode = 1 },
            new() { ItemId = "y", SeasonId = "s2", Episode = 1 },
        };
        var merged = AnalyzeResume.MergeSeasonResults(
            accumulated,
            "s1",
            [new AnalysisEpisodeResult { ItemId = "x2", SeasonId = "s1", Episode = 1 }]);
        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, result => result.ItemId == "x2");
        Assert.Contains(merged, result => result.SeasonId == "s2");
        Assert.DoesNotContain(merged, result => result.ItemId == "x");
    }
}