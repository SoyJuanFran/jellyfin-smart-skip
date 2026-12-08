// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace SmartSkip.Cli;

internal static class ReferenceItemId
{
    public static string Normalize(string itemId)
    {
        if (Guid.TryParse(itemId, out var guid))
        {
            return guid.ToString("N");
        }

        return itemId.Trim().Replace("-", string.Empty).ToLowerInvariant();
    }
}