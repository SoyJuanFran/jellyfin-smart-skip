// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Analysis;

/// <summary>
/// Bumped when detection logic changes; stored results with an older version are re-analyzed.
/// </summary>
public static class AnalysisVersion
{
    public const string Current = "12.4.0.3";
}