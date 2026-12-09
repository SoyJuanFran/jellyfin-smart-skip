// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Configuration;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class ConfigDefaultsTests
{
    [Fact]
    public void Defaults_match_spec()
    {
        var cfg = new PluginConfiguration();
        Assert.Equal("S", cfg.SkipKey);
        Assert.True(cfg.SkipIntroWithKey);
        Assert.True(cfg.SkipCreditsWithKey);
        Assert.True(cfg.ShowSkipButton);
        Assert.True(cfg.PublishMediaSegments);
        Assert.True(cfg.AnalyzeNewContent);
        Assert.Equal(1, cfg.ClampedMaxParallelism);
        Assert.False(cfg.DetectCreditsInMovies);
        Assert.True(cfg.UseChapterMarkers);
    }
}