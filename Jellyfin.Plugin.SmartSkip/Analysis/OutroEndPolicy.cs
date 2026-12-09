// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class OutroEndPolicy
{
    public const double TailExtensionCapSeconds = 10;
    private const double ContinuousTailEvidenceSeconds = 12.0;
    private const double PreviewBlocksTailExtensionSeconds = 3.0;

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
            end = runtimeSeconds;
        }

        return new TimeRangeSeconds(outro.Start, end);
    }

    public static double ResolveMatchedCreditsEnd(
        TimeRangeSeconds chromaprintCredits,
        TimeRangeSeconds? chapterCredits,
        TimeRangeSeconds combinedBeforeClamp)
    {
        if (chromaprintCredits.Valid && chapterCredits is { Valid: true })
        {
            return chapterCredits.End > chromaprintCredits.End + ReferenceScoring.HarmfulLateEndSeconds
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