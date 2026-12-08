// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;

namespace SmartSkip.Cli;

public static class ScoreCommand
{
    public static int Run(string referencePath, string resultsPath)
    {
        var reference = JsonSerializer.Deserialize<List<ReferenceEpisode>>(File.ReadAllText(referencePath)) ?? [];
        var results = JsonSerializer.Deserialize<List<AnalysisEpisodeResult>>(File.ReadAllText(resultsPath)) ?? [];
        var resultsById = results.ToDictionary(result => result.ItemId, StringComparer.OrdinalIgnoreCase);

        var seriesGroups = reference.GroupBy(episode => episode.Series, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key);
        var totals = new ScoreBucket();

        foreach (var seriesGroup in seriesGroups)
        {
            var bucket = new ScoreBucket();
            foreach (var episode in seriesGroup)
            {
                if (!resultsById.TryGetValue(episode.ItemId, out var ours))
                {
                    continue;
                }

                ScoreIntro(episode, ours, bucket);
                ScoreCredits(episode, ours, bucket);
            }

            PrintRow(seriesGroup.Key, bucket);
            totals.Add(bucket);
        }

        Console.WriteLine();
        PrintRow("TOTAL", totals);
        return 0;
    }

    private static void ScoreIntro(ReferenceEpisode reference, AnalysisEpisodeResult ours, ScoreBucket bucket)
    {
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

        var outside = Math.Max(0, ourIntro.Start - isIntro.Start) + Math.Max(0, ourIntro.End - isIntro.End);
        var insideShortfall = Math.Max(0, isIntro.Start - ourIntro.Start) + Math.Max(0, isIntro.End - ourIntro.End);
        if (outside > 10 || insideShortfall > 10)
        {
            bucket.Harmful++;
        }
    }

    private static void ScoreCredits(ReferenceEpisode reference, AnalysisEpisodeResult ours, ScoreBucket bucket)
    {
        var isCredits = reference.IntroSkipper.FirstOrDefault(segment => segment.Type.Equals("Credits", StringComparison.OrdinalIgnoreCase));
        var ourOutro = ours.Segments.FirstOrDefault(segment => segment.Type.Equals("Outro", StringComparison.OrdinalIgnoreCase));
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

        if (ourOutro.Start < isCredits.Start - 10)
        {
            bucket.Harmful++;
        }
    }

    private static void PrintRow(string label, ScoreBucket bucket)
    {
        Console.WriteLine(
            $"{label,-22} Intro {bucket.IntroFound}/{bucket.IntroTotalIs} (≤2 {bucket.IntroWithin2}, ≤5 {bucket.IntroWithin5}, >5 {bucket.IntroBeyond5}, miss {bucket.IntroMissing}, extra {bucket.IntroExtra}) | Credits start {bucket.CreditsFound}/{bucket.CreditsTotalIs} (≤2 {bucket.CreditsStartWithin2}, ≤5 {bucket.CreditsStartWithin5}, >5 {bucket.CreditsStartBeyond5}, miss {bucket.CreditsMissing}, extra {bucket.CreditsExtra}) | Outro end (≤2 {bucket.CreditsEndWithin2}, ≤5 {bucket.CreditsEndWithin5}, >5 {bucket.CreditsEndBeyond5}) | harmful {bucket.Harmful}");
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