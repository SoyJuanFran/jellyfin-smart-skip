// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Models;

public sealed class EpisodeChapter
{
    public string Name { get; set; } = string.Empty;

    public double StartSeconds { get; set; }
}