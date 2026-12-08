// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.Storage;

public sealed class SegmentJsonStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly SmartSkipPaths _paths;

    public SegmentJsonStore(SmartSkipPaths paths)
    {
        _paths = paths;
    }

    public ItemAnalysisRecord? Load(Guid itemId)
    {
        var path = _paths.ItemFile(itemId);
        if (!File.Exists(path))
        {
            return null;
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ItemAnalysisRecord>(json, JsonOptions);
    }

    public void Save(ItemAnalysisRecord record)
    {
        var path = _paths.ItemFile(record.ItemId);
        var json = JsonSerializer.Serialize(record, JsonOptions);
        File.WriteAllText(path, json);
    }

    public void Delete(Guid itemId)
    {
        var path = _paths.ItemFile(itemId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public bool IsUnchanged(Guid itemId, string? mediaPath, long fileSize, long lastWriteUtcTicks)
    {
        var existing = Load(itemId);
        if (existing is null)
        {
            return false;
        }

        return string.Equals(existing.MediaPath, mediaPath, StringComparison.OrdinalIgnoreCase)
            && existing.FileSize == fileSize
            && existing.LastWriteTimeUtcTicks == lastWriteUtcTicks
            && string.Equals(existing.AnalysisVersion, AnalysisVersion.Current, StringComparison.Ordinal);
    }

    public IReadOnlyList<ItemAnalysisRecord> LoadSeriesEpisodes(IEnumerable<Guid> episodeIds)
    {
        var list = new List<ItemAnalysisRecord>();
        foreach (var id in episodeIds)
        {
            var record = Load(id);
            if (record is not null)
            {
                list.Add(record);
            }
        }

        return list;
    }
}