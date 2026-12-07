// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using MediaBrowser.Common.Configuration;

namespace Jellyfin.Plugin.SmartSkip.Storage;

public sealed class SmartSkipPaths
{
    private readonly string _root;

    public SmartSkipPaths(IApplicationPaths applicationPaths)
        : this(Path.Combine(applicationPaths.DataPath, "smartskip"))
    {
    }

    internal SmartSkipPaths(string root)
    {
        _root = root;
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(FingerprintsDirectory);
        Directory.CreateDirectory(ItemsDirectory);
    }

    public string Root => _root;

    public string FingerprintsDirectory => Path.Combine(_root, "fingerprints");

    public string ItemsDirectory => Path.Combine(_root, "items");

    public string ItemFile(Guid itemId) => Path.Combine(ItemsDirectory, itemId.ToString("N") + ".json");

    public string FingerprintFile(Guid itemId, string region) => Path.Combine(FingerprintsDirectory, itemId.ToString("N") + "-" + region + ".bin");
}