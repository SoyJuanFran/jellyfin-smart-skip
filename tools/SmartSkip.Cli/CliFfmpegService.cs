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
        var bytes = await RunWithStdoutAsync(args, TimeSpan.FromMinutes(15), cancellationToken).ConfigureAwait(false);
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
                $"-hide_banner -nostdin -threads 2 -loglevel info -ss {rangeStartSeconds.ToString(CultureInfo.InvariantCulture)} -i \"{mediaPath}\" -t {duration.ToString(CultureInfo.InvariantCulture)} -an -dn -sn -vf {vf} -f null -");
            stderr = await RunCaptureStderrAsync(args, TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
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

    private async Task<byte[]> RunWithStdoutAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var process = CreateProcess(arguments, redirectStdout: true);
            using var stdout = new MemoryStream();
            var readStdout = process.StandardOutput.BaseStream.CopyToAsync(stdout, cancellationToken);
            var readStderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await WaitProcessAsync(process, Task.WhenAll(readStdout, readStderr), timeout, cancellationToken).ConfigureAwait(false);
            return stdout.ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> RunCaptureStderrAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var process = CreateProcess(arguments, redirectStdout: false);
            var readStderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await WaitProcessAsync(process, readStderr, timeout, cancellationToken).ConfigureAwait(false);
            return await readStderr.ConfigureAwait(false);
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

    private static async Task WaitProcessAsync(Process process, Task ioTask, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            await ioTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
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

            throw;
        }
    }
}