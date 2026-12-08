// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.SmartSkip.FFmpeg;
using Jellyfin.Plugin.SmartSkip.Models;

namespace SmartSkip.Cli;

public sealed class CliFfmpegService : IChromaprintFfmpeg, IDisposable
{
    private const string DefaultFfmpegPath = @"D:\Jellyfin\Server\ffmpeg.exe";
    private const string DefaultCacheRoot = @"D:\Apps\_ref\smartskip-cli-cache";
    private const double FfmpegRealtimeFactor = 2.0;
    private const double MinCallTimeoutSeconds = 90.0;
    private const double MaxCallTimeoutSeconds = 360.0;
    private const double StallWatchdogSeconds = 120.0;
    private const double IoDrainAfterKillSeconds = 15.0;

    private readonly string _ffmpegPath;
    private readonly string _cacheRoot;
    private readonly CliFingerprintStore? _fingerprintStore;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public CliFfmpegService(string? ffmpegPath = null, string? cacheRoot = null, CliFingerprintStore? fingerprintStore = null)
    {
        _ffmpegPath = ffmpegPath ?? DefaultFfmpegPath;
        _cacheRoot = cacheRoot ?? DefaultCacheRoot;
        _fingerprintStore = fingerprintStore;
        Directory.CreateDirectory(_cacheRoot);
    }

    public static TimeSpan ComputeCallTimeout(double mediaDurationSeconds)
    {
        var seconds = 1.5 * Math.Max(0, mediaDurationSeconds) / FfmpegRealtimeFactor;
        seconds = Math.Max(MinCallTimeoutSeconds, seconds);
        seconds = Math.Min(MaxCallTimeoutSeconds, seconds);
        return TimeSpan.FromSeconds(seconds);
    }

    public async Task<uint[]> FingerprintEpisodeAsync(
        Guid itemId,
        string region,
        string mediaPath,
        double startSeconds,
        double durationSeconds,
        CancellationToken cancellationToken)
    {
        if (_fingerprintStore?.TryLoad(itemId, region) is uint[] cached)
        {
            return cached;
        }

        var points = await FingerprintAsync(mediaPath, startSeconds, durationSeconds, cancellationToken).ConfigureAwait(false);
        _fingerprintStore?.Save(itemId, region, points);
        return points;
    }

    public async Task<uint[]> FingerprintAsync(string mediaPath, double startSeconds, double durationSeconds, CancellationToken cancellationToken)
    {
        var key = CacheKey("chromaprint", mediaPath, startSeconds, durationSeconds);
        var cacheFile = Path.Combine(_cacheRoot, key + ".fp");
        if (File.Exists(cacheFile))
        {
            return LoadFingerprint(cacheFile);
        }

        var args = FormattableString.Invariant(
            $"-hide_banner -nostdin -threads 2 -loglevel error -ss {startSeconds.ToString(CultureInfo.InvariantCulture)} -i \"{mediaPath}\" -t {durationSeconds.ToString(CultureInfo.InvariantCulture)} -vn -sn -dn -ac 2 -f chromaprint -fp_format raw -");
        var bytes = await RunWithStdoutAsync(args, durationSeconds, cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0 || bytes.Length % 4 != 0)
        {
            throw new InvalidOperationException($"chromaprint output malformed for {mediaPath}");
        }

        await File.WriteAllBytesAsync(cacheFile, bytes, cancellationToken).ConfigureAwait(false);
        return LoadFingerprint(cacheFile);
    }

    public async Task<IReadOnlyList<BlackFrame>> DetectBlackFramesAsync(
        string mediaPath,
        double rangeStartSeconds,
        double rangeEndSeconds,
        int minimumBlackPercentage,
        int blackFrameThreshold,
        int blackframeAmount,
        CancellationToken cancellationToken)
    {
        var duration = rangeEndSeconds - rangeStartSeconds;
        if (duration <= 0)
        {
            return [];
        }

        var key = CacheKey("blackframe", mediaPath, rangeStartSeconds, rangeEndSeconds, minimumBlackPercentage, blackFrameThreshold, blackframeAmount);
        var cacheFile = Path.Combine(_cacheRoot, key + ".bf.txt");
        string stderr;
        if (File.Exists(cacheFile))
        {
            stderr = await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var vf = FormattableString.Invariant(
                $"scale=320:-2,fps=2,blackframe=amount={blackframeAmount}:threshold={blackFrameThreshold}");
            var args = FormattableString.Invariant(
                $"-hide_banner -nostdin -threads 2 -loglevel info -progress pipe:2 -ss {rangeStartSeconds.ToString(CultureInfo.InvariantCulture)} -i \"{mediaPath}\" -t {duration.ToString(CultureInfo.InvariantCulture)} -an -dn -sn -vf {vf} -f null -");
            stderr = await RunCaptureStderrAsync(args, duration, cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(cacheFile, stderr, cancellationToken).ConfigureAwait(false);
        }

        var parsed = FfmpegOutputParser.ParseBlackFrames(stderr);
        return minimumBlackPercentage <= 0
            ? parsed
            : [.. parsed.Where(frame => frame.Percentage >= minimumBlackPercentage)];
    }

    public void Dispose() => _gate.Dispose();

    private static uint[] LoadFingerprint(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var result = new uint[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    private static string CacheKey(string kind, string mediaPath, params double[] values)
    {
        var fileInfo = new FileInfo(mediaPath);
        var sb = new StringBuilder();
        sb.Append(kind);
        sb.Append('|').Append(mediaPath.ToLowerInvariant());
        sb.Append('|').Append(fileInfo.Exists ? fileInfo.Length : 0);
        sb.Append('|').Append(fileInfo.Exists ? fileInfo.LastWriteTimeUtc.Ticks : 0);
        foreach (var value in values)
        {
            sb.Append('|').Append(value.ToString(CultureInfo.InvariantCulture));
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private async Task<byte[]> RunWithStdoutAsync(string arguments, double mediaDurationSeconds, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var process = CreateProcess(arguments, redirectStdout: true);
            using var stdout = new MemoryStream();
            var activity = new IoActivityTracker();
            var stdoutTask = PumpStreamAsync(process.StandardOutput.BaseStream, stdout, activity, cancellationToken);
            var stderrTask = DrainStderrForLivenessAsync(process, activity, cancellationToken);
            await RunUntilExitWithWatchdogAsync(
                process,
                [stdoutTask, stderrTask],
                activity,
                ComputeCallTimeout(mediaDurationSeconds),
                TimeSpan.FromSeconds(StallWatchdogSeconds),
                cancellationToken).ConfigureAwait(false);
            return stdout.ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> RunCaptureStderrAsync(string arguments, double mediaDurationSeconds, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var process = CreateProcess(arguments, redirectStdout: false);
            var activity = new IoActivityTracker();
            var stderrBuffer = new StringBuilder();
            var stderrTask = ReadStderrToBuilderAsync(process, stderrBuffer, activity, cancellationToken);
            await RunUntilExitWithWatchdogAsync(
                process,
                [stderrTask],
                activity,
                ComputeCallTimeout(mediaDurationSeconds),
                TimeSpan.FromSeconds(StallWatchdogSeconds),
                cancellationToken).ConfigureAwait(false);
            return stderrBuffer.ToString();
        }
        finally
        {
            _gate.Release();
        }
    }

    private Process CreateProcess(string arguments, bool redirectStdout)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = redirectStdout,
            RedirectStandardError = true,
        };

        var process = new Process { StartInfo = startInfo };
        process.Start();
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch
        {
        }

        return process;
    }

    private static async Task RunUntilExitWithWatchdogAsync(
        Process process,
        IReadOnlyList<Task> ioTasks,
        IoActivityTracker activity,
        TimeSpan callTimeout,
        TimeSpan stallTimeout,
        CancellationToken cancellationToken)
    {
        activity.Touch();
        var started = Environment.TickCount64;
        try
        {
            while (!process.HasExited)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var elapsedMs = Environment.TickCount64 - started;
                if (elapsedMs > (long)callTimeout.TotalMilliseconds)
                {
                    throw new TimeoutException($"ffmpeg exceeded call timeout ({callTimeout.TotalSeconds:F0}s).");
                }

                if (activity.IdleFor(stallTimeout))
                {
                    throw new TimeoutException($"ffmpeg produced no output for {(int)stallTimeout.TotalSeconds}s (stall watchdog).");
                }

                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }

            await AwaitIoTasksWithDrainTimeoutAsync(ioTasks, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await KillProcessTreeSafeAsync(process).ConfigureAwait(false);
            await AwaitIoTasksWithDrainTimeoutAsync(ioTasks, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception)
        {
            await KillProcessTreeSafeAsync(process).ConfigureAwait(false);
            await AwaitIoTasksWithDrainTimeoutAsync(ioTasks, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task PumpStreamAsync(
        Stream input,
        Stream output,
        IoActivityTracker activity,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        try
        {
            while (true)
            {
                var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                activity.Touch();
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task DrainStderrForLivenessAsync(
        Process process,
        IoActivityTracker activity,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!process.HasExited || !process.StandardError.EndOfStream)
            {
                var line = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    if (process.HasExited)
                    {
                        break;
                    }

                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                activity.Touch();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task ReadStderrToBuilderAsync(
        Process process,
        StringBuilder destination,
        IoActivityTracker activity,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!process.HasExited || !process.StandardError.EndOfStream)
            {
                var line = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    if (process.HasExited)
                    {
                        break;
                    }

                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                activity.Touch();
                destination.AppendLine(line);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task AwaitIoTasksWithDrainTimeoutAsync(IReadOnlyList<Task> ioTasks, CancellationToken cancellationToken)
    {
        var all = Task.WhenAll(ioTasks);
        var timeout = Task.Delay(TimeSpan.FromSeconds(IoDrainAfterKillSeconds), cancellationToken);
        await Task.WhenAny(all, timeout).ConfigureAwait(false);
    }

    private static async Task KillProcessTreeSafeAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }

        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private sealed class IoActivityTracker
    {
        private long _lastTick = Environment.TickCount64;

        public void Touch() => Interlocked.Exchange(ref _lastTick, Environment.TickCount64);

        public bool IdleFor(TimeSpan stall)
        {
            var idleMs = Environment.TickCount64 - Interlocked.Read(ref _lastTick);
            return idleMs > (long)stall.TotalMilliseconds;
        }
    }
}