// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Models;

namespace Jellyfin.Plugin.SmartSkip.FFmpeg;

public interface IChromaprintFfmpeg
{
    Task<uint[]> FingerprintAsync(string mediaPath, double startSeconds, double durationSeconds, CancellationToken cancellationToken);

    Task<IReadOnlyList<BlackFrame>> DetectBlackFramesAsync(
        string mediaPath,
        double rangeStartSeconds,
        double rangeEndSeconds,
        int minimumBlackPercentage,
        int blackFrameThreshold,
        int blackframeAmount,
        CancellationToken cancellationToken);
}