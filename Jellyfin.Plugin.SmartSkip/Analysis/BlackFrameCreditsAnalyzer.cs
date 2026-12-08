// SPDX-FileCopyrightText: 2022 ConfusedPolarBear
// SPDX-FileCopyrightText: 2024-2026 rlauuzo
// SPDX-FileCopyrightText: 2024-2026 AbandonedCart
// SPDX-FileCopyrightText: 2024-2026 Kilian von Pflugk
// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.FFmpeg;
using Jellyfin.Plugin.SmartSkip.Models;
using Microsoft.Extensions.Logging;

using static Jellyfin.Plugin.SmartSkip.Analysis.BlackLeadDensity;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

/// <summary>
/// Detects end credits that consist of text on a black background (adapted from Intro Skipper).
/// </summary>
public sealed class BlackFrameCreditsAnalyzer
{
    public const int DefaultBlackFrameMinimumPercentage = 85;
    public const int DefaultBlackFrameThreshold = 32;
    public const int CreditsScanBlackframeAmount = 0;

    private readonly IChromaprintFfmpeg _ffmpeg;
    private readonly ILogger<BlackFrameCreditsAnalyzer> _logger;
    private readonly TimeSpan _maximumError = TimeSpan.FromSeconds(4);

    private double _searchStart;

    public BlackFrameCreditsAnalyzer(IChromaprintFfmpeg ffmpeg, ILogger<BlackFrameCreditsAnalyzer> logger)
    {
        _ffmpeg = ffmpeg;
        _logger = logger;
    }

    public void ResetSeasonState() => _searchStart = 0;

    public async Task<double?> EstimateSustainedBlackLeadDensityAsync(
        string mediaPath,
        double leadStartSeconds,
        double leadEndSeconds,
        int minimumBlackPercentage,
        int blackFrameThreshold,
        CancellationToken cancellationToken)
    {
        if (leadEndSeconds - leadStartSeconds < 3)
        {
            return null;
        }

        var frames = await _ffmpeg.DetectBlackFramesAsync(
            mediaPath,
            leadStartSeconds,
            leadEndSeconds,
            minimumBlackPercentage: 0,
            blackFrameThreshold,
            CreditsScanBlackframeAmount,
            cancellationToken).ConfigureAwait(false);

        return ComputeSustainedDensity(frames, leadEndSeconds - leadStartSeconds, minimumBlackPercentage);
    }

    public async Task<TimeRangeSeconds?> DetectCreditsAsync(
        string mediaPath,
        double durationSeconds,
        double creditsFingerprintStartSeconds,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        CancellationToken cancellationToken) =>
        await DetectCreditsAsync(
            mediaPath,
            durationSeconds,
            creditsFingerprintStartSeconds,
            minimumCreditsDuration,
            minimumBlackPercentage,
            DefaultBlackFrameThreshold,
            cancellationToken).ConfigureAwait(false);

    public async Task<TimeRangeSeconds?> DetectCreditsAsync(
        string mediaPath,
        double durationSeconds,
        double creditsFingerprintStartSeconds,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        int blackFrameThreshold,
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
                blackFrameThreshold,
                cancellationToken).ConfigureAwait(false);
        }

        var startSeconds = await FindCreditsStartAsync(
            mediaPath,
            durationSeconds,
            creditsFingerprintStartSeconds,
            _searchStart,
            minimumCreditsDuration,
            minimumBlackPercentage,
            blackFrameThreshold,
            cancellationToken).ConfigureAwait(false);

        if (startSeconds is not > 0)
        {
            return null;
        }

        var endSeconds = await FindCreditsEndAsync(
            mediaPath,
            durationSeconds,
            startSeconds.Value,
            minimumCreditsDuration,
            minimumBlackPercentage,
            blackFrameThreshold,
            cancellationToken).ConfigureAwait(false);

        if (endSeconds <= startSeconds)
        {
            return null;
        }

        _searchStart = durationSeconds - startSeconds.Value + minimumCreditsDuration;
        return new TimeRangeSeconds(startSeconds.Value, endSeconds);
    }

    internal async Task<double?> FindCreditsStartAsync(
        string mediaPath,
        double durationSeconds,
        double creditsFingerprintStartSeconds,
        double initialStartFromEnd,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        int blackFrameThreshold,
        CancellationToken cancellationToken)
    {
        var searchDistance = 2 * minimumCreditsDuration;
        var maxFromEnd = durationSeconds - creditsFingerprintStartSeconds;
        var upperLimit = maxFromEnd;
        var lowerLimit = minimumCreditsDuration;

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
                blackFrameThreshold,
                CreditsScanBlackframeAmount,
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
                    upperLimit = Math.Min(upperLimit + (0.5 * searchDistance), maxFromEnd);
                    searchStart = TimeSpan.FromSeconds(upperLimit);
                }
            }
        }

        return firstBlackFrameTime;
    }

    internal async Task<double> FindCreditsEndAsync(
        string mediaPath,
        double durationSeconds,
        double creditsStartSeconds,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        int blackFrameThreshold,
        CancellationToken cancellationToken)
    {
        var searchStart = creditsStartSeconds + minimumCreditsDuration;
        var searchEnd = durationSeconds;
        var low = searchStart;
        var high = searchEnd;
        double lastBlackEnd = searchEnd;

        while (high - low > _maximumError.TotalSeconds)
        {
            var midpoint = (low + high) / 2;
            var blackFrames = await _ffmpeg.DetectBlackFramesAsync(
                mediaPath,
                midpoint - 1,
                midpoint + 1,
                minimumBlackPercentage,
                blackFrameThreshold,
                CreditsScanBlackframeAmount,
                cancellationToken).ConfigureAwait(false);

            if (blackFrames.Count > 0)
            {
                lastBlackEnd = midpoint + 1;
                low = midpoint;
            }
            else
            {
                high = midpoint;
            }
        }

        return Math.Min(lastBlackEnd, durationSeconds);
    }

    internal async Task<double> FindSearchStartAsync(
        string mediaPath,
        double durationSeconds,
        double creditsFingerprintStartSeconds,
        double minimumCreditsDuration,
        int minimumBlackPercentage,
        int blackFrameThreshold,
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
                blackFrameThreshold,
                CreditsScanBlackframeAmount,
                cancellationToken).ConfigureAwait(false);

            if (blackFrames.Count < 3)
            {
                return searchStart;
            }

            searchStart += stepSize;
        }

        _logger.LogDebug(
            "Maximum distance reached when finding search start for \"{Path}\". Scanning full credits window",
            mediaPath);
        return minimumCreditsDuration;
    }
}