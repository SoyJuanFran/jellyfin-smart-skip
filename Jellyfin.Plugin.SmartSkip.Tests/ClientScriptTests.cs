// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Tests;

public sealed class ClientScriptTests
{
    [Fact]
    public void Client_script_uses_window_capture_and_not_getCurrentItemId()
    {
        var script = Plugin.ReadEmbeddedWebResource("client.js");
        Assert.NotNull(script);
        Assert.Contains("window.addEventListener('keydown'", script, StringComparison.Ordinal);
        Assert.Contains(", true)", script, StringComparison.Ordinal);
        Assert.DoesNotContain("getCurrentItemId", script, StringComparison.Ordinal);
        Assert.Contains("window.SmartSkip._test", script, StringComparison.Ordinal);
    }
}