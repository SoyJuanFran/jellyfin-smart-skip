// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class CreditsSegmentMerge
{
    public const double BlackBeforeToleranceSeconds = 1;

    public const double MaximumBlackLeadBeforeChromaprintSeconds = 100;

    public static TimeRangeSeconds CombineChromaprintAndBlackFrame(TimeRangeSeconds chromaprint, TimeRangeSeconds blackFrame)
    {
        if (!chromaprint.Valid)
        {
            return blackFrame;
        }

        if (!blackFrame.Valid)
        {
            return chromaprint;
        }

        var start = chromaprint.Start;
        var blackLead = chromaprint.Start - blackFrame.Start;
        if (blackLead > BlackBeforeToleranceSeconds
            && blackLead <= MaximumBlackLeadBeforeChromaprintSeconds
            && blackFrame.End >= chromaprint.Start - BlackBeforeToleranceSeconds)
        {
            start = blackFrame.Start;
        }

        var end = Math.Max(chromaprint.End, blackFrame.End);
        return new TimeRangeSeconds(start, end);
    }

    public static TimeRangeSeconds ClipOutroEndAtPreview(TimeRangeSeconds outro, double? previewStartSeconds, double runtimeSeconds)
    {
        if (!outro.Valid)
        {
            return outro;
        }

        if (previewStartSeconds is double preview && preview > outro.Start + 5 && preview < runtimeSeconds)
        {
            return new TimeRangeSeconds(outro.Start, preview);
        }

        return outro;
    }
}