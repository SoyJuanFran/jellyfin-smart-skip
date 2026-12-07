// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.SmartSkip.Services;

public static class LibraryFilterService
{
    public static bool ItemInSelectedLibraries(ILibraryManager libraryManager, BaseItem item, string[] selectedLibraries)
    {
        if (selectedLibraries.Length == 0)
        {
            return true;
        }

        var folders = libraryManager.GetCollectionFolders(item);
        var names = folders.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return selectedLibraries.Any(names.Contains);
    }
}