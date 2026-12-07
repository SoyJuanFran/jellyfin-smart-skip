// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Concurrent;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class AnalysisQueueService : BackgroundService
{
    private readonly ILibraryManager _libraryManager;
    private readonly SeasonAnalysisService _analysis;
    private readonly ILogger<AnalysisQueueService> _logger;
    private readonly ConcurrentQueue<(Guid SeasonId, bool Force)> _seasonQueue = new();
    private readonly HashSet<Guid> _queued = new();
    private readonly object _gate = new();
    private string? _lastError;
    private double _progress;
    private string _phase = "Idle";

    public AnalysisQueueService(
        ILibraryManager libraryManager,
        SeasonAnalysisService analysis,
        ILogger<AnalysisQueueService> logger)
    {
        _libraryManager = libraryManager;
        _analysis = analysis;
        _logger = logger;
    }

    public void QueueSeason(Guid seasonId, bool force = false)
    {
        lock (_gate)
        {
            if (_queued.Add(seasonId))
            {
                _seasonQueue.Enqueue((seasonId, force));
                _phase = "Queued";
            }
        }
    }

    public object GetStatus()
    {
        lock (_gate)
        {
            return new
            {
                phase = _phase,
                progress = _progress,
                queuedSeasons = _queued.Count,
                lastError = _lastError,
            };
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!_seasonQueue.TryDequeue(out var work))
            {
                _phase = "Idle";
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
                continue;
            }

            var (seasonId, force) = work;
            try
            {
                _phase = $"Analyzing season {seasonId}";
                _progress = 0;
                var season = _libraryManager.GetItemById(seasonId) as Season;
                if (season is not null)
                {
                    await _analysis.AnalyzeSeasonAsync(season, force, stoppingToken).ConfigureAwait(false);
                }

                _progress = 100;
                _lastError = null;
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                _logger.LogError(ex, "Season analysis failed for {SeasonId}", seasonId);
            }
            finally
            {
                lock (_gate)
                {
                    _queued.Remove(seasonId);
                }
            }
        }
    }
}