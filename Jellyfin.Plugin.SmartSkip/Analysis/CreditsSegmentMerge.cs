// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class CreditsSegmentMerge
{
    public const double BlackBeforeToleranceSeconds = 1;

    public const double MaximumBlackLeadBeforeChromaprintSeconds = 20;

    public const double MaximumUniformBlackLeadBeforeChromaprintSeconds = 100;

    public const double UniformBlackLeadDensityThreshold = 0.92;

    public static TimeRangeSeconds CombineChromaprintAndBlackFrame(TimeRangeSeconds chromaprint, TimeRangeSeconds blackFrame) =>
        CombineChromaprintAndBlackFrame(chromaprint, blackFrame, blackLeadDensity: null);

    public static TimeRangeSeconds CombineChromaprintAndBlackFrame(
        TimeRangeSeconds chromaprint,
        TimeRangeSeconds blackFrame,
        double? blackLeadDensity)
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
        var maxLead = MaximumBlackLeadBeforeChromaprintSeconds;
        if (blackLeadDensity is >= UniformBlackLeadDensityThreshold)
        {
            maxLead = MaximumUniformBlackLeadBeforeChromaprintSeconds;
        }

        if (blackLead > BlackBeforeToleranceSeconds
            && blackLead <= maxLead
            && blackFrame.End >= chromaprint.Start - BlackBeforeToleranceSeconds)
        {
            start = Math.Max(blackFrame.Start, chromaprint.Start - maxLead);
        }

        var end = Math.Max(chromaprint.End, Math.Min(blackFrame.End, chromaprint.End + OutroEndPolicy.TailExtensionCapSeconds));
        if (start >= chromaprint.Start - 0.05)
        {
            start = Math.Max(start, chromaprint.Start - ReferenceScoring.HarmfulEarlyStartSeconds);
        }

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
            var end = Math.Min(outro.End, preview);
            return new TimeRangeSeconds(outro.Start, end);
        }

        return outro;
    }
}