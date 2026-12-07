// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Globalization;
using Jellyfin.Plugin.SmartSkip.Configuration;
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
        _gate.EnsureLimit((Plugin.Instance?.Configuration ?? new PluginConfiguration()).ClampedMaxParallelism);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ffmpeg = _mediaEncoder.EncoderPath;
            var args = FormattableString.Invariant(
                $"-hide_banner -nostdin -threads 2 -ss {startSeconds:F3} -i \"{mediaPath}\" -t {durationSeconds:F3} -vn -sn -dn -ac 1 -f chromaprint -fp_format raw -");
            return await RunChromaprintAsync(ffmpeg, args, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<double?> FindCreditsStartByBlackFramesAsync(
        string mediaPath,
        double scanStartSeconds,
        double scanEndSeconds,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ffmpeg = _mediaEncoder.EncoderPath;
            var duration = scanEndSeconds - scanStartSeconds;
            if (duration <= 0)
            {
                return null;
            }

            var vf = "scale=320:-2,fps=2,blackframe=amount=98:threshold=32";
            var args = FormattableString.Invariant(
                $"-hide_banner -nostdin -threads 2 -ss {scanStartSeconds:F3} -i \"{mediaPath}\" -t {duration:F3} -an -vf {vf} -f null -");
            var output = await RunCaptureStderrAsync(ffmpeg, args, TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
            double? lastBlack = null;
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var idx = line.IndexOf("pblack:", StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    continue;
                }

                var rest = line[(idx + 7)..].Trim();
                if (!double.TryParse(rest.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var pblack))
                {
                    continue;
                }

                if (pblack < 90)
                {
                    continue;
                }

                var ptsIdx = line.IndexOf("pts_time:", StringComparison.OrdinalIgnoreCase);
                if (ptsIdx >= 0
                    && double.TryParse(line[(ptsIdx + 9)..].Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var pts))
                {
                    lastBlack = scanStartSeconds + pts;
                }
            }

            return lastBlack;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<uint[]> RunChromaprintAsync(string ffmpeg, string arguments, CancellationToken cancellationToken)
    {
        var bytes = await RunCaptureStdoutAsync(ffmpeg, arguments, TimeSpan.FromMinutes(15), cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0 || bytes.Length % 4 != 0)
        {
            throw new InvalidOperationException("chromaprint output was malformed");
        }

        var result = new uint[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    private async Task<byte[]> RunCaptureStdoutAsync(string ffmpeg, string arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = CreateProcess(ffmpeg, arguments, redirectStdout: true);
        using var stdout = new MemoryStream();
        var readStdout = process.StandardOutput.BaseStream.CopyToAsync(stdout, cancellationToken);
        await WaitProcessAsync(process, readStdout, timeout, cancellationToken).ConfigureAwait(false);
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