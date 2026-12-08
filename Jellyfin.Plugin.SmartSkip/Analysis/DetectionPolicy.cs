// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Configuration;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public sealed class DetectionPolicy
{
    public bool DetectIntros { get; set; } = true;

    public bool DetectCredits { get; set; } = true;

    public bool UseChapterMarkers { get; set; } = true;

    public FingerprintComparisonOptions ComparisonOptions { get; set; } = new();

    public bool EnforceSeasonIntroConsensus { get; set; }

    public static DetectionPolicy FromConfiguration(PluginConfiguration configuration) =>
        new()
        {
            DetectIntros = configuration.DetectIntros,
            DetectCredits = configuration.DetectCredits,
            UseChapterMarkers = configuration.UseChapterMarkers,
            EnforceSeasonIntroConsensus = configuration.EnforceSeasonIntroConsensus,
            ComparisonOptions = new FingerprintComparisonOptions(),
        };
}