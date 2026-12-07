// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Services;

internal sealed class SeasonDetectionStats
{
    public int IntroChromaprint { get; set; }

    public int CreditsChromaprint { get; set; }

    public int CreditsBlackFrame { get; set; }

    public int NoCredits { get; set; }
}