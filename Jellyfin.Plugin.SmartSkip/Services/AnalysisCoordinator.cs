// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using MediaBrowser.Controller.Entities;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class AnalysisCoordinator
{
    private readonly ILibraryManager _libraryManager;
    private readonly SeasonAnalysisService _seasonAnalysis;
    private readonly AnalysisQueueService _queue;
    private readonly ILogger<AnalysisCoordinator> _logger;

    public AnalysisCoordinator(
        ILibraryManager libraryManager,
        SeasonAnalysisService seasonAnalysis,
        AnalysisQueueService queue,
        ILogger<AnalysisCoordinator> logger)
    {
        _libraryManager = libraryManager;
        _seasonAnalysis = seasonAnalysis;
        _queue = queue;
        _logger = logger;
    }

    public async Task RunFullLibraryScanAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null)
        {
            return;
        }

        var seasons = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Season],
            Recursive = true,
        }).OfType<Season>().ToList();

        var total = seasons.Count;
        var done = 0;
        foreach (var season in seasons)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!LibraryFilterService.ItemInSelectedLibraries(_libraryManager, season, config.SelectedLibraries))
            {
                done++;
                progress.Report(total == 0 ? 100 : (double)done / total * 100);
                continue;
            }

            var seasonProgress = new Progress<double>(fraction =>
            {
                var basePercent = total == 0 ? 0 : (double)done / total * 100;
                var slice = total == 0 ? 100 : 100.0 / total;
                progress.Report(basePercent + (fraction / 100.0) * slice);
            });
            await _seasonAnalysis.AnalyzeSeasonAsync(season, force: false, cancellationToken, seasonProgress).ConfigureAwait(false);
            done++;
            progress.Report(total == 0 ? 100 : (double)done / total * 100);
        }

        if (config.DetectCreditsInMovies)
        {
            var movies = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Movie],
                Recursive = true,
            }).OfType<Movie>();

            foreach (var movie in movies)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!LibraryFilterService.ItemInSelectedLibraries(_libraryManager, movie, config.SelectedLibraries))
                {
                    continue;
                }

                await _seasonAnalysis.AnalyzeMovieAsync(movie, force: false, cancellationToken).ConfigureAwait(false);
            }
        }

        progress.Report(100);
    }

    public void QueueSeasonOrSeries(Guid? seriesId, Guid? seasonId, bool force)
    {
        if (seasonId is Guid sid && sid != Guid.Empty)
        {
            _queue.QueueSeason(sid, force);
            return;
        }

        if (seriesId is Guid series && series != Guid.Empty)
        {
            var seasons = _libraryManager.GetItemList(new InternalItemsQuery
            {
                ParentId = series,
                IncludeItemTypes = [BaseItemKind.Season],
                Recursive = true,
            }).OfType<Season>();

            foreach (var season in seasons)
            {
                _queue.QueueSeason(season.Id, force);
            }
        }
    }
}