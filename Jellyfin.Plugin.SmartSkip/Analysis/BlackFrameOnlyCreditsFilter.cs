// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class BlackFrameOnlyCreditsFilter
{
    public const double BlackFrameOnlyMaxDurationSeconds = 240;

    public const double BlackFrameOnlyMaxVsSeasonMedianLengthRatio = 1.6;

    public const double MinimumStartFractionOfRuntime = 0.85;

    public const double SeasonMedianStartEarlyToleranceSeconds = 120;

    public const double SeasonMedianLengthMinRatio = 0.45;

    public const double SeasonMedianLengthMaxRatio = 2.2;

    public const double BlackFrameOnlyMinDurationWithoutChromaprintSeconds = 75;

    public const double BlackFrameOnlyRelaxedMinStartFraction = 0.98;

    public const double BlackFrameOnlyTailMinDurationSeconds = 30;

    public const double PreviewAnchoredEndToleranceSeconds = 2.0;

    public const double PreviewAnchoredMaxSegmentDurationMultiplier = 1.35;

    public const double PreviewAnchoredMinRollDurationSeconds = 70;

    public const double PreviewAnchoredMinGapBeforePreviewSeconds = 100;

    public static bool IsPlausible(
        TimeRangeSeconds blackCredits,
        double runtimeSeconds,
        double? seasonMedianCreditsLengthSeconds,
        double? seasonMedianCreditsStartSeconds,
        bool episodeHasChromaprintCredits,
        double? fingerprintOrChapterCreditsStartSeconds = null,
        double? previewChapterStartSeconds = null,
        double? seasonMedianCreditsSegmentDurationSeconds = null)
    {
        if (!blackCredits.Valid || runtimeSeconds <= 0)
        {
            return false;
        }

        var duration = blackCredits.End - blackCredits.Start;
        if (duration < 15 || duration > BlackFrameOnlyMaxDurationSeconds)
        {
            return false;
        }

        if (!episodeHasChromaprintCredits)
        {
            var minWithoutChromaprint = blackCredits.Start >= runtimeSeconds * BlackFrameOnlyRelaxedMinStartFraction
                ? BlackFrameOnlyTailMinDurationSeconds
                : BlackFrameOnlyMinDurationWithoutChromaprintSeconds;
            if (duration < minWithoutChromaprint)
            {
                return false;
            }

            if (seasonMedianCreditsLengthSeconds is > 0
                && duration > seasonMedianCreditsLengthSeconds.Value * BlackFrameOnlyMaxVsSeasonMedianLengthRatio)
            {
                return false;
            }
        }

        if (!episodeHasChromaprintCredits
            && fingerprintOrChapterCreditsStartSeconds is > 0
            && blackCredits.Start < fingerprintOrChapterCreditsStartSeconds.Value - CreditsAnalysisConstants.CorroboratedCreditsMaxEarlyStartLeadSeconds)
        {
            return false;
        }

        if (blackCredits.Start < runtimeSeconds * MinimumStartFractionOfRuntime)
        {
            return false;
        }

        if (seasonMedianCreditsStartSeconds is > 0
            && blackCredits.Start < seasonMedianCreditsStartSeconds - SeasonMedianStartEarlyToleranceSeconds)
        {
            return false;
        }

        if (seasonMedianCreditsLengthSeconds is > 0
            && blackCredits.Start < runtimeSeconds * BlackFrameOnlyRelaxedMinStartFraction)
        {
            var minLen = seasonMedianCreditsLengthSeconds.Value * SeasonMedianLengthMinRatio;
            var maxLen = seasonMedianCreditsLengthSeconds.Value * SeasonMedianLengthMaxRatio;
            if (duration < minLen || duration > maxLen)
            {
                return false;
            }
        }

        if (previewChapterStartSeconds is double preview
            && preview > blackCredits.Start + 5
            && Math.Abs(blackCredits.End - preview) <= PreviewAnchoredEndToleranceSeconds)
        {
            if (seasonMedianCreditsSegmentDurationSeconds is > 0
                && duration > seasonMedianCreditsSegmentDurationSeconds.Value * PreviewAnchoredMaxSegmentDurationMultiplier + 5)
            {
                return false;
            }

            if (!episodeHasChromaprintCredits
                && duration > PreviewAnchoredMinRollDurationSeconds
                && blackCredits.Start < preview - PreviewAnchoredMinGapBeforePreviewSeconds)
            {
                return false;
            }
        }

        return true;
    }
}