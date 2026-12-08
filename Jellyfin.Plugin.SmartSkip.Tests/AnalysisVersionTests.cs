// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;
using Jellyfin.Plugin.SmartSkip.Storage;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class AnalysisVersionTests
{
    [Fact]
    public void IsUnchanged_false_when_analysis_version_stale()
    {
        var root = Path.Combine(Path.GetTempPath(), "smartskip-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new SmartSkipPaths(root);
            var store = new SegmentJsonStore(paths);
            var id = Guid.NewGuid();
            store.Save(new ItemAnalysisRecord
            {
                ItemId = id,
                MediaPath = "C:\\tv\\ep.mkv",
                FileSize = 123,
                LastWriteTimeUtcTicks = 456,
                AnalysisVersion = "12.4.0.1",
            });
            Assert.False(store.IsUnchanged(id, "C:\\tv\\ep.mkv", 123, 456));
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