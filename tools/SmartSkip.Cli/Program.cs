// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace SmartSkip.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        return args[0] switch
        {
            "analyze" => await RunAnalyzeAsync(args[1..]),
            "score" => RunScore(args[1..]),
            "score-store" => RunScoreStore(args[1..]),
            "debug-credits" => await RunDebugCreditsAsync(args[1..]),
            "debug-intro-match" => await RunDebugIntroMatchAsync(args[1..]),
            _ => PrintUsage(),
        };
    }

    private static async Task<int> RunAnalyzeAsync(string[] args)
    {
        string? reference = null;
        string? series = null;
        string? output = null;
        string? fingerprintStore = null;
        string? seasonsFrom = null;
        string? progress = null;
        var fresh = false;
        bool? enforceIntroConsensus = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--reference" && i + 1 < args.Length)
            {
                reference = args[++i];
            }
            else if (args[i] == "--series" && i + 1 < args.Length)
            {
                series = args[++i];
            }
            else if (args[i] == "--out" && i + 1 < args.Length)
            {
                output = args[++i];
            }
            else if (args[i] == "--fingerprint-store" && i + 1 < args.Length)
            {
                fingerprintStore = args[++i];
            }
            else if (args[i] == "--seasons-from" && i + 1 < args.Length)
            {
                seasonsFrom = args[++i];
            }
            else if (args[i] == "--progress" && i + 1 < args.Length)
            {
                progress = args[++i];
            }
            else if (args[i] == "--fresh")
            {
                fresh = true;
            }
            else if (args[i] == "--enforce-intro-consensus")
            {
                enforceIntroConsensus = true;
            }
        }

        if (reference is null || output is null)
        {
            PrintUsage();
            return 1;
        }

        var store = string.IsNullOrWhiteSpace(fingerprintStore) ? null : new CliFingerprintStore(fingerprintStore);
        using var ffmpeg = new CliFfmpegService(fingerprintStore: store);
        var seasonFilter = LoadSeasonFilter(seasonsFrom);
        var progressPath = string.IsNullOrWhiteSpace(progress) ? output + ".progress.json" : progress;
        return await AnalyzeCommand.RunAsync(
            reference,
            series,
            seasonFilter,
            output,
            progressPath,
            fresh,
            enforceIntroConsensus,
            ffmpeg,
            CancellationToken.None).ConfigureAwait(false);
    }

    private static int RunScore(string[] args)
    {
        string? reference = null;
        string? results = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--reference" && i + 1 < args.Length)
            {
                reference = args[++i];
            }
            else if (args[i] == "--results" && i + 1 < args.Length)
            {
                results = args[++i];
            }
        }

        if (reference is null || results is null)
        {
            PrintUsage();
            return 1;
        }

        return ScoreCommand.Run(reference, results);
    }

    private static int RunScoreStore(string[] args)
    {
        string? reference = null;
        string? itemsDir = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--reference" && i + 1 < args.Length)
            {
                reference = args[++i];
            }
            else if (args[i] == "--items-dir" && i + 1 < args.Length)
            {
                itemsDir = args[++i];
            }
        }

        if (reference is null || itemsDir is null)
        {
            PrintUsage();
            return 1;
        }

        return ScoreStoreCommand.Run(reference, itemsDir);
    }

    private static HashSet<string>? LoadSeasonFilter(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(path))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            set.Add(trimmed);
        }

        return set;
    }

    private static async Task<int> RunDebugIntroMatchAsync(string[] args)
    {
        using var ffmpeg = new CliFfmpegService();
        return await DebugIntroMatchCommand.RunAsync(args, ffmpeg, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task<int> RunDebugCreditsAsync(string[] args)
    {
        if (args.Length < 2)
        {
            PrintUsage();
            return 1;
        }

        var path = args[0];
        var runtime = double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
        using var ffmpeg = new CliFfmpegService();
        return await DebugCreditsCommand.RunAsync(path, runtime, ffmpeg, CancellationToken.None).ConfigureAwait(false);
    }

    private static int PrintUsage()
    {
        Console.WriteLine("SmartSkip.Cli analyze --reference <json> [--series name] [--seasons-from file] [--fingerprint-store dir] [--progress path] [--fresh] [--enforce-intro-consensus] --out <json>");
        Console.WriteLine("SmartSkip.Cli score --reference <json> --results <json>");
        Console.WriteLine("SmartSkip.Cli score-store --reference <json> --items-dir <smartskip/items>");
        Console.WriteLine("SmartSkip.Cli debug-credits <path> <runtime>");
        Console.WriteLine("SmartSkip.Cli debug-intro-match --reference <json> --item-id <id> [--fingerprint-store dir]");
        return 1;
    }
}