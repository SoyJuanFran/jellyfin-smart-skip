// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Web;

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class WebIndexScriptInjectorTests
{
    private const string EnhancedTag = "<script plugin=\"Jellyfin Enhanced\" src=\"../JellyfinEnhanced/script?v=1\" defer></script>";
    private const string SmartTag = "<script plugin=\"Smart Skip\" src=\"../SmartSkip/client.js\" defer></script>";

    [Fact]
    public void Injects_before_body_and_preserves_enhanced_tag()
    {
        var html = "<html><head></head><body><div>app</div>" + EnhancedTag + "\n</body></html>";
        var result = WebIndexScriptInjector.InjectScriptTag(html, SmartTag);
        Assert.Contains(EnhancedTag, result);
        Assert.Contains(SmartTag, result);
        Assert.True(result.IndexOf(SmartTag, StringComparison.Ordinal) < result.IndexOf("</body>", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Idempotent_when_smart_skip_already_present()
    {
        var html = "<html><body>" + SmartTag + "</body></html>";
        var result = WebIndexScriptInjector.InjectScriptTag(html, SmartTag);
        Assert.Equal(html, result);
    }
}