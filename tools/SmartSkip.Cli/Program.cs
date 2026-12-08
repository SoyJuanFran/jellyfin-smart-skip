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
            "debug-credits" => await RunDebugCreditsAsync(args[1..]),
            _ => PrintUsage(),
        };
    }

    private static async Task<int> RunAnalyzeAsync(string[] args)
    {
        string? reference = null;
        string? series = null;
        string? output = null;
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
        }

        if (reference is null || output is null)
        {
            PrintUsage();
            return 1;
        }

        using var ffmpeg = new CliFfmpegService();
        return await AnalyzeCommand.RunAsync(reference, series, output, ffmpeg, CancellationToken.None).ConfigureAwait(false);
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
        Console.WriteLine("SmartSkip.Cli analyze --reference <json> [--series name] --out <json>");
        Console.WriteLine("SmartSkip.Cli score --reference <json> --results <json>");
        Console.WriteLine("SmartSkip.Cli debug-credits <path> <runtime>");
        return 1;
    }
}