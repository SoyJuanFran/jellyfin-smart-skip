// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Configuration;
using Jellyfin.Plugin.SmartSkip.FFmpeg;
using Jellyfin.Plugin.SmartSkip.Models;
using Jellyfin.Plugin.SmartSkip.Storage;
using MediaBrowser.Controller.Entities;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class SeasonAnalysisService
{
    private const double IntroAnalysisPercent = 25.0;
    private const double IntroAnalysisMaxSeconds = 600.0;
    private const double MinimumEpisodeRuntimeSeconds = 300.0;

    private readonly ILibraryManager _libraryManager;
    private readonly SegmentJsonStore _store;
    private readonly FingerprintCache _fingerprints;
    private readonly FfmpegChromaprintService _ffmpeg;
    private readonly BlackFrameCreditsAnalyzer _blackFrameCredits;
    private readonly SegmentPublishService _publisher;
    private readonly ILogger<SeasonAnalysisService> _logger;

    public SeasonAnalysisService(
        ILibraryManager libraryManager,
        SegmentJsonStore store,
        FingerprintCache fingerprints,
        FfmpegChromaprintService ffmpeg,
        BlackFrameCreditsAnalyzer blackFrameCredits,
        SegmentPublishService publisher,
        ILogger<SeasonAnalysisService> logger)
    {
        _libraryManager = libraryManager;
        _store = store;
        _fingerprints = fingerprints;
        _ffmpeg = ffmpeg;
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
        var creditsWindowSeconds = CreditsAnalysisConstants.DefaultCreditsWindowSeconds;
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

        _blackFrameCredits.ResetSeasonState();

        var stats = new SeasonDetectionStats();
        var introFps = new Dictionary<Guid, uint[]>();
        var creditsFps = new Dictionary<Guid, uint[]>();
        var seasonHasNewOrChangedMedia = false;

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
                LoadCachedFingerprints(episode.Id, config, introFps, creditsFps);
                continue;
            }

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
                    var creditsStart = CreditsFingerprintTiming.CreditsWindowStart(runtime, creditsWindowSeconds);
                    var creditsLen = runtime - creditsStart;
                    creditsFps[episode.Id] = await GetOrExtractFingerprintAsync(
                        episode.Id, path, CreditsAnalysisConstants.CreditsFingerprintRegion, creditsStart, creditsLen, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Fingerprint failed for {Episode}", episode.Name);
            }
        }

        var options = new FingerprintComparisonOptions();
        var introCandidates = new Dictionary<Guid, List<TimeRangeSeconds>>();
        var creditsCandidates = new Dictionary<Guid, List<TimeRangeSeconds>>();

        for (var i = 0; i < episodes.Count; i++)
        {
            for (var j = i + 1; j < episodes.Count; j++)
            {
                var epA = episodes[i];
                var epB = episodes[j];
                if (introFps.TryGetValue(epA.Id, out var fpA) && introFps.TryGetValue(epB.Id, out var fpB))
                {
                    var (lhs, rhs) = ChromaprintFingerprintComparer.Compare(fpA, fpB, FingerprintComparisonMode.Introduction, options);
                    if (lhs.Valid)
                    {
                        AddCandidate(introCandidates, epA.Id, lhs);
                        AddCandidate(introCandidates, epB.Id, rhs);
                    }
                }

                if (creditsFps.TryGetValue(epA.Id, out var cA) && creditsFps.TryGetValue(epB.Id, out var cB))
                {
                    var (lhs, rhs) = ChromaprintFingerprintComparer.Compare(cA, cB, FingerprintComparisonMode.Credits, options);
                    if (!lhs.Valid)
                    {
                        continue;
                    }

                    if (TryGetRuntimeSeconds(epA, out var durA))
                    {
                        var windowA = CreditsFingerprintTiming.CreditsWindowStart(durA, creditsWindowSeconds);
                        var abs = CreditsFingerprintTiming.ToAbsoluteCreditsRange(windowA, lhs, durA);
                        if (abs.Valid)
                        {
                            AddCandidate(creditsCandidates, epA.Id, abs);
                        }
                    }

                    if (TryGetRuntimeSeconds(epB, out var durB))
                    {
                        var windowB = CreditsFingerprintTiming.CreditsWindowStart(durB, creditsWindowSeconds);
                        var abs = CreditsFingerprintTiming.ToAbsoluteCreditsRange(windowB, rhs, durB);
                        if (abs.Valid)
                        {
                            AddCandidate(creditsCandidates, epB.Id, abs);
                        }
                    }
                }
            }
        }

        var eligibleEpisodes = episodes.Where(episode =>
        {
            if (!LibraryFilterService.ItemInSelectedLibraries(_libraryManager, episode, config.SelectedLibraries))
            {
                return false;
            }

            if (!TryGetMediaFile(episode, out _, out _))
            {
                return false;
            }

            return TryGetRuntimeSeconds(episode, out _);
        }).ToList();

        var introFpEpisodeCount = eligibleEpisodes.Count(episode => introFps.ContainsKey(episode.Id));
        var creditsFpEpisodeCount = eligibleEpisodes.Count(episode => creditsFps.ContainsKey(episode.Id));

        var introPass1 = new Dictionary<Guid, TimeRangeSeconds>();
        var creditsPass1 = new Dictionary<Guid, (TimeRangeSeconds Range, double Runtime)>();
        foreach (var episode in eligibleEpisodes)
        {
            if (!TryGetRuntimeSeconds(episode, out var runtimeForMedian))
            {
                continue;
            }

            if (introCandidates.TryGetValue(episode.Id, out var introListForMedian))
            {
                introPass1[episode.Id] = ChromaprintFingerprintComparer.SelectIntroCandidate(
                    introListForMedian,
                    options,
                    introFpEpisodeCount);
            }

            if (creditsCandidates.TryGetValue(episode.Id, out var credListForMedian))
            {
                var credRange = ChromaprintFingerprintComparer.SelectCreditsRange(
                    credListForMedian,
                    runtimeForMedian,
                    options,
                    creditsFpEpisodeCount);
                creditsPass1[episode.Id] = (credRange, runtimeForMedian);
            }
        }

        var medianIntroDuration = CandidateDensityVoting.Median(
            introPass1.Values.Where(range => range.Valid).Select(range => range.Duration).ToList());
        var medianCreditsLength = CandidateDensityVoting.Median(
            creditsPass1.Values
                .Where(entry => entry.Range.Valid)
                .Select(entry => entry.Runtime - entry.Range.Start)
                .ToList());
        var medianCreditsStart = CandidateDensityVoting.Median(
            creditsPass1.Values.Where(entry => entry.Range.Valid).Select(entry => entry.Range.Start).ToList());
        var consensusIntroDuration = medianIntroDuration > 0 ? (double?)medianIntroDuration : null;
        var consensusCreditsStart = medianCreditsStart > 0 ? (double?)medianCreditsStart : null;

        var processed = 0;
        foreach (var episode in eligibleEpisodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGetMediaFile(episode, out var path, out var fileInfo))
            {
                continue;
            }

            if (!TryGetRuntimeSeconds(episode, out var runtime))
            {
                continue;
            }

            var fileUnchanged = !force && _store.IsUnchanged(episode.Id, path, fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks);
            if (fileUnchanged && !seasonHasNewOrChangedMedia)
            {
                processed++;
                ReportSeasonProgress(progress, processed, eligibleEpisodes.Count);
                continue;
            }

            TimeRangeSeconds introByEpisode;
            if (introCandidates.TryGetValue(episode.Id, out var introList))
            {
                var (introRange, _) = ChromaprintFingerprintComparer.SelectIntroCandidateWithVotes(
                    introList,
                    options,
                    introFpEpisodeCount,
                    consensusIntroDuration);
                introByEpisode = SeasonCandidateConsistency.RefineIntroSelection(
                    introRange,
                    introList,
                    medianIntroDuration,
                    options);
            }
            else
            {
                introByEpisode = new TimeRangeSeconds();
            }

            TimeRangeSeconds creditsByEpisode;
            if (creditsCandidates.TryGetValue(episode.Id, out var credList))
            {
                var (creditsRange, creditsVotes) = ChromaprintFingerprintComparer.SelectCreditsRangeWithVotes(
                    credList,
                    runtime,
                    options,
                    creditsFpEpisodeCount,
                    consensusCreditsStart);
                creditsByEpisode = SeasonCandidateConsistency.RefineCreditsSelection(
                    creditsRange,
                    creditsVotes,
                    credList,
                    runtime,
                    medianCreditsLength,
                    options);
            }
            else
            {
                creditsByEpisode = new TimeRangeSeconds();
            }

            var introMap = introByEpisode.Valid
                ? new Dictionary<Guid, TimeRangeSeconds> { [episode.Id] = introByEpisode }
                : new Dictionary<Guid, TimeRangeSeconds>();
            var creditsMap = creditsByEpisode.Valid
                ? new Dictionary<Guid, TimeRangeSeconds> { [episode.Id] = creditsByEpisode }
                : new Dictionary<Guid, TimeRangeSeconds>();

            var segments = await BuildSegmentsAsync(
                    episode, config, introMap, creditsMap, runtime, path, creditsWindowSeconds, stats, cancellationToken)
                .ConfigureAwait(false);

            var previous = _store.Load(episode.Id);
            if (fileUnchanged && previous is not null && SegmentsEquivalent(previous.Segments, segments))
            {
                processed++;
                ReportSeasonProgress(progress, processed, eligibleEpisodes.Count);
                continue;
            }

            var record = new ItemAnalysisRecord
            {
                ItemId = episode.Id,
                MediaPath = path,
                FileSize = fileInfo.Length,
                LastWriteTimeUtcTicks = fileInfo.LastWriteTimeUtc.Ticks,
                AnalyzedUtc = DateTime.UtcNow,
                Segments = segments,
            };
            _store.Save(record);
            await _publisher.PublishItemAsync(episode, cancellationToken).ConfigureAwait(false);
            processed++;
            ReportSeasonProgress(progress, processed, eligibleEpisodes.Count);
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
        var creditsWindowSeconds = CreditsAnalysisConstants.DefaultCreditsWindowSeconds;
        var creditsWindowStart = CreditsFingerprintTiming.CreditsWindowStart(runtime, creditsWindowSeconds);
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
            Segments = segments,
        });
        await _publisher.PublishItemAsync(movie, cancellationToken).ConfigureAwait(false);
        progress?.Report(100);
    }

    private async Task<List<StoredSegment>> BuildSegmentsAsync(
        Episode episode,
        PluginConfiguration config,
        Dictionary<Guid, TimeRangeSeconds> intros,
        Dictionary<Guid, TimeRangeSeconds> credits,
        double runtime,
        string path,
        double creditsWindowSeconds,
        SeasonDetectionStats stats,
        CancellationToken cancellationToken)
    {
        var segments = new List<StoredSegment>();
        var options = new FingerprintComparisonOptions();

        if (config.DetectIntros && intros.TryGetValue(episode.Id, out var intro))
        {
            var merged = ChromaprintFingerprintComparer.MergeIntroCandidates([intro], options);
            if (merged.Valid)
            {
                segments.Add(new StoredSegment { Type = "Intro", StartSeconds = merged.Start, EndSeconds = merged.End });
                stats.IntroChromaprint++;
            }
        }

        if (config.DetectCredits && credits.TryGetValue(episode.Id, out var cred) && cred.Valid)
        {
            segments.Add(new StoredSegment { Type = "Outro", StartSeconds = cred.Start, EndSeconds = cred.End });
            stats.CreditsChromaprint++;
        }
        else if (config.DetectCredits)
        {
            try
            {
                var creditsWindowStart = CreditsFingerprintTiming.CreditsWindowStart(runtime, creditsWindowSeconds);
                var credit = await _blackFrameCredits.DetectCreditsAsync(
                    path,
                    runtime,
                    creditsWindowStart,
                    options.MinimumCreditsDuration,
                    BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
                    cancellationToken).ConfigureAwait(false);
                if (credit is { Valid: true } range)
                {
                    segments.Add(new StoredSegment { Type = "Outro", StartSeconds = range.Start, EndSeconds = range.End });
                    stats.CreditsBlackFrame++;
                }
                else
                {
                    stats.NoCredits++;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Black-frame credits fallback failed for {Episode}", episode.Name);
                stats.NoCredits++;
            }
        }

        return segments;
    }

    private static void ReportSeasonProgress(IProgress<double>? progress, int done, int total)
    {
        if (progress is null || total == 0)
        {
            return;
        }

        progress.Report((double)done / total * 100);
    }

    private static void AddCandidate(Dictionary<Guid, List<TimeRangeSeconds>> map, Guid episodeId, TimeRangeSeconds range)
    {
        if (!map.TryGetValue(episodeId, out var list))
        {
            list = [];
            map[episodeId] = list;
        }

        list.Add(range);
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
        PluginConfiguration config,
        Dictionary<Guid, uint[]> introFps,
        Dictionary<Guid, uint[]> creditsFps)
    {
        if (config.DetectIntros && _fingerprints.TryLoad(episodeId, "intro") is uint[] intro)
        {
            introFps[episodeId] = intro;
        }

        if (config.DetectCredits && _fingerprints.TryLoad(episodeId, CreditsAnalysisConstants.CreditsFingerprintRegion) is uint[] cred)
        {
            creditsFps[episodeId] = cred;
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