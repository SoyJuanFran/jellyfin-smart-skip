// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaSegments;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class SegmentPublishService
{
    private readonly IMediaSegmentManager _segmentManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<SegmentPublishService> _logger;

    public SegmentPublishService(
        IMediaSegmentManager segmentManager,
        ILibraryManager libraryManager,
        ILogger<SegmentPublishService> logger)
    {
        _segmentManager = segmentManager;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    public async Task PublishItemAsync(BaseItem item, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null || !config.PublishMediaSegments)
        {
            return;
        }

        if (!_segmentManager.IsTypeSupported(item))
        {
            return;
        }

        var libraryOptions = _libraryManager.GetLibraryOptions(item);
        try
        {
            await _segmentManager.RunSegmentPluginProviders(item, libraryOptions, forceOverwrite: true, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to refresh media segments for {ItemId}", item.Id);
        }
    }
}