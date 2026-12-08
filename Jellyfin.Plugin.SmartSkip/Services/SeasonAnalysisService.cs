// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Configuration;
using Jellyfin.Plugin.SmartSkip.FFmpeg;
using Jellyfin.Plugin.SmartSkip.Models;
using Jellyfin.Plugin.SmartSkip.Storage;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Entities;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class SeasonAnalysisService
{
    private const double IntroAnalysisPercent = 25.0;
    private const double IntroAnalysisMaxSeconds = 600.0;
    private const double MinimumEpisodeRuntimeSeconds = 300.0;

    private readonly ILibraryManager _libraryManager;
    private readonly IChapterManager _chapterManager;
    private readonly SegmentJsonStore _store;
    private readonly FingerprintCache _fingerprints;
    private readonly FfmpegChromaprintService _ffmpeg;
    private readonly SeasonDetectionEngine _detectionEngine;
    private readonly BlackFrameCreditsAnalyzer _blackFrameCredits;
    private readonly SegmentPublishService _publisher;
    private readonly ILogger<SeasonAnalysisService> _logger;

    public SeasonAnalysisService(
        ILibraryManager libraryManager,
        IChapterManager chapterManager,
        SegmentJsonStore store,
        FingerprintCache fingerprints,
        FfmpegChromaprintService ffmpeg,
        SeasonDetectionEngine detectionEngine,
        BlackFrameCreditsAnalyzer blackFrameCredits,
        SegmentPublishService publisher,
        ILogger<SeasonAnalysisService> logger)
    {
        _libraryManager = libraryManager;
        _chapterManager = chapterManager;
        _store = store;
        _fingerprints = fingerprints;
        _ffmpeg = ffmpeg;
        _detectionEngine = detectionEngine;
        _blackFrameCredits = blackFrameCredits;
        _publisher = publisher;
        _logger = logger;
    }

    public async Task AnalyzeSeasonAsync(
        Season season,
        bool force,
        CancellationToken cancellationToken,
        IProgress<double>? progress = null)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var episodes = _libraryManager.GetItemList(new InternalItemsQuery
        {
            ParentId = season.Id,
            IncludeItemTypes = [BaseItemKind.Episode],
            Recursive = true,
        }).OfType<Episode>().OrderBy(e => e.IndexNumber ?? 0).ToList();

        if (episodes.Count == 0)
        {
            return;
        }

        var introFps = new Dictionary<Guid, uint[]>();
        var creditsFps = new Dictionary<Guid, uint[]>();
        var seasonHasNewOrChangedMedia = false;
        var seasonMedia = new List<SeasonEpisodeMedia>();

        foreach (var episode in episodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!LibraryFilterService.ItemInSelectedLibraries(_libraryManager, episode, config.SelectedLibraries))
            {
                continue;
            }

            if (!TryGetMediaFile(episode, out var path, out var fileInfo))
            {
                continue;
            }

            if (!TryGetRuntimeSeconds(episode, out var runtime))
            {
                _logger.LogDebug("Skipping {Episode}: missing or short runtime", episode.Name);
                continue;
            }

            var unchanged = !force && _store.IsUnchanged(episode.Id, path, fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks);
            if (unchanged)
            {
                LoadCachedFingerprints(episode.Id, runtime, config, introFps, creditsFps);
            }
            else
            {
                seasonHasNewOrChangedMedia = true;
                try
                {
                    if (config.DetectIntros)
                    {
                        var introLen = Math.Min(runtime * (IntroAnalysisPercent / 100.0), IntroAnalysisMaxSeconds);
                        introFps[episode.Id] = await GetOrExtractFingerprintAsync(
                            episode.Id, path, "intro", 0, introLen, cancellationToken).ConfigureAwait(false);
                    }

                    if (config.DetectCredits)
                    {
                        var window = CreditsWindow.WindowSeconds(runtime);
                        var creditsStart = CreditsFingerprintTiming.CreditsWindowStart(runtime, window);
                        var creditsLen = runtime - creditsStart;
                        var region = CreditsAnalysisConstants.CreditsFingerprintRegion(runtime);
                        creditsFps[episode.Id] = await GetOrExtractFingerprintAsync(
                            episode.Id, path, region, creditsStart, creditsLen, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Fingerprint failed for {Episode}", episode.Name);
                }
            }

            seasonMedia.Add(new SeasonEpisodeMedia
            {
                ItemId = episode.Id,
                MediaPath = path,
                RuntimeSeconds = runtime,
                Chapters = LoadChapters(episode.Id),
            });
        }

        if (seasonMedia.Count == 0)
        {
            return;
        }

        var stats = new SeasonDetectionStatsSink();
        var detected = await _detectionEngine.DetectSeasonAsync(
            seasonMedia,
            introFps,
            creditsFps,
            DetectionPolicy.FromConfiguration(config),
            stats,
            cancellationToken).ConfigureAwait(false);

        var processed = 0;
        foreach (var episode in episodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!LibraryFilterService.ItemInSelectedLibraries(_libraryManager, episode, config.SelectedLibraries))
            {
                continue;
            }

            if (!TryGetMediaFile(episode, out var path, out var fileInfo))
            {
                continue;
            }

            if (!TryGetRuntimeSeconds(episode, out _))
            {
                continue;
            }

            if (!detected.TryGetValue(episode.Id, out var segmentResults))
            {
                continue;
            }

            var segments = segmentResults.Select(result => result.ToStoredSegment()).ToList();
            var fileUnchanged = !force && _store.IsUnchanged(episode.Id, path, fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks);
            if (fileUnchanged && !seasonHasNewOrChangedMedia)
            {
                processed++;
                ReportSeasonProgress(progress, processed, seasonMedia.Count);
                continue;
            }

            var previous = _store.Load(episode.Id);
            if (fileUnchanged && previous is not null && SegmentsEquivalent(previous.Segments, segments))
            {
                processed++;
                ReportSeasonProgress(progress, processed, seasonMedia.Count);
                continue;
            }

            var record = new ItemAnalysisRecord
            {
                ItemId = episode.Id,
                MediaPath = path,
                FileSize = fileInfo.Length,
                LastWriteTimeUtcTicks = fileInfo.LastWriteTimeUtc.Ticks,
                AnalyzedUtc = DateTime.UtcNow,
                AnalysisVersion = AnalysisVersion.Current,
                Segments = segments,
            };
            _store.Save(record);
            await _publisher.PublishItemAsync(episode, cancellationToken).ConfigureAwait(false);
            processed++;
            ReportSeasonProgress(progress, processed, seasonMedia.Count);
        }

        _logger.LogInformation(
            "Season {Season}: intros via chromaprint {IntroChromaprint}, credits via chromaprint {CreditsChromaprint}, credits via black frames {CreditsBlackFrame}, episodes without credits {NoCredits}",
            season.Name,
            stats.IntroChromaprint,
            stats.CreditsChromaprint,
            stats.CreditsBlackFrame,
            stats.NoCredits);
    }

    public async Task AnalyzeMovieAsync(
        Movie movie,
        bool force,
        CancellationToken cancellationToken,
        IProgress<double>? progress = null)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        if (!config.DetectCreditsInMovies)
        {
            return;
        }

        if (!LibraryFilterService.ItemInSelectedLibraries(_libraryManager, movie, config.SelectedLibraries))
        {
            return;
        }

        if (!TryGetMediaFile(movie, out var path, out var fileInfo))
        {
            return;
        }

        if (!force && _store.IsUnchanged(movie.Id, path, fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks))
        {
            return;
        }

        if (!TryGetRuntimeSeconds(movie, out var runtime))
        {
            _logger.LogDebug("Skipping movie {Name}: missing or short runtime", movie.Name);
            return;
        }

        _blackFrameCredits.ResetSeasonState();
        var creditsWindowStart = CreditsFingerprintTiming.CreditsWindowStart(runtime);
        var options = new FingerprintComparisonOptions();
        var credit = await _blackFrameCredits.DetectCreditsAsync(
            path,
            runtime,
            creditsWindowStart,
            options.MinimumCreditsDuration,
            BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
            cancellationToken).ConfigureAwait(false);

        var segments = new List<StoredSegment>();
        if (credit is { Valid: true } range)
        {
            segments.Add(new StoredSegment { Type = "Outro", StartSeconds = range.Start, EndSeconds = range.End });
        }

        _store.Save(new ItemAnalysisRecord
        {
            ItemId = movie.Id,
            MediaPath = path,
            FileSize = fileInfo.Length,
            LastWriteTimeUtcTicks = fileInfo.LastWriteTimeUtc.Ticks,
            AnalyzedUtc = DateTime.UtcNow,
            AnalysisVersion = AnalysisVersion.Current,
            Segments = segments,
        });
        await _publisher.PublishItemAsync(movie, cancellationToken).ConfigureAwait(false);
        progress?.Report(100);
    }

    private IReadOnlyList<EpisodeChapter> LoadChapters(Guid itemId)
    {
        try
        {
            return _chapterManager.GetChapters(itemId)
                .OrderBy(chapter => chapter.StartPositionTicks)
                .Select(chapter => new EpisodeChapter
                {
                    Name = chapter.Name ?? string.Empty,
                    StartSeconds = TimeSpan.FromTicks(chapter.StartPositionTicks).TotalSeconds,
                })
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not load chapters for {ItemId}", itemId);
            return [];
        }
    }

    private static void ReportSeasonProgress(IProgress<double>? progress, int done, int total)
    {
        if (progress is null || total == 0)
        {
            return;
        }

        progress.Report((double)done / total * 100);
    }

    private static bool SegmentsEquivalent(IReadOnlyList<StoredSegment> left, IReadOnlyList<StoredSegment> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            var a = left[i];
            var b = right[i];
            if (!string.Equals(a.Type, b.Type, StringComparison.OrdinalIgnoreCase)
                || Math.Abs(a.StartSeconds - b.StartSeconds) > 0.05
                || Math.Abs(a.EndSeconds - b.EndSeconds) > 0.05)
            {
                return false;
            }
        }

        return true;
    }

    private void LoadCachedFingerprints(
        Guid episodeId,
        double runtimeSeconds,
        PluginConfiguration config,
        Dictionary<Guid, uint[]> introFps,
        Dictionary<Guid, uint[]> creditsFps)
    {
        if (config.DetectIntros && _fingerprints.TryLoad(episodeId, "intro") is uint[] intro)
        {
            introFps[episodeId] = intro;
        }

        if (config.DetectCredits)
        {
            var region = CreditsAnalysisConstants.CreditsFingerprintRegion(runtimeSeconds);
            if (_fingerprints.TryLoad(episodeId, region) is uint[] cred)
            {
                creditsFps[episodeId] = cred;
            }
            else if (_fingerprints.TryLoad(episodeId, "credits-w450") is uint[] legacy)
            {
                creditsFps[episodeId] = legacy;
            }
        }
    }

    private async Task<uint[]> GetOrExtractFingerprintAsync(
        Guid itemId,
        string path,
        string region,
        double start,
        double duration,
        CancellationToken cancellationToken)
    {
        var cached = _fingerprints.TryLoad(itemId, region);
        if (cached is not null)
        {
            return cached;
        }

        var points = await _ffmpeg.FingerprintAsync(path, start, duration, cancellationToken).ConfigureAwait(false);
        _fingerprints.Save(itemId, region, points);
        return points;
    }

    private static bool TryGetMediaFile(BaseItem item, out string path, out FileInfo fileInfo)
    {
        path = item.Path ?? string.Empty;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            fileInfo = null!;
            return false;
        }

        fileInfo = new FileInfo(path);
        return true;
    }

    private static bool TryGetRuntimeSeconds(BaseItem item, out double runtimeSeconds)
    {
        if (!item.RunTimeTicks.HasValue)
        {
            runtimeSeconds = 0;
            return false;
        }

        runtimeSeconds = TimeSpan.FromTicks(item.RunTimeTicks.Value).TotalSeconds;
        if (runtimeSeconds < MinimumEpisodeRuntimeSeconds)
        {
            return false;
        }

        return true;
    }
}