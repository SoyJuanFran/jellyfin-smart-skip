// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public sealed class SeasonDetectionEngine
{
    private readonly BlackFrameCreditsAnalyzer _blackFrameCredits;
    private readonly ChapterSegmentAnalyzer _chapterAnalyzer;
    private readonly ILogger<SeasonDetectionEngine> _logger;

    public SeasonDetectionEngine(
        BlackFrameCreditsAnalyzer blackFrameCredits,
        ChapterSegmentAnalyzer chapterAnalyzer,
        ILogger<SeasonDetectionEngine> logger)
    {
        _blackFrameCredits = blackFrameCredits;
        _chapterAnalyzer = chapterAnalyzer;
        _logger = logger;
    }

    public async Task<Dictionary<Guid, List<DetectionSegmentResult>>> DetectSeasonAsync(
        IReadOnlyList<SeasonEpisodeMedia> episodes,
        IReadOnlyDictionary<Guid, uint[]> introFingerprints,
        IReadOnlyDictionary<Guid, uint[]> creditsFingerprints,
        DetectionPolicy policy,
        SeasonDetectionStatsSink? stats,
        CancellationToken cancellationToken)
    {
        _blackFrameCredits.ResetSeasonState();
        var options = policy.ComparisonOptions;
        var results = episodes.ToDictionary(episode => episode.ItemId, _ => new List<DetectionSegmentResult>());

        var introCandidates = BuildIntroCandidates(episodes, introFingerprints, options);
        var creditsCandidates = BuildCreditsCandidates(episodes, creditsFingerprints, options);

        var introFpCount = episodes.Count(episode => introFingerprints.ContainsKey(episode.ItemId));
        var creditsFpCount = episodes.Count(episode => creditsFingerprints.ContainsKey(episode.ItemId));

        var introPass1 = new Dictionary<Guid, TimeRangeSeconds>();
        var creditsPass1 = new Dictionary<Guid, (TimeRangeSeconds Range, double Runtime)>();
        foreach (var episode in episodes)
        {
            if (introCandidates.TryGetValue(episode.ItemId, out var introList))
            {
                introPass1[episode.ItemId] = ChromaprintFingerprintComparer.SelectIntroCandidate(introList, options, introFpCount);
            }

            if (creditsCandidates.TryGetValue(episode.ItemId, out var credList))
            {
                var credRange = ChromaprintFingerprintComparer.SelectCreditsRange(
                    credList,
                    episode.RuntimeSeconds,
                    options,
                    creditsFpCount);
                creditsPass1[episode.ItemId] = (credRange, episode.RuntimeSeconds);
            }
        }

        var validIntroPass1 = introPass1.Values.Where(range => range.Valid).ToList();
        var medianIntroDuration = CandidateDensityVoting.Median(
            validIntroPass1.Select(range => range.Duration).ToList());
        var medianIntroStart = CandidateDensityVoting.Median(
            validIntroPass1.Select(range => range.Start).ToList());
        var consensusIntroDuration = medianIntroDuration > 0 ? (double?)medianIntroDuration : null;
        var consensusIntroStart = medianIntroStart >= 0 && validIntroPass1.Count >= 3
            ? (double?)medianIntroStart
            : null;
        var applyIntroConsensus = policy.EnforceSeasonIntroConsensus
            && episodes.Count >= 3
            && validIntroPass1.Count >= 3;
        var introConsensus = applyIntroConsensus
            ? SeasonCandidateConsistency.TryComputeIntroConsensus(validIntroPass1)
            : null;
        var medianCreditsLength = CandidateDensityVoting.Median(
            creditsPass1.Values.Where(entry => entry.Range.Valid).Select(entry => entry.Runtime - entry.Range.Start).ToList());
        var medianCreditsStart = CandidateDensityVoting.Median(
            creditsPass1.Values.Where(entry => entry.Range.Valid).Select(entry => entry.Range.Start).ToList());
        var medianCreditsSegmentDuration = CandidateDensityVoting.Median(
            creditsPass1.Values.Where(entry => entry.Range.Valid).Select(entry => entry.Range.End - entry.Range.Start).ToList());
        var consensusCreditsStart = medianCreditsStart > 0 ? (double?)medianCreditsStart : null;
        var seasonBlackCreditSegmentDurations = creditsPass1.Values
            .Where(entry => entry.Range.Valid)
            .Select(entry => entry.Range.End - entry.Range.Start)
            .ToList();

        foreach (var episode in episodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segments = new List<DetectionSegmentResult>();

            if (policy.DetectIntros)
            {
                TimeRangeSeconds? chapterIntro = policy.UseChapterMarkers
                    ? _chapterAnalyzer.ResolveIntroFromChapters(episode.Chapters ?? [], episode.RuntimeSeconds, options)
                    : null;
                TimeRangeSeconds intro;
                SegmentDetectionSource introSource;
                var introVoteCount = 0;
                IReadOnlyList<TimeRangeSeconds>? episodeIntroCandidates = null;
                if (chapterIntro is { Valid: true })
                {
                    intro = chapterIntro;
                    introSource = SegmentDetectionSource.Chapter;
                }
                else if (introCandidates.TryGetValue(episode.ItemId, out var introList))
                {
                    episodeIntroCandidates = introList;
                    var (introRange, votes) = ChromaprintFingerprintComparer.SelectIntroCandidateWithVotes(
                        introList,
                        options,
                        introFpCount,
                        consensusIntroDuration);
                    introVoteCount = votes;
                    intro = SeasonCandidateConsistency.RefineIntroSelection(
                        introRange,
                        introList,
                        medianIntroDuration,
                        options);

                    introSource = SegmentDetectionSource.Chromaprint;
                }
                else
                {
                    intro = new TimeRangeSeconds();
                    introSource = SegmentDetectionSource.Chromaprint;
                }

                if (intro.Valid)
                {
                    if (introConsensus is IntroConsensusModel consensusModel)
                    {
                        intro = SeasonCandidateConsistency.ApplyIntroConsensus(
                            intro,
                            episodeIntroCandidates ?? [],
                            consensusModel,
                            introVoteCount,
                            options,
                            validIntroPass1);
                    }
                }

                if (intro.Valid)
                {
                    intro = SeasonCandidateConsistency.TrimColdOpenFingerprintOvershoot(intro, episodeIntroCandidates);
                }

                if (intro.Valid
                    && introSource == SegmentDetectionSource.Chromaprint
                    && introFingerprints.TryGetValue(episode.ItemId, out var probeIntroFp))
                {
                    var peerFps = episodes
                        .Where(other => other.ItemId != episode.ItemId)
                        .Select(other => introFingerprints.TryGetValue(other.ItemId, out var fp) ? fp : null)
                        .Where(fp => fp is { Length: > 0 })
                        .Cast<uint[]>()
                        .ToList();
                    if (peerFps.Count > 0)
                    {
                        var alignedPass1Durations = validIntroPass1
                            .Where(range => range.Valid
                                && Math.Abs(range.Start - intro.Start) <= 6.0)
                            .Select(range => range.Duration)
                            .ToList();
                        var peerTrimMedianDuration = alignedPass1Durations.Count >= 3
                            ? CandidateDensityVoting.Median(alignedPass1Durations)
                            : consensusIntroDuration;
                        intro = SeasonCandidateConsistency.TrimIntroEndByFingerprintPeerSupport(
                            intro,
                            probeIntroFp,
                            peerFps,
                            peerTrimMedianDuration,
                            options);
                    }
                }

                if (intro.Valid
                    && medianIntroDuration > 0
                    && policy.UseChapterMarkers)
                {
                    intro = SeasonCandidateConsistency.SnapIntroEndNearSeasonMedianBoundary(
                        intro,
                        medianIntroDuration,
                        medianIntroStart,
                        episode.Chapters,
                        options);
                }

                if (intro.Valid)
                {
                    var merged = ChromaprintFingerprintComparer.MergeIntroCandidates([intro], options);
                    if (merged.Valid)
                    {
                        segments.Add(new DetectionSegmentResult
                        {
                            Type = "Intro",
                            StartSeconds = merged.Start,
                            EndSeconds = merged.End,
                            Source = introSource,
                        });
                        if (stats is not null)
                        {
                            stats.IntroChromaprint++;
                        }
                    }
                }
            }

            if (policy.DetectCredits)
            {
                var previewFromChapter = policy.UseChapterMarkers
                    ? _chapterAnalyzer.ResolvePreviewFromChapters(episode.Chapters ?? [], episode.RuntimeSeconds, options)
                    : null;
                var recapFromChapter = policy.UseChapterMarkers
                    ? _chapterAnalyzer.ResolveRecapFromChapters(episode.Chapters ?? [], episode.RuntimeSeconds, options)
                    : null;

                if (recapFromChapter is { Valid: true })
                {
                    segments.Add(new DetectionSegmentResult
                    {
                        Type = "Recap",
                        StartSeconds = recapFromChapter.Start,
                        EndSeconds = recapFromChapter.End,
                        Source = SegmentDetectionSource.Chapter,
                    });
                }

                TimeRangeSeconds? chapterCredits = policy.UseChapterMarkers
                    ? _chapterAnalyzer.ResolveCreditsFromChapters(episode.Chapters ?? [], episode.RuntimeSeconds, options)
                    : null;

                TimeRangeSeconds chromaprintCredits = new();
                IReadOnlyList<TimeRangeSeconds>? episodeCredCandidates = null;
                if (creditsCandidates.TryGetValue(episode.ItemId, out var credList))
                {
                    episodeCredCandidates = credList;
                    var (creditsRange, creditsVotes) = ChromaprintFingerprintComparer.SelectCreditsRangeWithVotes(
                        credList,
                        episode.RuntimeSeconds,
                        options,
                        creditsFpCount,
                        consensusCreditsStart);
                    chromaprintCredits = SeasonCandidateConsistency.RefineCreditsSelection(
                        creditsRange,
                        creditsVotes,
                        credList,
                        episode.RuntimeSeconds,
                        medianCreditsLength,
                        consensusCreditsStart,
                        options,
                        medianCreditsSegmentDuration > 0 ? medianCreditsSegmentDuration : null);
                }

                var credits = new TimeRangeSeconds();
                var creditsSource = SegmentDetectionSource.Chromaprint;
                if (chapterCredits is { Valid: true })
                {
                    credits = chapterCredits;
                    creditsSource = SegmentDetectionSource.Chapter;
                }
                else
                {
                    TimeRangeSeconds? blackCredits = null;
                    try
                    {
                        var creditsWindowStart = CreditsFingerprintTiming.CreditsWindowStart(episode.RuntimeSeconds);
                        blackCredits = await _blackFrameCredits.DetectCreditsAsync(
                            episode.MediaPath,
                            episode.RuntimeSeconds,
                            creditsWindowStart,
                            options.MinimumCreditsDuration,
                            BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Black-frame credits failed for {Path}", episode.MediaPath);
                    }

                    if (chromaprintCredits.Valid && blackCredits is { Valid: true })
                    {
                        double? blackLeadDensity = null;
                        var blackLead = chromaprintCredits.Start - blackCredits.Start;
                        if (blackLead > CreditsSegmentMerge.MaximumBlackLeadBeforeChromaprintSeconds
                            && blackLead <= CreditsSegmentMerge.MaximumUniformBlackLeadBeforeChromaprintSeconds)
                        {
                            try
                            {
                                blackLeadDensity = await _blackFrameCredits.EstimateSustainedBlackLeadDensityAsync(
                                    episode.MediaPath,
                                    blackCredits.Start,
                                    chromaprintCredits.Start,
                                    BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
                                    BlackFrameCreditsAnalyzer.DefaultBlackFrameThreshold,
                                    cancellationToken).ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogDebug(ex, "Black lead density failed for {Path}", episode.MediaPath);
                            }
                        }

                        credits = CreditsSegmentMerge.CombineChromaprintAndBlackFrame(
                            chromaprintCredits,
                            blackCredits,
                            blackLeadDensity);
                        if (consensusCreditsStart is > 0
                            && credits.Start < consensusCreditsStart.Value - 30
                            && blackCredits.Start < chromaprintCredits.Start - CreditsSegmentMerge.MaximumBlackLeadBeforeChromaprintSeconds
                            && chromaprintCredits.Valid)
                        {
                            credits = chromaprintCredits;
                            creditsSource = SegmentDetectionSource.Chromaprint;
                        }
                        else
                        {
                            creditsSource = SegmentDetectionSource.Combined;
                        }

                        if (stats is not null)
                        {
                            stats.CreditsChromaprint++;
                            stats.CreditsBlackFrame++;
                        }
                    }
                    else if (chromaprintCredits.Valid)
                    {
                        credits = chromaprintCredits;
                        creditsSource = SegmentDetectionSource.Chromaprint;
                        if (stats is not null)
                        {
                            stats.CreditsChromaprint++;
                        }
                    }
                    else if (blackCredits is { Valid: true })
                    {
                        var medianLength = medianCreditsLength > 0 ? (double?)medianCreditsLength : null;
                        var evidenceCreditsStart = chromaprintCredits.Valid
                            ? (double?)chromaprintCredits.Start
                            : chapterCredits is { Valid: true }
                                ? chapterCredits.Start
                                : TryWeakChromaprintCreditsStart(episodeCredCandidates, options);
                        var previewHint = previewFromChapter?.Start
                            ?? _chapterAnalyzer.FindFirstChapterStart(
                                episode.Chapters ?? [],
                                episode.RuntimeSeconds,
                                ChapterSegmentMode.Preview,
                                blackCredits.Start,
                                options);
                        var blackForPlausibility = blackCredits;
                        if (previewHint is double previewCap
                            && previewCap > blackCredits.Start + 5)
                        {
                            blackForPlausibility = new TimeRangeSeconds(
                                blackCredits.Start,
                                Math.Min(blackCredits.End, previewCap));
                        }

                        if (!BlackFrameOnlyCreditsFilter.IsPlausible(
                            blackForPlausibility,
                            episode.RuntimeSeconds,
                            medianLength,
                            consensusCreditsStart,
                            chromaprintCredits.Valid,
                            evidenceCreditsStart,
                            previewHint,
                            medianCreditsSegmentDuration > 0 ? medianCreditsSegmentDuration : null))
                        {
                            blackCredits = null;
                        }

                        if (blackCredits is { Valid: true })
                        {
                            if (evidenceCreditsStart is double fingerprintStart
                                && blackCredits.Start < fingerprintStart - ReferenceScoring.HarmfulEarlyStartSeconds)
                            {
                                blackCredits = new TimeRangeSeconds(
                                    fingerprintStart - ReferenceScoring.HarmfulEarlyStartSeconds,
                                    blackCredits.End);
                            }

                            credits = blackCredits;
                            creditsSource = SegmentDetectionSource.BlackFrame;
                            if (stats is not null)
                            {
                                stats.CreditsBlackFrame++;
                            }
                        }
                        else
                        {
                            credits = new TimeRangeSeconds();
                            if (stats is not null)
                            {
                                stats.NoCredits++;
                            }
                        }
                    }
                    else
                    {
                        credits = new TimeRangeSeconds();
                        creditsSource = SegmentDetectionSource.Chromaprint;
                        if (stats is not null)
                        {
                            stats.NoCredits++;
                        }
                    }
                }

                if (credits.Valid
                    && creditsSource is SegmentDetectionSource.Combined
                        or SegmentDetectionSource.BlackFrame)
                {
                    var segmentMedian = ResolveCreditsSegmentMedianDuration(
                        medianCreditsSegmentDuration,
                        episodeCredCandidates,
                        creditsCandidates,
                        episode.ItemId,
                        seasonBlackCreditSegmentDurations,
                        options);
                    credits = SeasonCandidateConsistency.TrimCreditsSegmentEnd(
                        credits,
                        episode.RuntimeSeconds,
                        medianCreditsLength,
                        consensusCreditsStart,
                        segmentMedian > 0 ? segmentMedian : null);
                }

                if (credits.Valid
                    && creditsSource is SegmentDetectionSource.BlackFrame or SegmentDetectionSource.Combined)
                {
                    var chromaprintEvidenceStart = chromaprintCredits.Valid
                        ? (double?)chromaprintCredits.Start
                        : TryWeakChromaprintCreditsStart(episodeCredCandidates, options);
                    if (chromaprintEvidenceStart is double evidenceStart
                        && credits.Start < evidenceStart - ReferenceScoring.HarmfulEarlyStartSeconds)
                    {
                        credits = new TimeRangeSeconds(
                            evidenceStart - ReferenceScoring.HarmfulEarlyStartSeconds,
                            credits.End);
                    }
                }

                if (credits.Valid
                    && creditsSource is SegmentDetectionSource.BlackFrame or SegmentDetectionSource.Combined)
                {
                    seasonBlackCreditSegmentDurations.Add(credits.End - credits.Start);
                }

                if (credits.Valid)
                {
                    var previewStart = previewFromChapter?.Start
                        ?? _chapterAnalyzer.FindFirstChapterStart(
                            episode.Chapters ?? [],
                            episode.RuntimeSeconds,
                            ChapterSegmentMode.Preview,
                            credits.Start + 1,
                            options);
                    var combinedBeforeClamp = credits;
                    var matchedEnd = OutroEndPolicy.ResolveMatchedCreditsEnd(
                        chromaprintCredits,
                        chapterCredits,
                        combinedBeforeClamp,
                        episode.RuntimeSeconds);
                    credits = CreditsSegmentMerge.ClipOutroEndAtPreview(credits, previewStart, episode.RuntimeSeconds);
                    var blackFrameCreditsEvidence = creditsSource
                        is SegmentDetectionSource.BlackFrame
                        or SegmentDetectionSource.Combined;
                    credits = OutroEndPolicy.Apply(
                        credits,
                        matchedEnd,
                        previewStart,
                        episode.RuntimeSeconds,
                        blackFrameCreditsEvidence);

                    segments.Add(new DetectionSegmentResult
                    {
                        Type = "Outro",
                        StartSeconds = credits.Start,
                        EndSeconds = credits.End,
                        Source = creditsSource,
                    });
                }

                if (previewFromChapter is { Valid: true })
                {
                    segments.Add(new DetectionSegmentResult
                    {
                        Type = "Preview",
                        StartSeconds = previewFromChapter.Start,
                        EndSeconds = previewFromChapter.End,
                        Source = SegmentDetectionSource.Chapter,
                    });
                }
            }

            results[episode.ItemId] = segments;
        }

        if (medianCreditsSegmentDuration <= 0)
        {
            RetrimTailBlackOutrosBySeasonMedian(episodes, results);
        }

        return results;
    }

    private static void RetrimTailBlackOutrosBySeasonMedian(
        IReadOnlyList<SeasonEpisodeMedia> episodes,
        Dictionary<Guid, List<DetectionSegmentResult>> results)
    {
        const double atFileTailToleranceSeconds = 12.0;
        var tailLengths = new List<double>();
        foreach (var episode in episodes)
        {
            if (!results.TryGetValue(episode.ItemId, out var segments))
            {
                continue;
            }

            var outro = segments.FirstOrDefault(segment => segment.Type == "Outro");
            if (outro is null || outro.Source != SegmentDetectionSource.BlackFrame)
            {
                continue;
            }

            if (outro.EndSeconds >= episode.RuntimeSeconds - atFileTailToleranceSeconds)
            {
                tailLengths.Add(episode.RuntimeSeconds - outro.StartSeconds);
            }
        }

        if (tailLengths.Count < 2)
        {
            return;
        }

        var medianTailLength = CandidateDensityVoting.Median(tailLengths);
        if (medianTailLength <= 0)
        {
            return;
        }

        foreach (var episode in episodes)
        {
            if (!results.TryGetValue(episode.ItemId, out var segments))
            {
                continue;
            }

            var outroIndex = segments.FindIndex(segment => segment.Type == "Outro");
            if (outroIndex < 0)
            {
                continue;
            }

            var outro = segments[outroIndex];
            if (outro.Source != SegmentDetectionSource.BlackFrame
                || outro.EndSeconds < episode.RuntimeSeconds - atFileTailToleranceSeconds)
            {
                continue;
            }

            var impliedStart = episode.RuntimeSeconds - medianTailLength;
            if (outro.StartSeconds >= impliedStart - ReferenceScoring.HarmfulEarlyStartSeconds)
            {
                continue;
            }

            outro.StartSeconds = impliedStart;
        }
    }

    private static Dictionary<Guid, List<TimeRangeSeconds>> BuildIntroCandidates(
        IReadOnlyList<SeasonEpisodeMedia> episodes,
        IReadOnlyDictionary<Guid, uint[]> introFingerprints,
        FingerprintComparisonOptions options)
    {
        var map = new Dictionary<Guid, List<TimeRangeSeconds>>();
        for (var i = 0; i < episodes.Count; i++)
        {
            for (var j = i + 1; j < episodes.Count; j++)
            {
                var left = episodes[i];
                var right = episodes[j];
                if (!introFingerprints.TryGetValue(left.ItemId, out var fpLeft)
                    || !introFingerprints.TryGetValue(right.ItemId, out var fpRight))
                {
                    continue;
                }

                var (lhs, rhs) = ChromaprintFingerprintComparer.Compare(fpLeft, fpRight, FingerprintComparisonMode.Introduction, options);
                if (!lhs.Valid)
                {
                    continue;
                }

                AddCandidate(map, left.ItemId, lhs);
                AddCandidate(map, right.ItemId, rhs);
            }
        }

        return map;
    }

    private static Dictionary<Guid, List<TimeRangeSeconds>> BuildCreditsCandidates(
        IReadOnlyList<SeasonEpisodeMedia> episodes,
        IReadOnlyDictionary<Guid, uint[]> creditsFingerprints,
        FingerprintComparisonOptions options)
    {
        var map = new Dictionary<Guid, List<TimeRangeSeconds>>();
        for (var i = 0; i < episodes.Count; i++)
        {
            for (var j = i + 1; j < episodes.Count; j++)
            {
                var epA = episodes[i];
                var epB = episodes[j];
                if (!creditsFingerprints.TryGetValue(epA.ItemId, out var fpA)
                    || !creditsFingerprints.TryGetValue(epB.ItemId, out var fpB))
                {
                    continue;
                }

                var (lhs, rhs) = ChromaprintFingerprintComparer.Compare(fpA, fpB, FingerprintComparisonMode.Credits, options);
                if (!lhs.Valid)
                {
                    continue;
                }

                var windowA = CreditsWindow.WindowSeconds(epA.RuntimeSeconds);
                var windowStartA = CreditsFingerprintTiming.CreditsWindowStart(epA.RuntimeSeconds, windowA);
                var absA = CreditsFingerprintTiming.ToAbsoluteCreditsRange(windowStartA, lhs, epA.RuntimeSeconds);
                if (absA.Valid)
                {
                    AddCandidate(map, epA.ItemId, absA);
                }

                var windowB = CreditsWindow.WindowSeconds(epB.RuntimeSeconds);
                var windowStartB = CreditsFingerprintTiming.CreditsWindowStart(epB.RuntimeSeconds, windowB);
                var absB = CreditsFingerprintTiming.ToAbsoluteCreditsRange(windowStartB, rhs, epB.RuntimeSeconds);
                if (absB.Valid)
                {
                    AddCandidate(map, epB.ItemId, absB);
                }
            }
        }

        return map;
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

    private static double ResolveCreditsSegmentMedianDuration(
        double medianCreditsSegmentDuration,
        IReadOnlyList<TimeRangeSeconds>? episodeCredCandidates,
        IReadOnlyDictionary<Guid, List<TimeRangeSeconds>> seasonCredCandidates,
        Guid episodeId,
        IReadOnlyList<double> seasonBlackCreditSegmentDurations,
        FingerprintComparisonOptions options)
    {
        if (medianCreditsSegmentDuration > 0)
        {
            return medianCreditsSegmentDuration;
        }

        var fromEpisode = MedianCandidateDurations(episodeCredCandidates, options);
        if (fromEpisode > 0)
        {
            return fromEpisode;
        }

        if (seasonCredCandidates.TryGetValue(episodeId, out var list))
        {
            var fromSeasonCandidates = MedianCandidateDurations(list, options);
            if (fromSeasonCandidates > 0)
            {
                return fromSeasonCandidates;
            }
        }

        if (seasonBlackCreditSegmentDurations.Count >= 2)
        {
            return CandidateDensityVoting.Median(seasonBlackCreditSegmentDurations.ToList());
        }

        return 0;
    }

    private static double MedianCandidateDurations(
        IReadOnlyList<TimeRangeSeconds>? candidates,
        FingerprintComparisonOptions options)
    {
        if (candidates is not { Count: > 0 })
        {
            return 0;
        }

        var durations = candidates
            .Where(range => range.Valid
                && range.Duration >= options.MinimumCreditsDuration
                && range.Duration <= options.MaximumCreditsDuration)
            .Select(range => range.Duration)
            .ToList();
        return durations.Count > 0 ? CandidateDensityVoting.Median(durations) : 0;
    }

    private static double? TryWeakChromaprintCreditsStart(
        IReadOnlyList<TimeRangeSeconds>? candidates,
        FingerprintComparisonOptions options)
    {
        if (candidates is not { Count: > 0 })
        {
            return null;
        }

        var valid = candidates
            .Where(range => range.Valid
                && range.Duration >= options.MinimumCreditsDuration
                && range.Duration <= options.MaximumCreditsDuration)
            .ToList();
        if (valid.Count == 0)
        {
            return null;
        }

        return CandidateDensityVoting.Median(valid.Select(range => range.Start).ToList());
    }
}

public sealed class SeasonDetectionStatsSink
{
    public int IntroChromaprint { get; set; }

    public int CreditsChromaprint { get; set; }

    public int CreditsBlackFrame { get; set; }

    public int NoCredits { get; set; }
}