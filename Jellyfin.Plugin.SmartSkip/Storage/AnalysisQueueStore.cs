// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;

namespace Jellyfin.Plugin.SmartSkip.Storage;

public sealed class AnalysisQueueStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public AnalysisQueueStore(SmartSkipPaths paths)
    {
        _path = Path.Combine(paths.Root, "analysis-queue.json");
    }

    internal AnalysisQueueStore(string queueFilePath)
    {
        _path = queueFilePath;
    }

    public IReadOnlyList<PendingAnalysisEntry> LoadAll()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
            {
                return [];
            }

            try
            {
                var json = File.ReadAllText(_path);
                return JsonSerializer.Deserialize<List<PendingAnalysisEntry>>(json) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public void ReplaceAll(IReadOnlyList<PendingAnalysisEntry> entries)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(entries);
            File.WriteAllText(_path, json);
        }
    }

    public void Add(PendingAnalysisEntry entry)
    {
        lock (_gate)
        {
            var list = LoadAllInternal();
            if (list.Any(e => e.Id == entry.Id && e.Kind == entry.Kind))
            {
                return;
            }

            list.Add(entry);
            WriteAllInternal(list);
        }
    }

    public void Remove(Guid id, string kind)
    {
        lock (_gate)
        {
            var list = LoadAllInternal();
            var removed = list.RemoveAll(e => e.Id == id && e.Kind == kind) > 0;
            if (removed)
            {
                WriteAllInternal(list);
            }
        }
    }

    private List<PendingAnalysisEntry> LoadAllInternal()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<List<PendingAnalysisEntry>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void WriteAllInternal(List<PendingAnalysisEntry> entries)
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(entries);
        File.WriteAllText(_path, json);
    }
}

public sealed class PendingAnalysisEntry
{
    public Guid Id { get; set; }

    public string Kind { get; set; } = "season";

    public bool Force { get; set; }
}