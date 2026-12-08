// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace SmartSkip.Cli;

public static class AnalyzeResume
{
    public static HashSet<string> CompletedItemIds(IEnumerable<AnalysisEpisodeResult> results) =>
        results.Select(result => result.ItemId).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsSeasonComplete(IReadOnlyList<ReferenceEpisode> seasonEpisodes, HashSet<string> completedItemIds)
    {
        if (seasonEpisodes.Count == 0)
        {
            return true;
        }

        foreach (var episode in seasonEpisodes)
        {
            if (!completedItemIds.Contains(episode.ItemId))
            {
                return false;
            }
        }

        return true;
    }

    public static List<AnalysisEpisodeResult> MergeSeasonResults(
        List<AnalysisEpisodeResult> accumulated,
        string seasonId,
        IReadOnlyList<AnalysisEpisodeResult> seasonResults)
    {
        var withoutSeason = accumulated
            .Where(result => !result.SeasonId.Equals(seasonId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        withoutSeason.AddRange(seasonResults);
        return withoutSeason;
    }
}