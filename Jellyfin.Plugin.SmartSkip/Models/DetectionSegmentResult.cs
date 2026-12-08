// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Models;

public enum SegmentDetectionSource
{
    Chapter,
    Chromaprint,
    BlackFrame,
    Combined,
}

public sealed class DetectionSegmentResult
{
    public string Type { get; set; } = string.Empty;

    public double StartSeconds { get; set; }

    public double EndSeconds { get; set; }

    public SegmentDetectionSource Source { get; set; }

    public StoredSegment ToStoredSegment() =>
        new() { Type = Type, StartSeconds = StartSeconds, EndSeconds = EndSeconds };
}