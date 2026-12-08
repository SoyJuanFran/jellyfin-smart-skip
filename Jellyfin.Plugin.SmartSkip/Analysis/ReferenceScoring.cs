// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class ReferenceScoring
{
    public const double HarmfulEarlyStartSeconds = 5;
    public const double HarmfulLateEndSeconds = 5;
    public const double PreviewGapNotHarmfulSeconds = 45;

    public static bool SegmentsOverlap(double aStart, double aEnd, double bStart, double bEnd) =>
        aEnd > bStart && aStart < bEnd;

    public static bool IsHarmfulIntro(double? ourStart, double? ourEnd, double isStart, double isEnd)
    {
        if (ourStart is not double start || ourEnd is not double end)
        {
            return false;
        }

        if (!SegmentsOverlap(start, end, isStart, isEnd))
        {
            return true;
        }

        if (start < isStart - HarmfulEarlyStartSeconds)
        {
            return true;
        }

        if (end > isEnd + HarmfulLateEndSeconds)
        {
            return true;
        }

        return false;
    }

    public static bool IsHarmfulOutro(
        double ourStart,
        double ourEnd,
        double isStart,
        double isEnd,
        double? ourPreviewStart,
        double? isPreviewStart,
        double runtimeSeconds)
    {
        if (!SegmentsOverlap(ourStart, ourEnd, isStart, isEnd))
        {
            return true;
        }

        if (ourStart < isStart - HarmfulEarlyStartSeconds)
        {
            return true;
        }

        if (ourEnd <= isEnd + HarmfulLateEndSeconds)
        {
            return false;
        }

        if (ourPreviewStart is double preview
            && preview >= ourStart
            && Math.Abs(ourEnd - preview) <= 1.5
            && preview - isEnd <= PreviewGapNotHarmfulSeconds)
        {
            return false;
        }

        if (isPreviewStart is double isPreview
            && Math.Abs(ourEnd - isPreview) <= 1.5
            && isPreview - isEnd <= PreviewGapNotHarmfulSeconds)
        {
            return false;
        }

        var tailFromIsEnd = runtimeSeconds - isEnd;
        if (ourEnd >= runtimeSeconds - 1
            && tailFromIsEnd <= PreviewGapNotHarmfulSeconds
            && isPreviewStart is null
            && ourPreviewStart is null)
        {
            return false;
        }

        return true;
    }
}