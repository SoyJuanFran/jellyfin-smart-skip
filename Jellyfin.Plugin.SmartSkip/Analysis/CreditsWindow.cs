// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public static class CreditsWindow
{
    public const double MinimumWindowSeconds = 600;

    public const double MaximumWindowSeconds = 900;

    public const double RuntimeFraction = 0.20;

    public static double WindowSeconds(double runtimeSeconds) =>
        Math.Min(MaximumWindowSeconds, Math.Max(MinimumWindowSeconds, runtimeSeconds * RuntimeFraction));

    public static string FingerprintRegionKey(double windowSeconds) =>
        FormattableString.Invariant($"credits-w{(int)Math.Round(windowSeconds)}");
}