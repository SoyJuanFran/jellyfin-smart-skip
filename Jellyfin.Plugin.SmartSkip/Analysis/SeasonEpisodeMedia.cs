// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Analysis;

public sealed class SeasonEpisodeMedia
{
    public Guid ItemId { get; init; }

    public string MediaPath { get; init; } = string.Empty;

    public double RuntimeSeconds { get; init; }

    public IReadOnlyList<EpisodeChapter> Chapters { get; init; } = [];
}