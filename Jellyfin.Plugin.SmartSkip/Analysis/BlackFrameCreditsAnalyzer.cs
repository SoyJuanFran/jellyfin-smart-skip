// SPDX-FileCopyrightText: 2022 ConfusedPolarBear
// SPDX-FileCopyrightText: 2024-2026 rlauuzo
// SPDX-FileCopyrightText: 2024-2026 AbandonedCart
// SPDX-FileCopyrightText: 2024-2026 Kilian von Pflugk
// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.FFmpeg;
using Jellyfin.Plugin.SmartSkip.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

/// <summary>
/// Detects end credits that consist of text on a black background (adapted from Intro Skipper).
/// </summary>
public sealed class BlackFrameCreditsAnalyzer
{
    public const int DefaultBlackFrameMinimumPercentage = 85;
    public const int DefaultBlackFrameThreshold = 28;

    private readonly FfmpegChromaprintService _ffmpeg;
    private readonly ILogger<BlackFrameCreditsAnalyzer> _logger;
    private readonly TimeSpan _maximumError = TimeSpan.FromSeconds(4);

    private double _searchStart;

    public BlackFrameCreditsAnalyzer(FfmpegChromaprintService ffmpeg, ILogger<BlackFrameCreditsAnalyzer> logger)
    {
        _ffmpeg = ffmpeg;
        _logger = logger;
    }

    public void ResetSeasonState() => _searchStart = 0;

    public async Task<TimeRangeSeconds?> DetectCreditsAsync(
        string mediaPath,
        double durationSeconds,
        double creditsFingerprintStartSeconds,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        CancellationToken cancellationToken)
    {
        var maxSearchDistance = durationSeconds - creditsFingerprintStartSeconds;
        if (_searchStart > maxSearchDistance)
        {
            _searchStart = 0;
        }

        if (_searchStart < minimumCreditsDuration)
        {
            _searchStart = await FindSearchStartAsync(
                mediaPath,
                durationSeconds,
                creditsFingerprintStartSeconds,
                minimumCreditsDuration,
                minimumBlackPercentage,
                cancellationToken).ConfigureAwait(false);
        }

        var credit = await AnalyzeMediaFileAsync(
            mediaPath,
            durationSeconds,
            creditsFingerprintStartSeconds,
            _searchStart,
            minimumCreditsDuration,
            minimumBlackPercentage,
            cancellationToken).ConfigureAwait(false);

        if (credit is not { Valid: true } range)
        {
            return null;
        }

        _searchStart = durationSeconds - range.Start + minimumCreditsDuration;
        return range;
    }

    internal async Task<TimeRangeSeconds?> AnalyzeMediaFileAsync(
        string mediaPath,
        double durationSeconds,
        double creditsFingerprintStartSeconds,
        double initialStartFromEnd,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        CancellationToken cancellationToken)
    {
        var searchDistance = 2 * minimumCreditsDuration;
        var upperLimit = Math.Min(initialStartFromEnd, durationSeconds - creditsFingerprintStartSeconds);
        var lowerLimit = Math.Max(initialStartFromEnd - searchDistance, minimumCreditsDuration);

        var searchStart = TimeSpan.FromSeconds(upperLimit);
        var searchEnd = TimeSpan.FromSeconds(lowerLimit);
        double? firstBlackFrameTime = null;

        while (searchStart - searchEnd > _maximumError)
        {
            var midpoint = (searchStart + searchEnd) / 2;
            var scanTime = durationSeconds - midpoint.TotalSeconds;
            var rangeStart = scanTime;
            var rangeEnd = scanTime + 2;

            var blackFrames = await _ffmpeg.DetectBlackFramesAsync(
                mediaPath,
                rangeStart,
                rangeEnd,
                minimumBlackPercentage,
                DefaultBlackFrameThreshold,
                cancellationToken).ConfigureAwait(false);

            if (blackFrames.Count == 0)
            {
                searchStart = midpoint - TimeSpan.FromSeconds(2);
                if (midpoint.TotalSeconds - lowerLimit < _maximumError.TotalSeconds)
                {
                    lowerLimit = Math.Max(lowerLimit - (0.5 * searchDistance), minimumCreditsDuration);
                    searchEnd = TimeSpan.FromSeconds(lowerLimit);
                }
            }
            else
            {
                searchEnd = midpoint;
                firstBlackFrameTime = blackFrames[0].Time + scanTime;

                if (upperLimit - midpoint.TotalSeconds < _maximumError.TotalSeconds)
                {
                    upperLimit = Math.Min(
                        upperLimit + (0.5 * searchDistance),
                        durationSeconds - creditsFingerprintStartSeconds);
                    searchStart = TimeSpan.FromSeconds(upperLimit);
                }
            }
        }

        if (firstBlackFrameTime is > 0)
        {
            return new TimeRangeSeconds(firstBlackFrameTime.Value, durationSeconds);
        }

        return null;
    }

    internal async Task<double> FindSearchStartAsync(
        string mediaPath,
        double durationSeconds,
        double creditsFingerprintStartSeconds,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        CancellationToken cancellationToken)
    {
        var searchStart = 3d * minimumCreditsDuration;
        var maxSearchStart = durationSeconds - creditsFingerprintStartSeconds;
        var stepSize = 2d * minimumCreditsDuration;

        while (searchStart < maxSearchStart)
        {
            var scanTime = durationSeconds - searchStart;
            var blackFrames = await _ffmpeg.DetectBlackFramesAsync(
                mediaPath,
                scanTime - 1.0,
                scanTime,
                minimumBlackPercentage,
                DefaultBlackFrameThreshold,
                cancellationToken).ConfigureAwait(false);

            if (blackFrames.Count < 3)
            {
                return searchStart;
            }

            searchStart += stepSize;
        }

        _logger.LogDebug(
            "Maximum distance reached when finding search start for \"{Path}\". Using {Distance:F2}s from end",
            mediaPath,
            maxSearchStart);
        return maxSearchStart;
    }
}