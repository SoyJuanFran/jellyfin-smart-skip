// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Web;

public static class WebIndexScriptInjector
{
    public const string JellyfinEnhancedMarker = "/JellyfinEnhanced/script";
    public const string SmartSkipMarker = "/SmartSkip/client.js";

    public static string InjectScriptTag(string html, string scriptTag)
    {
        if (string.IsNullOrEmpty(html))
        {
            return html;
        }

        if (html.Contains(SmartSkipMarker, StringComparison.OrdinalIgnoreCase))
        {
            return html;
        }

        var bodyClose = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        if (bodyClose >= 0)
        {
            return html[..bodyClose] + scriptTag + "\n" + html[bodyClose..];
        }

        var headClose = html.LastIndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (headClose >= 0)
        {
            return html[..headClose] + scriptTag + "\n" + html[headClose..];
        }

        return html + scriptTag;
    }
}