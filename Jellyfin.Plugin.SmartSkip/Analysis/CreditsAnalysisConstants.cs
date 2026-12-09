// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class CreditsAnalysisConstants
{
    /// <summary>Max lead before corroborating chromaprint/chapter start before black-only credits are rejected or clamped.</summary>
    public const double CorroboratedCreditsMaxEarlyStartLeadSeconds = 5.0;

    /// <summary>Max gap between chromaprint and chapter credit ends before chapter tail is treated as overshoot.</summary>
    public const double CorroboratedCreditsMaxLateEndGapSeconds = 5.0;

    public const double PostCreditsSceneThresholdSeconds = 10;

    public static double DefaultCreditsWindowSeconds => CreditsWindow.WindowSeconds(3600);

    public static string CreditsFingerprintRegion(double runtimeSeconds) =>
        CreditsWindow.FingerprintRegionKey(CreditsWindow.WindowSeconds(runtimeSeconds));
}