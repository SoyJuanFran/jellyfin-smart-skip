// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Storage;

public sealed class FingerprintCache
{
    private readonly SmartSkipPaths _paths;

    public FingerprintCache(SmartSkipPaths paths)
    {
        _paths = paths;
    }

    public uint[]? TryLoad(Guid itemId, string region)
    {
        var path = _paths.FingerprintFile(itemId, region);
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0 || bytes.Length % 4 != 0)
        {
            return null;
        }

        var result = new uint[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    public void Save(Guid itemId, string region, uint[] points)
    {
        var path = _paths.FingerprintFile(itemId, region);
        var bytes = new byte[points.Length * 4];
        Buffer.BlockCopy(points, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
    }

    public void Delete(Guid itemId)
    {
        foreach (var file in Directory.EnumerateFiles(_paths.FingerprintsDirectory, itemId.ToString("N") + "-*.bin"))
        {
            File.Delete(file);
        }
    }
}