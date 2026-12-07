// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Globalization;
using Jellyfin.Plugin.SmartSkip.Configuration;
using Jellyfin.Plugin.SmartSkip.Models;
using Jellyfin.Plugin.SmartSkip.Services;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartSkip.FFmpeg;

public sealed class FfmpegChromaprintService
{
    private readonly IMediaEncoder _mediaEncoder;
    private readonly FfmpegConcurrencyGate _gate;
    private readonly ILogger<FfmpegChromaprintService> _logger;

    public FfmpegChromaprintService(
        IMediaEncoder mediaEncoder,
        FfmpegConcurrencyGate gate,
        ILogger<FfmpegChromaprintService> logger)
    {
        _mediaEncoder = mediaEncoder;
        _gate = gate;
        _logger = logger;
    }

    public async Task<uint[]> FingerprintAsync(string mediaPath, double startSeconds, double durationSeconds, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        _gate.EnsureLimit(config.ClampedMaxParallelism);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ffmpeg = _mediaEncoder.EncoderPath;
            var args = FormattableString.Invariant(
                $"-hide_banner -nostdin -threads 2 -loglevel error -ss {startSeconds.ToString(CultureInfo.InvariantCulture)} -i \"{mediaPath}\" -t {durationSeconds.ToString(CultureInfo.InvariantCulture)} -ac 2 -f chromaprint -fp_format raw -");
            return await RunChromaprintAsync(ffmpeg, args, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<BlackFrame>> DetectBlackFramesAsync(
        string mediaPath,
        double rangeStartSeconds,
        double rangeEndSeconds,
        int minimumBlackPercentage,
        int blackFrameThreshold,
        CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        _gate.EnsureLimit(config.ClampedMaxParallelism);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var duration = rangeEndSeconds - rangeStartSeconds;
            if (duration <= 0)
            {
                return [];
            }

            var ffmpeg = _mediaEncoder.EncoderPath;
            var vf = FormattableString.Invariant(
                $"scale=320:-2,fps=2,blackframe=amount=50:threshold={blackFrameThreshold}");
            var args = FormattableString.Invariant(
                $"-hide_banner -nostdin -threads 2 -loglevel info -ss {rangeStartSeconds.ToString(CultureInfo.InvariantCulture)} -i \"{mediaPath}\" -t {duration.ToString(CultureInfo.InvariantCulture)} -an -dn -sn -vf {vf} -f null -");
            var output = await RunCaptureStderrAsync(ffmpeg, args, TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
            var parsed = FfmpegOutputParser.ParseBlackFrames(output);
            return [.. parsed.Where(frame => frame.Percentage >= minimumBlackPercentage)];
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<uint[]> RunChromaprintAsync(string ffmpeg, string arguments, CancellationToken cancellationToken)
    {
        var bytes = await RunCaptureStdoutWithStderrDrainAsync(ffmpeg, arguments, TimeSpan.FromMinutes(15), cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0 || bytes.Length % 4 != 0)
        {
            throw new InvalidOperationException("chromaprint output was malformed");
        }

        var result = new uint[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    private async Task<byte[]> RunCaptureStdoutWithStderrDrainAsync(
        string ffmpeg,
        string arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var process = CreateProcess(ffmpeg, arguments, redirectStdout: true);
        using var stdout = new MemoryStream();
        var readStdout = process.StandardOutput.BaseStream.CopyToAsync(stdout, cancellationToken);
        var readStderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await WaitProcessAsync(process, Task.WhenAll(readStdout, readStderr), timeout, cancellationToken).ConfigureAwait(false);
        return stdout.ToArray();
    }

    private async Task<string> RunCaptureStderrAsync(string ffmpeg, string arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = CreateProcess(ffmpeg, arguments, redirectStdout: false);
        var readStderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await WaitProcessAsync(process, readStderr, timeout, cancellationToken).ConfigureAwait(false);
        return await readStderr.ConfigureAwait(false);
    }

    private static Process CreateProcess(string ffmpeg, string arguments, bool redirectStdout)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpeg,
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
            // Ignore on platforms that disallow priority changes.
        }

        return process;
    }

    private async Task WaitProcessAsync(Process process, Task ioTask, TimeSpan timeout, CancellationToken cancellationToken)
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
                // Best effort.
            }

            throw;
        }

        if (process.ExitCode != 0)
        {
            _logger.LogWarning("ffmpeg exited with code {Code}", process.ExitCode);
        }
    }
}