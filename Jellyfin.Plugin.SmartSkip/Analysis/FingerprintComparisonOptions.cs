// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public sealed class FingerprintComparisonOptions
{
    public const int DefaultMinimumIntroDuration = 15;
    public const int DefaultMaximumIntroDuration = 120;
    public const int DefaultMinimumCreditsDuration = 30;
    public const int DefaultMaximumCreditsDuration = 450;
    public const int MaximumFingerprintPointDifferences = 6;
    public const double MaximumTimeSkip = 3.5;
    public const int DefaultInvertedIndexShift = 2;

    public double MinimumIntroDuration { get; set; } = DefaultMinimumIntroDuration;

    public double MaximumIntroDuration { get; set; } = DefaultMaximumIntroDuration;

    public double MinimumCreditsDuration { get; set; } = DefaultMinimumCreditsDuration;

    public double MaximumCreditsDuration { get; set; } = DefaultMaximumCreditsDuration;

    public int MaxFingerprintPointDifferences { get; set; } = MaximumFingerprintPointDifferences;

    public double MaxTimeSkipSeconds { get; set; } = MaximumTimeSkip;

    public int InvertedIndexShift { get; set; } = 2;
}