// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Analysis;
using Jellyfin.Plugin.SmartSkip.FFmpeg;
using Jellyfin.Plugin.SmartSkip.Providers;
using Jellyfin.Plugin.SmartSkip.Services;
using Jellyfin.Plugin.SmartSkip.Storage;
using Jellyfin.Plugin.SmartSkip.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.SmartSkip;

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost applicationHost)
    {
        services.AddSingleton<SmartSkipPaths>();
        services.AddSingleton<SegmentJsonStore>();
        services.AddSingleton<AnalysisQueueStore>();
        services.AddSingleton<FingerprintCache>();
        services.AddSingleton<FfmpegConcurrencyGate>();
        services.AddSingleton<FfmpegChromaprintService>();
        services.AddSingleton<IChromaprintFfmpeg>(sp => sp.GetRequiredService<FfmpegChromaprintService>());
        services.AddSingleton<BlackFrameCreditsAnalyzer>();
        services.AddSingleton<ChapterSegmentAnalyzer>();
        services.AddSingleton<SeasonDetectionEngine>();
        services.AddSingleton<SegmentPublishService>();
        services.AddSingleton<SeasonAnalysisService>();
        services.AddSingleton<AnalysisCoordinator>();
        services.AddSingleton<AnalysisQueueService>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<AnalysisQueueService>());
        services.AddSingleton<LibraryWatcherService>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<LibraryWatcherService>());
        services.AddSingleton<IMediaSegmentProvider, SmartSkipSegmentProvider>();
        services.AddSingleton<IScheduledTask, DetectIntrosCreditsTask>();
        services.AddSingleton<IStartupFilter, ClientScriptInjectionStartupFilter>();
    }
}