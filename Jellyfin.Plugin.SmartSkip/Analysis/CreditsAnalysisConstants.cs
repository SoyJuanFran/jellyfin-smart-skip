// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class CreditsAnalysisConstants
{
    public const double PostCreditsSceneThresholdSeconds = 10;

    public static double DefaultCreditsWindowSeconds => CreditsWindow.WindowSeconds(3600);

    public static string CreditsFingerprintRegion(double runtimeSeconds) =>
        CreditsWindow.FingerprintRegionKey(CreditsWindow.WindowSeconds(runtimeSeconds));
}