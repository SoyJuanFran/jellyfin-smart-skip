// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Models;

public sealed class TimeRangeSeconds
{
    public TimeRangeSeconds()
    {
    }

    public TimeRangeSeconds(double start, double end)
    {
        Start = start;
        End = end;
    }

    public double Start { get; set; }

    public double End { get; set; }

    public double Duration => End - Start;

    public bool Valid => End > Start;
}