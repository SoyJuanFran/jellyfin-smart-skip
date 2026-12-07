// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Services;
using Jellyfin.Plugin.SmartSkip.Storage;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class AnalysisQueueStoreTests
{
    [Fact]
    public void Round_trip_persists_pending_entries()
    {
        var path = Path.Combine(Path.GetTempPath(), "smartskip-queue-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new AnalysisQueueStore(path);
            var id = Guid.NewGuid();
            store.Add(new PendingAnalysisEntry { Id = id, Kind = AnalysisQueueService.SeasonKind, Force = true });
            store.Add(new PendingAnalysisEntry { Id = id, Kind = AnalysisQueueService.SeasonKind, Force = true });

            var reloaded = new AnalysisQueueStore(path);
            var entries = reloaded.LoadAll();
            Assert.Single(entries);
            Assert.Equal(id, entries[0].Id);
            Assert.True(entries[0].Force);

            reloaded.Remove(id, AnalysisQueueService.SeasonKind);
            Assert.Empty(reloaded.LoadAll());
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}