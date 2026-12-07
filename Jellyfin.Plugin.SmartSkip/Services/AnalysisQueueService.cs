// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Concurrent;
using Jellyfin.Plugin.SmartSkip.Storage;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class AnalysisQueueService : BackgroundService
{
    public const string SeasonKind = "season";
    public const string MovieKind = "movie";

    private readonly ILibraryManager _libraryManager;
    private readonly SeasonAnalysisService _analysis;
    private readonly AnalysisQueueStore _queueStore;
    private readonly ILogger<AnalysisQueueService> _logger;
    private readonly ConcurrentQueue<(Guid Id, string Kind, bool Force)> _workQueue = new();
    private readonly HashSet<(Guid Id, string Kind)> _queued = new();
    private readonly object _gate = new();
    private string? _lastError;
    private double _progress;
    private string _phase = "Idle";
    private string? _currentLabel;
    private int _completedInSession;
    private bool _sessionActive;
    private Task? _resumeTask;

    public AnalysisQueueService(
        ILibraryManager libraryManager,
        SeasonAnalysisService analysis,
        AnalysisQueueStore queueStore,
        ILogger<AnalysisQueueService> logger)
    {
        _libraryManager = libraryManager;
        _analysis = analysis;
        _queueStore = queueStore;
        _logger = logger;
    }

    public void QueueSeason(Guid seasonId, bool force = false) => Enqueue(seasonId, SeasonKind, force);

    public void QueueMovie(Guid movieId, bool force = false) => Enqueue(movieId, MovieKind, force);

    private void Enqueue(Guid id, string kind, bool force)
    {
        lock (_gate)
        {
            var key = (id, kind);
            if (!_queued.Add(key))
            {
                return;
            }

            _workQueue.Enqueue((id, kind, force));
            _phase = "Queued";
            _queueStore.Add(new PendingAnalysisEntry { Id = id, Kind = kind, Force = force });
        }
    }

    public object GetStatus()
    {
        lock (_gate)
        {
            var pending = _queued.Count;
            var totalInRun = _sessionActive ? _completedInSession + pending + (_currentLabel is not null ? 1 : 0) : 0;
            return new
            {
                phase = _phase,
                progress = _progress,
                queuedSeasons = pending,
                seasonsDone = _completedInSession,
                totalInRun,
                currentItem = _currentLabel,
                lastError = _lastError,
            };
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _resumeTask = ResumePersistedQueueAfterDelayAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!_workQueue.TryDequeue(out var work))
            {
                lock (_gate)
                {
                    _phase = "Idle";
                    _currentLabel = null;
                    _sessionActive = false;
                    _completedInSession = 0;
                    _progress = 0;
                }

                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
                continue;
            }

            var (itemId, kind, force) = work;
            lock (_gate)
            {
                if (!_sessionActive)
                {
                    _sessionActive = true;
                    _completedInSession = 0;
                }

                _currentLabel = ResolveLabel(itemId, kind);
                _phase = $"Analyzing {_currentLabel ?? itemId.ToString()}";
                _progress = 0;
            }

            try
            {
                var seasonProgress = new Progress<double>(p =>
                {
                    lock (_gate)
                    {
                        _progress = p;
                    }
                });

                if (kind == MovieKind)
                {
                    var movie = _libraryManager.GetItemById(itemId) as Movie;
                    if (movie is not null)
                    {
                        await _analysis.AnalyzeMovieAsync(movie, force, stoppingToken, seasonProgress).ConfigureAwait(false);
                    }
                }
                else
                {
                    var season = _libraryManager.GetItemById(itemId) as Season;
                    if (season is not null)
                    {
                        await _analysis.AnalyzeSeasonAsync(season, force, stoppingToken, seasonProgress).ConfigureAwait(false);
                    }
                }

                lock (_gate)
                {
                    _progress = 100;
                    _lastError = null;
                    _completedInSession++;
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _lastError = ex.Message;
                }

                _logger.LogError(ex, "Analysis failed for {ItemId} ({Kind})", itemId, kind);
            }
            finally
            {
                lock (_gate)
                {
                    _queued.Remove((itemId, kind));
                    _currentLabel = null;
                }

                _queueStore.Remove(itemId, kind);
                UpdateRunProgress();
            }
        }
    }

    private void UpdateRunProgress()
    {
        lock (_gate)
        {
            if (!_sessionActive)
            {
                return;
            }

            var pending = _queued.Count;
            var total = _completedInSession + pending + (_currentLabel is not null ? 1 : 0);
            _progress = total == 0 ? 100 : (double)_completedInSession / total * 100;
        }
    }

    private async Task ResumePersistedQueueAfterDelayAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        foreach (var entry in _queueStore.LoadAll())
        {
            if (entry.Kind == MovieKind)
            {
                QueueMovie(entry.Id, entry.Force);
            }
            else
            {
                QueueSeason(entry.Id, entry.Force);
            }
        }
    }

    private string? ResolveLabel(Guid itemId, string kind)
    {
        if (kind == MovieKind)
        {
            return _libraryManager.GetItemById(itemId)?.Name;
        }

        var season = _libraryManager.GetItemById(itemId) as Season;
        if (season is null)
        {
            return null;
        }

        var series = season.Series ?? _libraryManager.GetItemById(season.SeriesId) as Series;
        var seriesName = series?.Name ?? "Series";
        if (season.IndexNumber is int seasonNumber)
        {
            return $"{seriesName} — Season {seasonNumber}";
        }

        return $"{seriesName} — {season.Name}";
    }
}