// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using Jellyfin.Plugin.SmartSkip.Analysis;

namespace SmartSkip.Cli;

public static class ScoreCommand
{
    public static int Run(string referencePath, string resultsPath)
    {
        var reference = JsonSerializer.Deserialize<List<ReferenceEpisode>>(File.ReadAllText(referencePath)) ?? [];
        var results = JsonSerializer.Deserialize<List<AnalysisEpisodeResult>>(File.ReadAllText(resultsPath)) ?? [];
        var resultsById = results
            .GroupBy(result => ReferenceItemId.Normalize(result.ItemId), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);

        var seriesGroups = reference.GroupBy(episode => episode.Series, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key);
        var totals = new ScoreBucket();
        var harmfulEpisodes = new List<string>();

        foreach (var seriesGroup in seriesGroups)
        {
            var bucket = new ScoreBucket();
            foreach (var episode in seriesGroup)
            {
                if (!resultsById.TryGetValue(ReferenceItemId.Normalize(episode.ItemId), out var ours))
                {
                    continue;
                }

                ScoreIntro(episode, ours, bucket, harmfulEpisodes);
                ScoreCredits(episode, ours, bucket, harmfulEpisodes);
            }

            PrintRow(seriesGroup.Key, bucket);
            totals.Add(bucket);
        }

        Console.WriteLine();
        PrintRow("TOTAL", totals);
        if (harmfulEpisodes.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Harmful episodes:");
            foreach (var line in harmfulEpisodes.OrderBy(line => line, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine("  " + line);
            }
        }

        return 0;
    }

    private static bool ShouldIgnore(ReferenceEpisode reference, string segmentType) =>
        reference.Ignore.Any(
            ignored => ignored.Equals(segmentType, StringComparison.OrdinalIgnoreCase)
                || (segmentType.Equals("Outro", StringComparison.OrdinalIgnoreCase)
                    && ignored.Equals("Credits", StringComparison.OrdinalIgnoreCase)));

    private static void ScoreIntro(ReferenceEpisode reference, AnalysisEpisodeResult ours, ScoreBucket bucket, List<string> harmfulEpisodes)
    {
        if (ShouldIgnore(reference, "Intro"))
        {
            return;
        }

        var isIntro = reference.IntroSkipper.FirstOrDefault(segment => segment.Type.Equals("Intro", StringComparison.OrdinalIgnoreCase));
        var ourIntro = ours.Segments.FirstOrDefault(segment => segment.Type.Equals("Intro", StringComparison.OrdinalIgnoreCase));
        if (isIntro is null)
        {
            if (ourIntro is not null)
            {
                bucket.IntroExtra++;
            }

            return;
        }

        bucket.IntroTotalIs++;
        if (ourIntro is null)
        {
            bucket.IntroMissing++;
            return;
        }

        bucket.IntroFound++;
        var delta = Math.Abs(ourIntro.Start - isIntro.Start);
        if (delta <= 2)
        {
            bucket.IntroWithin2++;
        }
        else if (delta <= 5)
        {
            bucket.IntroWithin5++;
        }
        else
        {
            bucket.IntroBeyond5++;
        }

        if (ReferenceScoring.IsHarmfulIntro(ourIntro.Start, ourIntro.End, isIntro.Start, isIntro.End))
        {
            bucket.Harmful++;
            harmfulEpisodes.Add($"{reference.Series} S{reference.Season}E{reference.Episode} intro");
        }
    }

    private static void ScoreCredits(ReferenceEpisode reference, AnalysisEpisodeResult ours, ScoreBucket bucket, List<string> harmfulEpisodes)
    {
        if (ShouldIgnore(reference, "Credits"))
        {
            return;
        }

        var isCredits = reference.IntroSkipper.FirstOrDefault(segment => segment.Type.Equals("Credits", StringComparison.OrdinalIgnoreCase));
        var ourOutro = ours.Segments.FirstOrDefault(segment => segment.Type.Equals("Outro", StringComparison.OrdinalIgnoreCase));
        var isPreview = reference.IntroSkipper.FirstOrDefault(segment => segment.Type.Equals("Preview", StringComparison.OrdinalIgnoreCase));
        var ourPreview = ours.Segments.FirstOrDefault(segment => segment.Type.Equals("Preview", StringComparison.OrdinalIgnoreCase));
        if (isCredits is null)
        {
            if (ourOutro is not null)
            {
                bucket.CreditsExtra++;
            }

            return;
        }

        bucket.CreditsTotalIs++;
        if (ourOutro is null)
        {
            bucket.CreditsMissing++;
            return;
        }

        bucket.CreditsFound++;
        var startDelta = Math.Abs(ourOutro.Start - isCredits.Start);
        if (startDelta <= 2)
        {
            bucket.CreditsStartWithin2++;
        }
        else if (startDelta <= 5)
        {
            bucket.CreditsStartWithin5++;
        }
        else
        {
            bucket.CreditsStartBeyond5++;
        }

        var endDelta = Math.Abs(ourOutro.End - isCredits.End);
        if (endDelta <= 2)
        {
            bucket.CreditsEndWithin2++;
        }
        else if (endDelta <= 5)
        {
            bucket.CreditsEndWithin5++;
        }
        else
        {
            bucket.CreditsEndBeyond5++;
        }

        var runtime = reference.Runtime > 0 ? reference.Runtime : ours.Runtime;
        if (ReferenceScoring.IsHarmfulOutro(
            ourOutro.Start,
            ourOutro.End,
            isCredits.Start,
            isCredits.End,
            ourPreview?.Start,
            isPreview?.Start,
            runtime > 0 ? runtime : ourOutro.End + 60))
        {
            bucket.Harmful++;
            harmfulEpisodes.Add($"{reference.Series} S{reference.Season}E{reference.Episode} outro");
        }
    }

    private static void PrintRow(string label, ScoreBucket bucket)
    {
        var introWithin5Total = bucket.IntroWithin2 + bucket.IntroWithin5;
        var creditsStartWithin5Total = bucket.CreditsStartWithin2 + bucket.CreditsStartWithin5;
        Console.WriteLine(
            $"{label,-28} Intro {bucket.IntroFound}/{bucket.IntroTotalIs} (≤2 {bucket.IntroWithin2}, ≤5 {introWithin5Total}, >5 {bucket.IntroBeyond5}, miss {bucket.IntroMissing}, extra {bucket.IntroExtra}) | Credits {bucket.CreditsFound}/{bucket.CreditsTotalIs} (≤2 {bucket.CreditsStartWithin2}, ≤5 {creditsStartWithin5Total}, >5 {bucket.CreditsStartBeyond5}, miss {bucket.CreditsMissing}, extra {bucket.CreditsExtra}) | Outro end (≤2 {bucket.CreditsEndWithin2}, ≤5 {bucket.CreditsEndWithin2 + bucket.CreditsEndWithin5}, >5 {bucket.CreditsEndBeyond5}) | harmful {bucket.Harmful}");
    }

    private sealed class ScoreBucket
    {
        public int IntroTotalIs { get; set; }
        public int IntroFound { get; set; }
        public int IntroWithin2 { get; set; }
        public int IntroWithin5 { get; set; }
        public int IntroBeyond5 { get; set; }
        public int IntroMissing { get; set; }
        public int IntroExtra { get; set; }
        public int CreditsTotalIs { get; set; }
        public int CreditsFound { get; set; }
        public int CreditsStartWithin2 { get; set; }
        public int CreditsStartWithin5 { get; set; }
        public int CreditsStartBeyond5 { get; set; }
        public int CreditsEndWithin2 { get; set; }
        public int CreditsEndWithin5 { get; set; }
        public int CreditsEndBeyond5 { get; set; }
        public int CreditsMissing { get; set; }
        public int CreditsExtra { get; set; }
        public int Harmful { get; set; }

        public void Add(ScoreBucket other)
        {
            IntroTotalIs += other.IntroTotalIs;
            IntroFound += other.IntroFound;
            IntroWithin2 += other.IntroWithin2;
            IntroWithin5 += other.IntroWithin5;
            IntroBeyond5 += other.IntroBeyond5;
            IntroMissing += other.IntroMissing;
            IntroExtra += other.IntroExtra;
            CreditsTotalIs += other.CreditsTotalIs;
            CreditsFound += other.CreditsFound;
            CreditsStartWithin2 += other.CreditsStartWithin2;
            CreditsStartWithin5 += other.CreditsStartWithin5;
            CreditsStartBeyond5 += other.CreditsStartBeyond5;
            CreditsEndWithin2 += other.CreditsEndWithin2;
            CreditsEndWithin5 += other.CreditsEndWithin5;
            CreditsEndBeyond5 += other.CreditsEndBeyond5;
            CreditsMissing += other.CreditsMissing;
            CreditsExtra += other.CreditsExtra;
            Harmful += other.Harmful;
        }
    }
}