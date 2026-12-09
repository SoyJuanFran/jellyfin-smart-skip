// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class OutroEndPolicy
{
    public const double TailExtensionCapSeconds = 10;
    private const double ContinuousTailEvidenceSeconds = 13.0;
    private const double PreviewBlocksTailExtensionSeconds = 3.0;
    private const double ChapterEndAtFileToleranceSeconds = 0.05;
    private const double ChromaprintEofGapMatchMaxSeconds = 15.0;

    public static TimeRangeSeconds Apply(
        TimeRangeSeconds outro,
        double matchedCreditsEndSeconds,
        double? previewChapterStartSeconds,
        double runtimeSeconds,
        bool blackFrameCreditsEvidence = false)
    {
        if (!outro.Valid)
        {
            return outro;
        }

        var atFileTail = outro.End >= runtimeSeconds - ContinuousTailEvidenceSeconds;
        if (blackFrameCreditsEvidence && atFileTail)
        {
            var previewBlocksTail = previewChapterStartSeconds is double previewBeforeEof
                && previewBeforeEof > outro.Start + 5
                && previewBeforeEof < runtimeSeconds - PreviewBlocksTailExtensionSeconds;
            if (!previewBlocksTail)
            {
                return new TimeRangeSeconds(outro.Start, runtimeSeconds);
            }
        }

        var end = outro.End;
        if (matchedCreditsEndSeconds > 0)
        {
            end = Math.Min(end, matchedCreditsEndSeconds);
        }

        if (previewChapterStartSeconds is double preview
            && preview > outro.Start + 5
            && preview < runtimeSeconds)
        {
            end = Math.Min(end, preview);
        }

        var tail = runtimeSeconds - end;
        if (tail > 0 && tail <= TailExtensionCapSeconds)
        {
            var tailExtensionCap = runtimeSeconds;
            if (previewChapterStartSeconds is double previewTailCap
                && previewTailCap > outro.Start + 5
                && previewTailCap < runtimeSeconds)
            {
                tailExtensionCap = previewTailCap;
            }

            end = Math.Min(runtimeSeconds, tailExtensionCap);
        }

        return new TimeRangeSeconds(outro.Start, end);
    }

    public static double ResolveMatchedCreditsEnd(
        TimeRangeSeconds chromaprintCredits,
        TimeRangeSeconds? chapterCredits,
        TimeRangeSeconds combinedBeforeClamp,
        double runtimeSeconds = 0)
    {
        if (chromaprintCredits.Valid && chapterCredits is { Valid: true })
        {
            if (runtimeSeconds > 0
                && chapterCredits.End >= runtimeSeconds - ChapterEndAtFileToleranceSeconds
                && runtimeSeconds - chromaprintCredits.End > CreditsAnalysisConstants.CorroboratedCreditsMaxLateEndGapSeconds
                && runtimeSeconds - chromaprintCredits.End <= ChromaprintEofGapMatchMaxSeconds)
            {
                return runtimeSeconds;
            }

            return chapterCredits.End > chromaprintCredits.End + CreditsAnalysisConstants.CorroboratedCreditsMaxLateEndGapSeconds
                ? chromaprintCredits.End
                : Math.Max(chromaprintCredits.End, Math.Min(chapterCredits.End, chromaprintCredits.End + TailExtensionCapSeconds));
        }

        if (chapterCredits is { Valid: true })
        {
            return chapterCredits.End;
        }

        if (chromaprintCredits.Valid)
        {
            return chromaprintCredits.End;
        }

        return combinedBeforeClamp.Valid ? combinedBeforeClamp.End : 0;
    }
}