// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json.Serialization;

namespace SmartSkip.Cli;

public sealed class ReferenceEpisode
{
    [JsonPropertyName("itemId")]
    public string ItemId { get; set; } = string.Empty;

    [JsonPropertyName("series")]
    public string Series { get; set; } = string.Empty;

    [JsonPropertyName("seriesId")]
    public string? SeriesId { get; set; }

    [JsonPropertyName("season")]
    public int? Season { get; set; }

    [JsonPropertyName("seasonId")]
    public string SeasonId { get; set; } = string.Empty;

    [JsonPropertyName("ignore")]
    public List<string> Ignore { get; set; } = [];

    [JsonPropertyName("episode")]
    public int Episode { get; set; }

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("runtime")]
    public double Runtime { get; set; }

    [JsonPropertyName("chapters")]
    public List<ReferenceChapter> Chapters { get; set; } = [];

    [JsonPropertyName("introSkipper")]
    public List<ReferenceSegment> IntroSkipper { get; set; } = [];
}

public sealed class ReferenceChapter
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("start")]
    public double Start { get; set; }
}

public sealed class ReferenceSegment
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("start")]
    public double Start { get; set; }

    [JsonPropertyName("end")]
    public double End { get; set; }

    [JsonPropertyName("source")]
    public string? Source { get; set; }
}

public sealed class AnalysisEpisodeResult
{
    [JsonPropertyName("itemId")]
    public string ItemId { get; set; } = string.Empty;

    [JsonPropertyName("series")]
    public string Series { get; set; } = string.Empty;

    [JsonPropertyName("seasonId")]
    public string SeasonId { get; set; } = string.Empty;

    [JsonPropertyName("episode")]
    public int Episode { get; set; }

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("runtime")]
    public double Runtime { get; set; }

    [JsonPropertyName("segments")]
    public List<AnalyzedSegment> Segments { get; set; } = [];
}

public sealed class AnalyzedSegment
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("start")]
    public double Start { get; set; }

    [JsonPropertyName("end")]
    public double End { get; set; }

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;
}