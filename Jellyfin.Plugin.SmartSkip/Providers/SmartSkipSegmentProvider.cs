// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.SmartSkip.Storage;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model;
using MediaBrowser.Model.MediaSegments;

namespace Jellyfin.Plugin.SmartSkip.Providers;

public sealed class SmartSkipSegmentProvider : IMediaSegmentProvider
{
    private readonly SegmentJsonStore _store;
    private readonly FingerprintCache _fingerprints;

    public SmartSkipSegmentProvider(SegmentJsonStore store, FingerprintCache fingerprints)
    {
        _store = store;
        _fingerprints = fingerprints;
    }

    public string Name => "Smart Skip";

    public ValueTask<bool> Supports(BaseItem item) =>
        ValueTask.FromResult(item is Episode || item is MediaBrowser.Controller.Entities.Movies.Movie);

    public Task<IReadOnlyList<MediaSegmentDto>> GetMediaSegments(MediaSegmentGenerationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var config = Plugin.Instance?.Configuration;
        if (config is null || !config.PublishMediaSegments)
        {
            return Task.FromResult<IReadOnlyList<MediaSegmentDto>>([]);
        }

        var record = _store.Load(request.ItemId);
        if (record is null || record.Segments.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<MediaSegmentDto>>([]);
        }

        var list = new List<MediaSegmentDto>();
        foreach (var segment in record.Segments)
        {
            var type = segment.Type.Equals("Outro", StringComparison.OrdinalIgnoreCase)
                ? MediaSegmentType.Outro
                : segment.Type.Equals("Preview", StringComparison.OrdinalIgnoreCase)
                    ? MediaSegmentType.Preview
                    : segment.Type.Equals("Recap", StringComparison.OrdinalIgnoreCase)
                        ? MediaSegmentType.Recap
                        : MediaSegmentType.Intro;
            list.Add(new MediaSegmentDto
            {
                Id = Guid.NewGuid(),
                ItemId = request.ItemId,
                Type = type,
                StartTicks = (long)(segment.StartSeconds * 10_000_000),
                EndTicks = (long)(segment.EndSeconds * 10_000_000),
            });
        }

        return Task.FromResult<IReadOnlyList<MediaSegmentDto>>(list);
    }

    public Task CleanupExtractedData(Guid itemId, CancellationToken cancellationToken)
    {
        _store.Delete(itemId);
        _fingerprints.Delete(itemId);
        return Task.CompletedTask;
    }
}