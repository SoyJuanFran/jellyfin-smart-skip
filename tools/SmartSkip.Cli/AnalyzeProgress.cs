// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.SmartSkip.Analysis;

namespace SmartSkip.Cli;

public sealed class AnalyzeProgressFile
{
    [JsonPropertyName("startedUtc")]
    public DateTime StartedUtc { get; set; }

    [JsonPropertyName("updatedUtc")]
    public DateTime UpdatedUtc { get; set; }

    [JsonPropertyName("analysisVersion")]
    public string PluginAnalysisVersion { get; set; } = AnalysisVersion.Current;

    [JsonPropertyName("seasonsDone")]
    public int SeasonsDone { get; set; }

    [JsonPropertyName("seasonsTotal")]
    public int SeasonsTotal { get; set; }

    [JsonPropertyName("episodesDone")]
    public int EpisodesDone { get; set; }

    [JsonPropertyName("episodesTotal")]
    public int EpisodesTotal { get; set; }

    [JsonPropertyName("currentSeries")]
    public string? CurrentSeries { get; set; }

    [JsonPropertyName("currentSeasonId")]
    public string? CurrentSeasonId { get; set; }

    [JsonPropertyName("skippedEpisodes")]
    public List<SkippedEpisodeRecord> SkippedEpisodes { get; set; } = [];

    [JsonPropertyName("lastError")]
    public string? LastError { get; set; }

    [JsonPropertyName("estimatedRemainingSeconds")]
    public double? EstimatedRemainingSeconds { get; set; }
}

public sealed class SkippedEpisodeRecord
{
    [JsonPropertyName("itemId")]
    public string ItemId { get; set; } = string.Empty;

    [JsonPropertyName("series")]
    public string Series { get; set; } = string.Empty;

    [JsonPropertyName("seasonId")]
    public string SeasonId { get; set; } = string.Empty;

    [JsonPropertyName("episode")]
    public int Episode { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("utc")]
    public DateTime Utc { get; set; }
}

public static class AnalyzeProgressWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static async Task WriteAtomicAsync(string path, AnalyzeProgressFile progress, CancellationToken cancellationToken)
    {
        progress.UpdatedUtc = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(progress, JsonOptions);
        await AtomicFile.WriteTextAsync(path, json, cancellationToken).ConfigureAwait(false);
    }

    public static AnalyzeProgressFile? TryLoad(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AnalyzeProgressFile>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }
}

public static class AtomicFile
{
    public static async Task WriteTextAsync(string path, string content, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, content, cancellationToken).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }
}