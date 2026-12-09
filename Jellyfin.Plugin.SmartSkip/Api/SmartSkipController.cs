// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Net.Mime;
using Jellyfin.Plugin.SmartSkip.Services;
using Jellyfin.Plugin.SmartSkip.Storage;
using MediaBrowser.Controller.Entities;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartSkip.Api;

[ApiController]
[Route("SmartSkip")]
public sealed class SmartSkipController : ControllerBase
{
    private readonly AnalysisCoordinator _coordinator;
    private readonly AnalysisQueueService _queue;
    private readonly SegmentJsonStore _store;
    private readonly ILibraryManager _libraryManager;

    public SmartSkipController(
        AnalysisCoordinator coordinator,
        AnalysisQueueService queue,
        SegmentJsonStore store,
        ILibraryManager libraryManager)
    {
        _coordinator = coordinator;
        _queue = queue;
        _store = store;
        _libraryManager = libraryManager;
    }

    [HttpGet("client.js")]
    [AllowAnonymous]
    public IActionResult ClientScript()
    {
        var body = Plugin.ReadEmbeddedWebResource("client.js");
        if (body is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return Content(body, "application/javascript; charset=utf-8");
    }

    [HttpGet("ClientConfig")]
    [Authorize]
    public IActionResult ClientConfig()
    {
        var cfg = Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();
        return Ok(new
        {
            skipKey = cfg.SkipKey,
            skipIntroWithKey = cfg.SkipIntroWithKey,
            skipCreditsWithKey = cfg.SkipCreditsWithKey,
            showSkipButton = cfg.ShowSkipButton,
            autoSkipIntro = cfg.AutoSkipIntro,
            autoSkipCredits = cfg.AutoSkipCredits,
        });
    }

    [HttpGet("Segments/{itemId:guid}")]
    [Authorize]
    public IActionResult GetSegments(Guid itemId)
    {
        var record = _store.Load(itemId);
        if (record is null)
        {
            return Ok(Array.Empty<object>());
        }

        var segments = record.Segments.Select(s => new
        {
            type = s.Type,
            startSeconds = s.StartSeconds,
            endSeconds = s.EndSeconds,
        });
        return Ok(segments);
    }

    [HttpGet("Series/{seriesId:guid}/Segments")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult GetSeriesSegments(Guid seriesId)
    {
        var series = _libraryManager.GetItemById(seriesId) as Series;
        var seriesName = series?.Name;

        var episodes = _libraryManager.GetItemList(new InternalItemsQuery
        {
            ParentId = seriesId,
            IncludeItemTypes = [BaseItemKind.Episode],
            Recursive = true,
        }).OfType<Episode>().OrderBy(e => e.ParentIndexNumber ?? 0).ThenBy(e => e.IndexNumber ?? 0);

        var payload = new List<object>();
        foreach (var episode in episodes)
        {
            var record = _store.Load(episode.Id);
            SegmentSeconds? intro = null;
            SegmentSeconds? outro = null;
            if (record is not null)
            {
                foreach (var seg in record.Segments)
                {
                    if (string.Equals(seg.Type, "Intro", StringComparison.OrdinalIgnoreCase))
                    {
                        intro = new SegmentSeconds(seg.StartSeconds, seg.EndSeconds);
                    }
                    else if (string.Equals(seg.Type, "Outro", StringComparison.OrdinalIgnoreCase))
                    {
                        outro = new SegmentSeconds(seg.StartSeconds, seg.EndSeconds);
                    }
                }
            }

            payload.Add(new
            {
                itemId = episode.Id,
                seriesName,
                seasonNumber = episode.ParentIndexNumber,
                episodeNumber = episode.IndexNumber,
                episodeName = episode.Name,
                intro,
                outro,
            });
        }

        return Ok(payload);
    }

    [HttpPost("Analyze")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult Analyze([FromQuery] Guid? seriesId, [FromQuery] Guid? seasonId, [FromQuery] bool force = false)
    {
        _coordinator.QueueSeasonOrSeries(seriesId, seasonId, force);
        return Accepted();
    }

    [HttpGet("Status")]
    [Authorize]
    public IActionResult Status() => Ok(_queue.GetStatus());

    private sealed record SegmentSeconds(double Start, double End);
}