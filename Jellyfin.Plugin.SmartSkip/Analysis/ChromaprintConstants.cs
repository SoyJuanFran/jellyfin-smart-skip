// SPDX-FileCopyrightText: 2026 rlauuzo
// SPDX-FileCopyrightText: 2026 Kilian von Pflugk
// SPDX-FileCopyrightText: 2026 AbandonedCart
// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

/// <summary>
/// Chromaprint hop duration (1365/11025 s per point).
/// </summary>
internal static class ChromaprintConstants
{
    public const double SampleDuration = 1365.0 / 11025.0;
}