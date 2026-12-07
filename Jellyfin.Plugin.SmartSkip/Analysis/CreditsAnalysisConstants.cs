// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class CreditsAnalysisConstants
{
    public const double DefaultCreditsWindowSeconds = 450;

    public const double PostCreditsSceneThresholdSeconds = 10;

    public static string CreditsFingerprintRegion =>
        FormattableString.Invariant($"credits-w{(int)DefaultCreditsWindowSeconds}");
}