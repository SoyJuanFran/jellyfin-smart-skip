// SPDX-FileCopyrightText: 2026 rlauuzo
// SPDX-FileCopyrightText: 2026 AbandonedCart
// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.FFmpeg;

public static partial class FfmpegOutputParser
{
    public static BlackFrame[] ParseBlackFrames(string raw)
    {
        var blackFrames = new List<BlackFrame>();
        foreach (var line in raw.Split('\n'))
        {
            var match = BlackFrameLine().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var frame = int.Parse(match.Groups["frame"].Value, CultureInfo.InvariantCulture);
            var percentage = int.Parse(match.Groups["pblack"].Value, CultureInfo.InvariantCulture);
            var time = double.Parse(match.Groups["time"].Value, CultureInfo.InvariantCulture);
            blackFrames.Add(new BlackFrame(percentage, time, frame));
        }

        return [.. blackFrames];
    }

    [GeneratedRegex(@"frame:(?<frame>\d+)\s+pblack:(?<pblack>\d+).*?\bt:(?<time>[-\d.]+)", RegexOptions.CultureInvariant)]
    private static partial Regex BlackFrameLine();
}