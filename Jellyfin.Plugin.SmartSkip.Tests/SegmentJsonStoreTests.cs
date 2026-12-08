// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;
using Jellyfin.Plugin.SmartSkip.Storage;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class SegmentJsonStoreTests
{
    [Fact]
    public void Round_trip_item_record()
    {
        var root = Path.Combine(Path.GetTempPath(), "smartskip-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new SmartSkipPaths(root);
            var store = new SegmentJsonStore(paths);
            var id = Guid.NewGuid();
            var record = new ItemAnalysisRecord
            {
                ItemId = id,
                MediaPath = "C:\\tv\\ep.mkv",
                FileSize = 123,
                LastWriteTimeUtcTicks = 456,
                AnalyzedUtc = DateTime.UtcNow,
                AnalysisVersion = AnalysisVersion.Current,
                Segments =
                [
                    new StoredSegment { Type = "Intro", StartSeconds = 0, EndSeconds = 90 },
                ],
            };
            store.Save(record);
            var loaded = store.Load(id);
            Assert.NotNull(loaded);
            Assert.Equal("Intro", loaded!.Segments[0].Type);
            Assert.True(store.IsUnchanged(id, record.MediaPath, record.FileSize, record.LastWriteTimeUtcTicks));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}