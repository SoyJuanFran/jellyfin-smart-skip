// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Microsoft.Extensions.Logging.Abstractions;

namespace SmartSkip.Cli;

internal static class DebugCreditsCommand
{
    public static async Task<int> RunAsync(string path, double runtime, CliFfmpegService ffmpeg, CancellationToken cancellationToken)
    {
        var analyzer = new BlackFrameCreditsAnalyzer(ffmpeg, NullLogger<BlackFrameCreditsAnalyzer>.Instance);
        analyzer.ResetSeasonState();
        var windowStart = CreditsFingerprintTiming.CreditsWindowStart(runtime);
        var searchStart = await analyzer.FindSearchStartAsync(
            path,
            runtime,
            windowStart,
            30,
            BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
            BlackFrameCreditsAnalyzer.DefaultBlackFrameThreshold,
            cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"searchStart={searchStart} windowStart={windowStart}");
        var start = await analyzer.FindCreditsStartAsync(
            path,
            runtime,
            windowStart,
            searchStart,
            30,
            BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
            BlackFrameCreditsAnalyzer.DefaultBlackFrameThreshold,
            cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"start={start}");
        if (start is > 0)
        {
            var end = await analyzer.FindCreditsEndAsync(
                path,
                runtime,
                start.Value,
                30,
                BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
                BlackFrameCreditsAnalyzer.DefaultBlackFrameThreshold,
                cancellationToken).ConfigureAwait(false);
            Console.WriteLine($"end={end}");
        }

        var result = await analyzer.DetectCreditsAsync(
            path,
            runtime,
            windowStart,
            30,
            BlackFrameCreditsAnalyzer.DefaultBlackFrameMinimumPercentage,
            cancellationToken).ConfigureAwait(false);
        Console.WriteLine(result is null ? "null" : $"{result.Start} - {result.End} valid={result.Valid}");
        return 0;
    }
}