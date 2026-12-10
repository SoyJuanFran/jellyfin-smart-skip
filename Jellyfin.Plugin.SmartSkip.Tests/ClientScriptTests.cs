// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class ClientScriptTests
{
    [Fact]
    public void Client_config_stamp_is_url_safe_in_query_string()
    {
        var stamp = Uri.EscapeDataString("S|true|true|false|false");
        Assert.DoesNotContain("|", stamp, StringComparison.Ordinal);
        Assert.Contains("%7C", stamp, StringComparison.Ordinal);
    }

    [Fact]
    public void Client_script_uses_window_capture_and_not_getCurrentItemId()
    {
        var script = Plugin.ReadEmbeddedWebResource("client.js");
        Assert.NotNull(script);
        Assert.Contains("window.addEventListener('keydown'", script, StringComparison.Ordinal);
        Assert.Contains(", true)", script, StringComparison.Ordinal);
        Assert.DoesNotContain("getCurrentItemId", script, StringComparison.Ordinal);
        Assert.Contains("window.SmartSkip._test", script, StringComparison.Ordinal);
        Assert.Contains("SmartSkip/Segments/", script, StringComparison.Ordinal);
        Assert.DoesNotContain("MediaSegments/", script, StringComparison.Ordinal);
        Assert.Contains("skipIntroWithKey", script, StringComparison.Ordinal);
        Assert.Contains("showSkipButton", script, StringComparison.Ordinal);
        Assert.Contains("smart-skip-segment-button", script, StringComparison.Ordinal);
        Assert.Contains("skipSegmentButtonLabel", script, StringComparison.Ordinal);
        Assert.Contains("skippedSegmentToast", script, StringComparison.Ordinal);
        Assert.Contains("MediaSegmentSkipPrompt", script, StringComparison.Ordinal);
        Assert.Contains("resolveUserLocale", script, StringComparison.Ordinal);
        Assert.DoesNotContain("'Skip Intro'", script, StringComparison.Ordinal);
    }
}