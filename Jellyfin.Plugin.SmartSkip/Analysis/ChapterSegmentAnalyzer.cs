// SPDX-FileCopyrightText: 2022 ConfusedPolarBear
// SPDX-FileCopyrightText: 2024-2026 rlauuzo
// SPDX-FileCopyrightText: 2024-2026 AbandonedCart
// SPDX-FileCopyrightText: 2024-2026 Kilian von Pflugk
// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.RegularExpressions;
using Jellyfin.Plugin.SmartSkip.Configuration;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public enum ChapterSegmentMode
{
    Introduction,
    Credits,
    Preview,
    Recap,
}

/// <summary>
/// Matches embedded chapter markers to skippable segments (ported from Intro Skipper ChapterAnalyzer).
/// </summary>
public sealed class ChapterSegmentAnalyzer
{
    private const double TailCreditsChapterMinimumSeconds = 10;

    private const RegexOptions ChapterPatternOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private readonly ChapterPatternSet _patterns;

    public ChapterSegmentAnalyzer(PluginConfiguration? configuration = null)
    {
        configuration ??= new PluginConfiguration();
        _patterns = new ChapterPatternSet(configuration);
    }

    public ChapterSegmentAnalyzer(ChapterPatternSet patterns)
    {
        _patterns = patterns;
    }

    public IReadOnlyList<TimeRangeSeconds> FindSegments(
        IReadOnlyList<EpisodeChapter> chapters,
        double durationSeconds,
        ChapterSegmentMode mode,
        FingerprintComparisonOptions options)
    {
        if (chapters.Count == 0)
        {
            return [];
        }

        var expression = _patterns.GetExpression(mode);
        if (string.IsNullOrWhiteSpace(expression))
        {
            return [];
        }

        var (minDuration, maxDuration) = GetBounds(mode, durationSeconds, options);
        return FindMatchingChapters(chapters, durationSeconds, expression, mode, minDuration, maxDuration);
    }

    public double? FindFirstChapterStart(
        IReadOnlyList<EpisodeChapter> chapters,
        double durationSeconds,
        ChapterSegmentMode mode,
        double fromSeconds,
        FingerprintComparisonOptions options)
    {
        var expression = _patterns.GetExpression(mode);
        if (string.IsNullOrWhiteSpace(expression))
        {
            return null;
        }

        var (minDuration, maxDuration) = GetBounds(mode, durationSeconds, options);
        for (var i = 0; i < chapters.Count; i++)
        {
            var name = chapters[i].Name;
            var start = chapters[i].StartSeconds;
            var end = i + 1 < chapters.Count ? chapters[i + 1].StartSeconds : durationSeconds;
            if (start >= fromSeconds
                && !string.IsNullOrWhiteSpace(name)
                && end - start >= minDuration
                && end - start <= maxDuration
                && ChapterMatches(name, expression))
            {
                return start;
            }
        }

        return null;
    }

    public TimeRangeSeconds? ResolveCreditsFromChapters(
        IReadOnlyList<EpisodeChapter> chapters,
        double durationSeconds,
        FingerprintComparisonOptions options)
    {
        var matches = FindSegments(chapters, durationSeconds, ChapterSegmentMode.Credits, options);
        if (matches.Count != 1)
        {
            return null;
        }

        var start = matches[0].Start;
        var previewStart = FindFirstChapterStart(chapters, durationSeconds, ChapterSegmentMode.Preview, start + 1, options);
        var end = previewStart ?? EndOfChapterAt(chapters, durationSeconds, start);
        var minimumDuration = end >= durationSeconds - 0.05
            ? Math.Min(options.MinimumCreditsDuration, TailCreditsChapterMinimumSeconds)
            : options.MinimumCreditsDuration;
        if (end - start < minimumDuration)
        {
            return null;
        }

        return new TimeRangeSeconds(start, end);
    }

    public TimeRangeSeconds? ResolveIntroFromChapters(
        IReadOnlyList<EpisodeChapter> chapters,
        double durationSeconds,
        FingerprintComparisonOptions options)
    {
        var matches = FindSegments(chapters, durationSeconds, ChapterSegmentMode.Introduction, options);
        return matches.Count == 1 ? matches[0] : null;
    }

    public TimeRangeSeconds? ResolvePreviewFromChapters(
        IReadOnlyList<EpisodeChapter> chapters,
        double durationSeconds,
        FingerprintComparisonOptions options)
    {
        var matches = FindSegments(chapters, durationSeconds, ChapterSegmentMode.Preview, options);
        return matches.Count == 1 ? matches[0] : null;
    }

    public TimeRangeSeconds? ResolveRecapFromChapters(
        IReadOnlyList<EpisodeChapter> chapters,
        double durationSeconds,
        FingerprintComparisonOptions options)
    {
        var matches = FindSegments(chapters, durationSeconds, ChapterSegmentMode.Recap, options);
        return matches.Count == 1 ? matches[0] : null;
    }

    private static double EndOfChapterAt(IReadOnlyList<EpisodeChapter> chapters, double durationSeconds, double chapterStart)
    {
        for (var i = 0; i < chapters.Count; i++)
        {
            if (Math.Abs(chapters[i].StartSeconds - chapterStart) < 0.05 && i + 1 < chapters.Count)
            {
                return chapters[i + 1].StartSeconds;
            }
        }

        return durationSeconds;
    }

    private static (double Min, double Max) GetBounds(ChapterSegmentMode mode, double duration, FingerprintComparisonOptions options)
        => mode switch
        {
            ChapterSegmentMode.Introduction => (options.MinimumIntroDuration, options.MaximumIntroDuration),
            ChapterSegmentMode.Credits => (options.MinimumCreditsDuration, options.MaximumCreditsDuration),
            ChapterSegmentMode.Preview => (5, 180),
            ChapterSegmentMode.Recap => (5, 300),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

    private static IReadOnlyList<TimeRangeSeconds> FindMatchingChapters(
        IReadOnlyList<EpisodeChapter> chapters,
        double durationSeconds,
        string expression,
        ChapterSegmentMode mode,
        double minDuration,
        double maxDuration)
    {
        var matches = new List<TimeRangeSeconds>();
        var count = chapters.Count;
        var reversed = mode is ChapterSegmentMode.Credits or ChapterSegmentMode.Preview;
        var step = reversed ? -1 : 1;

        for (var i = reversed ? count - 1 : 0; i >= 0 && i < count; i += step)
        {
            var chapter = chapters[i];
            var nextStart = i + 1 < count ? chapters[i + 1].StartSeconds : durationSeconds;
            if (string.IsNullOrWhiteSpace(chapter.Name))
            {
                continue;
            }

            var start = chapter.StartSeconds;
            var end = nextStart;
            var duration = end - start;
            var effectiveMin = minDuration;
            if (mode is ChapterSegmentMode.Credits && i + 1 >= count)
            {
                effectiveMin = Math.Min(minDuration, TailCreditsChapterMinimumSeconds);
            }

            if (duration < effectiveMin || duration > maxDuration)
            {
                continue;
            }

            if (!ChapterMatches(chapter.Name, expression))
            {
                continue;
            }

            var adjacentIndex = reversed ? i - 1 : i + 1;
            if (adjacentIndex >= 0 && adjacentIndex < count
                && !string.IsNullOrWhiteSpace(chapters[adjacentIndex].Name)
                && ChapterMatches(chapters[adjacentIndex].Name, expression))
            {
                continue;
            }

            matches.Add(new TimeRangeSeconds(start, end));
            break;
        }

        return matches;
    }

    private static bool ChapterMatches(string chapterName, string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }

        try
        {
            return Regex.IsMatch(chapterName, expression, ChapterPatternOptions, TimeSpan.FromSeconds(1));
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public sealed class ChapterPatternSet
    {
        private readonly Dictionary<ChapterSegmentMode, string> _validated = new();

        public ChapterPatternSet(PluginConfiguration configuration)
        {
            Introduction = configuration.ChapterAnalyzerIntroductionPattern;
            Credits = configuration.ChapterAnalyzerEndCreditsPattern;
            Preview = configuration.ChapterAnalyzerPreviewPattern;
            Recap = configuration.ChapterAnalyzerRecapPattern;
        }

        public string Introduction { get; }

        public string Credits { get; }

        public string Preview { get; }

        public string Recap { get; }

        internal string GetExpression(ChapterSegmentMode mode)
        {
            if (_validated.TryGetValue(mode, out var cached))
            {
                return cached;
            }

            var expression = mode switch
            {
                ChapterSegmentMode.Introduction => Introduction,
                ChapterSegmentMode.Credits => Credits,
                ChapterSegmentMode.Preview => Preview,
                ChapterSegmentMode.Recap => Recap,
                _ => string.Empty,
            };

            if (!string.IsNullOrWhiteSpace(expression))
            {
                try
                {
                    _ = Regex.IsMatch(string.Empty, expression, ChapterPatternOptions, TimeSpan.FromSeconds(1));
                }
                catch (ArgumentException)
                {
                    expression = string.Empty;
                }
            }

            _validated[mode] = expression;
            return expression;
        }
    }
}