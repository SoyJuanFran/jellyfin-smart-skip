// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SmartSkip.Configuration;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public PluginConfiguration()
    {
        SkipKey = "S";
        SkipIntroWithKey = true;
        SkipCreditsWithKey = true;
        AutoSkipIntro = false;
        AutoSkipCredits = false;
        DetectIntros = true;
        DetectCredits = true;
        DetectCreditsInMovies = false;
        AnalyzeNewContent = true;
        PublishMediaSegments = true;
        MaxParallelism = 1;
        SelectedLibraries = [];
        DisableScriptInjectionMiddleware = false;
    }

    public string SkipKey { get; set; }
    public bool SkipIntroWithKey { get; set; }
    public bool SkipCreditsWithKey { get; set; }
    public bool AutoSkipIntro { get; set; }
    public bool AutoSkipCredits { get; set; }
    public bool DetectIntros { get; set; }
    public bool DetectCredits { get; set; }
    public bool DetectCreditsInMovies { get; set; }
    public bool AnalyzeNewContent { get; set; }
    public bool PublishMediaSegments { get; set; }
    public int MaxParallelism { get; set; }
    public string[] SelectedLibraries { get; set; }
    public bool DisableScriptInjectionMiddleware { get; set; }

    public int ClampedMaxParallelism => Math.Clamp(MaxParallelism, 1, 4);
}