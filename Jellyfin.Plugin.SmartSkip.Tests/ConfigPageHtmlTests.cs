// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class ConfigPageHtmlTests
{
    [Fact]
    public void Config_page_has_inline_script_and_translate_no()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Jellyfin.Plugin.SmartSkip", "Web", "configPage.html");
        path = Path.GetFullPath(path);
        var html = File.ReadAllText(path);
        Assert.Contains("translate=\"no\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("configPage.js", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Skip controls", html, StringComparison.Ordinal);
        Assert.Contains("id=\"SkipKeyCapture\"", html, StringComparison.Ordinal);
        Assert.Contains("Enable intro skip", html, StringComparison.Ordinal);
        Assert.Contains("Enable credits/outro skip", html, StringComparison.Ordinal);
        Assert.Contains("ShowSkipButton", html, StringComparison.Ordinal);
        Assert.Contains("Publish Smart Skip segments to Jellyfin Media Segments", html, StringComparison.Ordinal);
        Assert.Contains("captureSkipKeyFromEvent", html, StringComparison.Ordinal);
    }
}