// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Models;

public sealed class ItemAnalysisRecord
{
    public Guid ItemId { get; set; }

    public string? MediaPath { get; set; }

    public long FileSize { get; set; }

    public long LastWriteTimeUtcTicks { get; set; }

    public DateTime AnalyzedUtc { get; set; }

    public string? AnalysisVersion { get; set; }

    public List<StoredSegment> Segments { get; set; } = [];
}