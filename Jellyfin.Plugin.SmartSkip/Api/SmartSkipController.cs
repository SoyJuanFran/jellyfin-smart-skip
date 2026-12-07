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
        var episodes = _libraryManager.GetItemList(new InternalItemsQuery
        {
            ParentId = seriesId,
            IncludeItemTypes = [BaseItemKind.Episode],
            Recursive = true,
        }).OfType<Episode>();

        var payload = new List<object>();
        foreach (var episode in episodes)
        {
            var record = _store.Load(episode.Id);
            if (record is null)
            {
                continue;
            }

            payload.Add(new
            {
                itemId = episode.Id,
                name = episode.Name,
                segments = record.Segments,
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
}