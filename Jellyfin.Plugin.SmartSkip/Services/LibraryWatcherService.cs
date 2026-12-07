// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class LibraryWatcherService : IHostedService
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMinutes(5);

    private readonly ILibraryManager _libraryManager;
    private readonly AnalysisQueueService _queue;
    private readonly ILogger<LibraryWatcherService> _logger;
    private readonly Dictionary<Guid, DateTime> _pendingSeasons = new();
    private readonly object _gate = new();
    private Timer? _timer;

    public LibraryWatcherService(
        ILibraryManager libraryManager,
        AnalysisQueueService queue,
        ILogger<LibraryWatcherService> logger)
    {
        _libraryManager = libraryManager;
        _queue = queue;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemUpdated += OnItemChanged;
        _timer = new Timer(FlushDebounced, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemUpdated -= OnItemChanged;
        _timer?.Dispose();
        return Task.CompletedTask;
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null || !config.AnalyzeNewContent)
        {
            return;
        }

        if (e.Item is not Episode episode)
        {
            return;
        }

        if (!LibraryFilterService.ItemInSelectedLibraries(_libraryManager, episode, config.SelectedLibraries))
        {
            return;
        }

        var seasonId = episode.ParentId;
        if (seasonId == Guid.Empty)
        {
            return;
        }

        lock (_gate)
        {
            _pendingSeasons[seasonId] = DateTime.UtcNow.Add(Debounce);
        }
    }

    private void FlushDebounced(object? state)
    {
        List<Guid> due = [];
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            foreach (var (seasonId, when) in _pendingSeasons.ToList())
            {
                if (when <= now)
                {
                    due.Add(seasonId);
                    _pendingSeasons.Remove(seasonId);
                }
            }
        }

        foreach (var seasonId in due)
        {
            _logger.LogInformation("Queueing debounced season analysis {SeasonId}", seasonId);
            _queue.QueueSeason(seasonId);
        }
    }
}