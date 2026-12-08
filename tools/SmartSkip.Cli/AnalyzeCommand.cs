// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Configuration;
using Jellyfin.Plugin.SmartSkip.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace SmartSkip.Cli;

public static class AnalyzeCommand
{
    private const double IntroAnalysisPercent = 25.0;
    private const double IntroAnalysisMaxSeconds = 600.0;

    public static async Task<int> RunAsync(
        string referencePath,
        string? seriesFilter,
        IReadOnlySet<string>? seasonFilter,
        string outputPath,
        CliFfmpegService ffmpeg,
        CancellationToken cancellationToken)
    {
        var reference = JsonSerializer.Deserialize<List<ReferenceEpisode>>(File.ReadAllText(referencePath)) ?? [];
        if (!string.IsNullOrWhiteSpace(seriesFilter))
        {
            reference = reference
                .Where(episode => episode.Series.Equals(seriesFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (seasonFilter is { Count: > 0 })
        {
            reference = reference
                .Where(episode => seasonFilter.Contains(episode.SeasonId))
                .ToList();
        }

        var config = new PluginConfiguration();
        var chapterAnalyzer = new ChapterSegmentAnalyzer(config);
        var blackFrames = new BlackFrameCreditsAnalyzer(ffmpeg, NullLogger<BlackFrameCreditsAnalyzer>.Instance);
        var engine = new SeasonDetectionEngine(blackFrames, chapterAnalyzer, NullLogger<SeasonDetectionEngine>.Instance);
        var policy = DetectionPolicy.FromConfiguration(config);

        var output = new List<AnalysisEpisodeResult>();
        foreach (var seasonGroup in reference.GroupBy(episode => episode.SeasonId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var seasonEpisodes = seasonGroup.OrderBy(episode => episode.Episode).ToList();
            var introFps = new Dictionary<Guid, uint[]>();
            var creditsFps = new Dictionary<Guid, uint[]>();
            var media = new List<SeasonEpisodeMedia>();

            foreach (var episode in seasonEpisodes)
            {
                if (!File.Exists(episode.Path))
                {
                    Console.Error.WriteLine($"Missing file: {episode.Path}");
                    continue;
                }

                var itemId = GuidFromReferenceId(episode.ItemId);
                var runtime = episode.Runtime;
                var introLen = Math.Min(runtime * (IntroAnalysisPercent / 100.0), IntroAnalysisMaxSeconds);
                introFps[itemId] = await ffmpeg.FingerprintEpisodeAsync(
                    itemId,
                    "intro",
                    episode.Path,
                    0,
                    introLen,
                    cancellationToken).ConfigureAwait(false);

                var window = CreditsWindow.WindowSeconds(runtime);
                var creditsRegion = CreditsAnalysisConstants.CreditsFingerprintRegion(runtime);
                var creditsStart = CreditsFingerprintTiming.CreditsWindowStart(runtime, window);
                creditsFps[itemId] = await ffmpeg.FingerprintEpisodeAsync(
                    itemId,
                    creditsRegion,
                    episode.Path,
                    creditsStart,
                    runtime - creditsStart,
                    cancellationToken).ConfigureAwait(false);

                media.Add(new SeasonEpisodeMedia
                {
                    ItemId = itemId,
                    MediaPath = episode.Path,
                    RuntimeSeconds = runtime,
                    Chapters = episode.Chapters
                        .OrderBy(chapter => chapter.Start)
                        .Select(chapter => new EpisodeChapter { Name = chapter.Name, StartSeconds = chapter.Start })
                        .ToList(),
                });
            }

            if (media.Count == 0)
            {
                continue;
            }

            var detected = await engine.DetectSeasonAsync(media, introFps, creditsFps, policy, null, cancellationToken).ConfigureAwait(false);
            foreach (var episode in seasonEpisodes)
            {
                var itemId = GuidFromReferenceId(episode.ItemId);
                detected.TryGetValue(itemId, out var segments);
                output.Add(new AnalysisEpisodeResult
                {
                    ItemId = episode.ItemId,
                    Series = episode.Series,
                    SeasonId = episode.SeasonId,
                    Episode = episode.Episode,
                    Path = episode.Path,
                    Runtime = episode.Runtime,
                    Segments = (segments ?? []).Select(segment => new AnalyzedSegment
                    {
                        Type = segment.Type,
                        Start = segment.StartSeconds,
                        End = segment.EndSeconds,
                        Source = segment.Source.ToString(),
                    }).ToList(),
                });
            }
        }

        var json = JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(outputPath, json, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"Wrote {output.Count} episodes to {outputPath}");
        return 0;
    }

    private static Guid GuidFromReferenceId(string itemId)
    {
        var normalized = ReferenceItemId.Normalize(itemId);
        if (normalized.Length == 32 && Guid.TryParseExact(normalized, "N", out var guid))
        {
            return guid;
        }

        if (Guid.TryParse(itemId, out guid))
        {
            return guid;
        }

        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(itemId));
        return new Guid(hash);
    }
}