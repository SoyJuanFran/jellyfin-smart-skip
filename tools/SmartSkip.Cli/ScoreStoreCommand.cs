// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using Jellyfin.Plugin.SmartSkip.Models;

namespace SmartSkip.Cli;

public static class ScoreStoreCommand
{
    private static readonly JsonSerializerOptions ProductionJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static int Run(string referencePath, string itemsDirectory)
    {
        var reference = JsonSerializer.Deserialize<List<ReferenceEpisode>>(File.ReadAllText(referencePath)) ?? [];
        var results = LoadProductionResults(itemsDirectory);
        var tempPath = Path.Combine(Path.GetTempPath(), "smartskip-score-store-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(tempPath, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        try
        {
            return ScoreCommand.Run(referencePath, tempPath);
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch
            {
            }
        }
    }

    private static List<AnalysisEpisodeResult> LoadProductionResults(string itemsDirectory)
    {
        var list = new List<AnalysisEpisodeResult>();
        foreach (var file in Directory.EnumerateFiles(itemsDirectory, "*.json"))
        {
            var json = File.ReadAllText(file);
            var record = JsonSerializer.Deserialize<ItemAnalysisRecord>(json, ProductionJsonOptions);
            if (record is null)
            {
                continue;
            }

            if (record.ItemId == Guid.Empty)
            {
                continue;
            }

            list.Add(new AnalysisEpisodeResult
            {
                ItemId = record.ItemId.ToString("N"),
                Segments = record.Segments.Select(segment => new AnalyzedSegment
                {
                    Type = segment.Type,
                    Start = segment.StartSeconds,
                    End = segment.EndSeconds,
                    Source = string.Empty,
                }).ToList(),
                Runtime = 0,
            });
        }

        return list;
    }
}