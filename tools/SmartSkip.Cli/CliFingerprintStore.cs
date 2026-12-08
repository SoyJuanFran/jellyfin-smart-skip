// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;

namespace SmartSkip.Cli;

public sealed class CliFingerprintStore
{
    private readonly string _directory;

    public CliFingerprintStore(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
    }

    public uint[]? TryLoad(Guid itemId, string region)
    {
        var pluginPath = Path.Combine(_directory, itemId.ToString("N") + "-" + region + ".bin");
        if (!File.Exists(pluginPath))
        {
            return null;
        }

        return LoadBytes(pluginPath);
    }

    public void Save(Guid itemId, string region, uint[] points)
    {
        var path = Path.Combine(_directory, itemId.ToString("N") + "-" + region + ".bin");
        var bytes = new byte[points.Length * 4];
        Buffer.BlockCopy(points, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
    }

    public string CreditsRegionForRuntime(double runtimeSeconds) =>
        CreditsAnalysisConstants.CreditsFingerprintRegion(runtimeSeconds);

    private static uint[] LoadBytes(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0 || bytes.Length % 4 != 0)
        {
            return null!;
        }

        var result = new uint[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }
}