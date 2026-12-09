// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.Models;
namespace SmartSkip.Cli;

internal static class DebugIntroMatchCommand
{
    private const double IntroAnalysisPercent = 25.0;
    private const double IntroAnalysisMaxSeconds = 600.0;

    public static async Task<int> RunAsync(string[] args, CliFfmpegService ffmpeg, CancellationToken cancellationToken)
    {
        string? referencePath = null;
        string? itemIdText = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--reference" && i + 1 < args.Length)
            {
                referencePath = args[++i];
            }
            else if (args[i] == "--item-id" && i + 1 < args.Length)
            {
                itemIdText = args[++i];
            }
        }

        if (referencePath is null || itemIdText is null)
        {
            Console.Error.WriteLine("usage: debug-intro-match --reference <json> --item-id <id>");
            return 1;
        }

        var reference = JsonSerializer.Deserialize<List<ReferenceEpisode>>(File.ReadAllText(referencePath)) ?? [];
        var target = reference.FirstOrDefault(episode =>
            episode.ItemId.Equals(itemIdText, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            Console.Error.WriteLine($"item-id {itemIdText} not found in reference");
            return 1;
        }

        var season = reference
            .Where(episode => episode.SeasonId == target.SeasonId)
            .OrderBy(episode => episode.Episode)
            .ToList();
        var options = new FingerprintComparisonOptions();
        var introFps = new Dictionary<Guid, uint[]>();
        foreach (var episode in season)
        {
            if (!File.Exists(episode.Path))
            {
                Console.Error.WriteLine($"skip missing: {episode.Path}");
                continue;
            }

            var itemId = AnalyzeCommand.GuidFromReferenceId(episode.ItemId);
            var introLen = Math.Min(episode.Runtime * (IntroAnalysisPercent / 100.0), IntroAnalysisMaxSeconds);
            introFps[itemId] = await ffmpeg.FingerprintEpisodeAsync(
                itemId,
                "intro",
                episode.Path,
                0,
                introLen,
                cancellationToken).ConfigureAwait(false);
        }

        var targetId = AnalyzeCommand.GuidFromReferenceId(target.ItemId);
        if (!introFps.TryGetValue(targetId, out var probe) || probe.Length == 0)
        {
            Console.Error.WriteLine("no intro fingerprint for target episode");
            return 1;
        }

        var introCandidates = BuildIntroCandidates(season, introFps, options);
        if (!introCandidates.TryGetValue(targetId, out var targetCandidates) || targetCandidates.Count == 0)
        {
            Console.Error.WriteLine("no intro fingerprint candidates for target");
            return 1;
        }

        var introFpCount = season.Count(ep => introFps.ContainsKey(AnalyzeCommand.GuidFromReferenceId(ep.ItemId)));
        var intro = ChromaprintFingerprintComparer.SelectIntroCandidate(
            targetCandidates,
            options,
            introFpCount);
        Console.WriteLine($"matchedIntro={intro.Start.ToString(CultureInfo.InvariantCulture)}-{intro.End.ToString(CultureInfo.InvariantCulture)} valid={intro.Valid}");

        var peers = season
            .Where(episode => !episode.ItemId.Equals(target.ItemId, StringComparison.OrdinalIgnoreCase))
            .Select(episode => introFps[AnalyzeCommand.GuidFromReferenceId(episode.ItemId)])
            .Where(fp => fp.Length > 0)
            .ToList();
        var support = ChromaprintFingerprintComparer.ComputeIntroPeerSupportPerSecond(probe, peers, intro, options);
        foreach (var (offset, fraction) in support)
        {
            var at = intro.Start + offset;
            Console.WriteLine(
                $"t+{offset.ToString("0", CultureInfo.InvariantCulture)}s abs={at.ToString("0.###", CultureInfo.InvariantCulture)} peerSupport={fraction.ToString("0.###", CultureInfo.InvariantCulture)}");
        }

        return 0;
    }

    private static Dictionary<Guid, List<TimeRangeSeconds>> BuildIntroCandidates(
        IReadOnlyList<ReferenceEpisode> episodes,
        IReadOnlyDictionary<Guid, uint[]> introFingerprints,
        FingerprintComparisonOptions options)
    {
        var map = new Dictionary<Guid, List<TimeRangeSeconds>>();
        var media = episodes
            .Select(episode => (Id: AnalyzeCommand.GuidFromReferenceId(episode.ItemId), episode.Runtime))
            .ToList();
        for (var i = 0; i < media.Count; i++)
        {
            for (var j = i + 1; j < media.Count; j++)
            {
                var leftId = media[i].Id;
                var rightId = media[j].Id;
                if (!introFingerprints.TryGetValue(leftId, out var fpLeft)
                    || !introFingerprints.TryGetValue(rightId, out var fpRight))
                {
                    continue;
                }

                var (lhs, rhs) = ChromaprintFingerprintComparer.Compare(
                    fpLeft,
                    fpRight,
                    FingerprintComparisonMode.Introduction,
                    options);
                if (lhs.Valid)
                {
                    Add(map, leftId, lhs);
                }

                if (rhs.Valid)
                {
                    Add(map, rightId, rhs);
                }
            }
        }

        return map;

        static void Add(Dictionary<Guid, List<TimeRangeSeconds>> dictionary, Guid id, TimeRangeSeconds range)
        {
            if (!dictionary.TryGetValue(id, out var list))
            {
                list = [];
                dictionary[id] = list;
            }

            list.Add(range);
        }
    }
}