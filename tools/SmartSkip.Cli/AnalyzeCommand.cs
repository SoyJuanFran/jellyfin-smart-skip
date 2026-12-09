// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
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

    private static readonly JsonSerializerOptions OutputJsonOptions = new() { WriteIndented = true };

    public static async Task<int> RunAsync(
        string referencePath,
        string? seriesFilter,
        IReadOnlySet<string>? seasonFilter,
        string outputPath,
        string progressPath,
        bool fresh,
        bool? enforceIntroConsensus,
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

        var seasonGroups = reference
            .GroupBy(episode => episode.SeasonId)
            .Select(group => group.OrderBy(episode => episode.Episode).ToList())
            .ToList();

        var output = new List<AnalysisEpisodeResult>();
        if (!fresh && File.Exists(outputPath))
        {
            try
            {
                output = JsonSerializer.Deserialize<List<AnalysisEpisodeResult>>(File.ReadAllText(outputPath)) ?? [];
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Could not load existing output (starting fresh): {ex.Message}");
                output = [];
            }
        }

        var completedIds = AnalyzeResume.CompletedItemIds(output);
        var skipped = AnalyzeProgressWriter.TryLoad(progressPath)?.SkippedEpisodes ?? [];

        var progress = AnalyzeProgressWriter.TryLoad(progressPath) ?? new AnalyzeProgressFile
        {
            StartedUtc = DateTime.UtcNow,
            PluginAnalysisVersion = AnalysisVersion.Current,
        };
        if (fresh || progress.StartedUtc == default)
        {
            progress.StartedUtc = DateTime.UtcNow;
        }

        progress.PluginAnalysisVersion = AnalysisVersion.Current;
        progress.SeasonsTotal = seasonGroups.Count;
        progress.EpisodesTotal = reference.Count;
        progress.SkippedEpisodes = skipped;

        var config = new PluginConfiguration();
        if (enforceIntroConsensus == true)
        {
            config.EnforceSeasonIntroConsensus = true;
        }

        var chapterAnalyzer = new ChapterSegmentAnalyzer(config);
        var blackFrames = new BlackFrameCreditsAnalyzer(ffmpeg, NullLogger<BlackFrameCreditsAnalyzer>.Instance);
        var engine = new SeasonDetectionEngine(blackFrames, chapterAnalyzer, NullLogger<SeasonDetectionEngine>.Instance);
        var policy = DetectionPolicy.FromConfiguration(config);

        var seasonsDone = 0;
        var seasonDurations = new List<double>();

        foreach (var seasonEpisodes in seasonGroups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seasonEpisodes.Count == 0)
            {
                continue;
            }

            var seasonId = seasonEpisodes[0].SeasonId;
            var seriesName = seasonEpisodes[0].Series;
            progress.CurrentSeries = seriesName;
            progress.CurrentSeasonId = seasonId;

            if (AnalyzeResume.IsSeasonComplete(seasonEpisodes, completedIds))
            {
                seasonsDone++;
                progress.SeasonsDone = seasonsDone;
                progress.EpisodesDone = completedIds.Count;
                UpdateEta(progress, seasonDurations, seasonsDone, seasonGroups.Count);
                await AnalyzeProgressWriter.WriteAtomicAsync(progressPath, progress, cancellationToken).ConfigureAwait(false);
                Console.WriteLine($"[skip] {seriesName} {seasonId} ({seasonEpisodes.Count} ep) — already in output");
                Console.Out.Flush();
                continue;
            }

            var sw = Stopwatch.StartNew();
            List<AnalysisEpisodeResult> seasonOutput;
            try
            {
                seasonOutput = await AnalyzeOneSeasonAsync(
                    seasonEpisodes,
                    ffmpeg,
                    engine,
                    policy,
                    progress,
                    progressPath,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                progress.LastError = $"{seriesName} {seasonId}: {ex.Message}";
                Console.Error.WriteLine($"Season failed ({seriesName} {seasonId}): {ex.Message}");
                await RecordSkipSeasonAsync(progress, progressPath, seasonEpisodes, ex.Message, cancellationToken).ConfigureAwait(false);
                continue;
            }

            output = AnalyzeResume.MergeSeasonResults(output, seasonId, seasonOutput);
            completedIds = AnalyzeResume.CompletedItemIds(output);
            await WriteOutputAtomicAsync(output, outputPath, cancellationToken).ConfigureAwait(false);

            seasonsDone++;
            progress.SeasonsDone = seasonsDone;
            progress.EpisodesDone = completedIds.Count;
            progress.LastError = null;
            seasonDurations.Add(sw.Elapsed.TotalSeconds);
            UpdateEta(progress, seasonDurations, seasonsDone, seasonGroups.Count);
            await AnalyzeProgressWriter.WriteAtomicAsync(progressPath, progress, cancellationToken).ConfigureAwait(false);

            Console.WriteLine(
                $"[done] {seriesName} {seasonId} ({seasonOutput.Count}/{seasonEpisodes.Count} ep) in {sw.Elapsed.TotalSeconds:F1}s");
            Console.Out.Flush();
        }

        await WriteOutputAtomicAsync(output, outputPath, cancellationToken).ConfigureAwait(false);
        progress.EpisodesDone = completedIds.Count;
        progress.CurrentSeries = null;
        progress.CurrentSeasonId = null;
        await AnalyzeProgressWriter.WriteAtomicAsync(progressPath, progress, cancellationToken).ConfigureAwait(false);

        Console.WriteLine($"Wrote {output.Count} episodes to {outputPath}");
        return 0;
    }

    private static async Task<List<AnalysisEpisodeResult>> AnalyzeOneSeasonAsync(
        IReadOnlyList<ReferenceEpisode> seasonEpisodes,
        CliFfmpegService ffmpeg,
        SeasonDetectionEngine engine,
        DetectionPolicy policy,
        AnalyzeProgressFile progress,
        string progressPath,
        CancellationToken cancellationToken)
    {
        var introFps = new Dictionary<Guid, uint[]>();
        var creditsFps = new Dictionary<Guid, uint[]>();
        var media = new List<SeasonEpisodeMedia>();
        var seasonResults = new List<AnalysisEpisodeResult>();

        foreach (var episode in seasonEpisodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(episode.Path))
            {
                await RecordSkippedEpisodeAsync(progress, progressPath, episode, "missing file", cancellationToken).ConfigureAwait(false);
                seasonResults.Add(EmptyResult(episode));
                continue;
            }

            var itemId = GuidFromReferenceId(episode.ItemId);
            var fingerprintFailed = false;

            try
            {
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
            }
            catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or IOException)
            {
                fingerprintFailed = true;
                progress.LastError = $"{episode.Series} S?E{episode.Episode}: {ex.Message}";
                await RecordSkippedEpisodeAsync(progress, progressPath, episode, $"fingerprint: {ex.Message}", cancellationToken).ConfigureAwait(false);
            }

            if (!fingerprintFailed)
            {
                media.Add(new SeasonEpisodeMedia
                {
                    ItemId = itemId,
                    MediaPath = episode.Path,
                    RuntimeSeconds = episode.Runtime,
                    Chapters = episode.Chapters
                        .OrderBy(chapter => chapter.Start)
                        .Select(chapter => new EpisodeChapter { Name = chapter.Name, StartSeconds = chapter.Start })
                        .ToList(),
                });
            }
            else
            {
                seasonResults.Add(EmptyResult(episode));
            }
        }

        Dictionary<Guid, List<DetectionSegmentResult>> detected = [];
        if (media.Count > 0)
        {
            try
            {
                detected = await engine.DetectSeasonAsync(media, introFps, creditsFps, policy, null, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                progress.LastError = $"detect {seasonEpisodes[0].SeasonId}: {ex.Message}";
                foreach (var episode in seasonEpisodes)
                {
                    if (seasonResults.Any(result => result.ItemId.Equals(episode.ItemId, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    await RecordSkippedEpisodeAsync(progress, progressPath, episode, $"season detect: {ex.Message}", cancellationToken).ConfigureAwait(false);
                    seasonResults.Add(EmptyResult(episode));
                }

                return seasonResults;
            }
        }

        foreach (var episode in seasonEpisodes)
        {
            if (seasonResults.Any(result => result.ItemId.Equals(episode.ItemId, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var itemId = GuidFromReferenceId(episode.ItemId);
            detected.TryGetValue(itemId, out var segments);
            seasonResults.Add(new AnalysisEpisodeResult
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

        return seasonResults;
    }

    private static AnalysisEpisodeResult EmptyResult(ReferenceEpisode episode) =>
        new()
        {
            ItemId = episode.ItemId,
            Series = episode.Series,
            SeasonId = episode.SeasonId,
            Episode = episode.Episode,
            Path = episode.Path,
            Runtime = episode.Runtime,
            Segments = [],
        };

    private static async Task RecordSkippedEpisodeAsync(
        AnalyzeProgressFile progress,
        string progressPath,
        ReferenceEpisode episode,
        string reason,
        CancellationToken cancellationToken)
    {
        progress.SkippedEpisodes.Add(new SkippedEpisodeRecord
        {
            ItemId = episode.ItemId,
            Series = episode.Series,
            SeasonId = episode.SeasonId,
            Episode = episode.Episode,
            Reason = reason,
            Utc = DateTime.UtcNow,
        });
        await AnalyzeProgressWriter.WriteAtomicAsync(progressPath, progress, cancellationToken).ConfigureAwait(false);
        Console.Error.WriteLine($"Skipped {episode.Series} E{episode.Episode}: {reason}");
    }

    private static async Task RecordSkipSeasonAsync(
        AnalyzeProgressFile progress,
        string progressPath,
        IReadOnlyList<ReferenceEpisode> seasonEpisodes,
        string reason,
        CancellationToken cancellationToken)
    {
        foreach (var episode in seasonEpisodes)
        {
            progress.SkippedEpisodes.Add(new SkippedEpisodeRecord
            {
                ItemId = episode.ItemId,
                Series = episode.Series,
                SeasonId = episode.SeasonId,
                Episode = episode.Episode,
                Reason = reason,
                Utc = DateTime.UtcNow,
            });
        }

        await AnalyzeProgressWriter.WriteAtomicAsync(progressPath, progress, cancellationToken).ConfigureAwait(false);
    }

    private static void UpdateEta(AnalyzeProgressFile progress, List<double> seasonDurations, int seasonsDone, int seasonsTotal)
    {
        if (seasonDurations.Count == 0 || seasonsDone >= seasonsTotal)
        {
            progress.EstimatedRemainingSeconds = 0;
            return;
        }

        var avg = seasonDurations.Average();
        progress.EstimatedRemainingSeconds = avg * (seasonsTotal - seasonsDone);
    }

    private static async Task WriteOutputAtomicAsync(
        List<AnalysisEpisodeResult> output,
        string outputPath,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(output, OutputJsonOptions);
        await AtomicFile.WriteTextAsync(outputPath, json, cancellationToken).ConfigureAwait(false);
    }

    internal static Guid GuidFromReferenceId(string itemId)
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