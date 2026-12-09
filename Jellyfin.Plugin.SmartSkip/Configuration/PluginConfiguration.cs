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
        ShowSkipButton = true;
        AutoSkipIntro = false;
        AutoSkipCredits = false;
        DetectIntros = true;
        DetectCredits = true;
        UseChapterMarkers = true;
        DetectCreditsInMovies = false;
        AnalyzeNewContent = true;
        PublishMediaSegments = true;
        MaxParallelism = 1;
        SelectedLibraries = [];
        DisableScriptInjectionMiddleware = false;
        EnforceSeasonIntroConsensus = true;
    }

    public string SkipKey { get; set; }
    public bool SkipIntroWithKey { get; set; }
    public bool SkipCreditsWithKey { get; set; }
    public bool ShowSkipButton { get; set; }
    public bool AutoSkipIntro { get; set; }
    public bool AutoSkipCredits { get; set; }
    public bool DetectIntros { get; set; }
    public bool DetectCredits { get; set; }
    public bool UseChapterMarkers { get; set; }
    public bool DetectCreditsInMovies { get; set; }

    public string ChapterAnalyzerIntroductionPattern { get; set; } =
        @"(^[\s0-9.\u266A-]*|/\s*)((Intro|Introduction)(\s+Start)?:?$|(OP[0-9]*|Opening|Abertura|\u30AA\u30FC\u30D7\u30CB\u30F3\u30B0|(Main\s+)?Titles?)(\s+(Theme|Song|Music|Credits|Titles?|Sequences?|Start))?(?![\s:]+End)\s*($|[-\u2013\u2014/:(]))";

    public string ChapterAnalyzerEndCreditsPattern { get; set; } =
        @"(^[0-9.\s\u266A]*|[+,;:]\s*)((The\s+)?Credits?|(Mixed\s+)?(ED[0-9]*(v[0-9]+)?|Ending)|Outro|Closing|Cast\s+List|Abspann|Encerramento|\u30A8\u30F3\u30C7\u30A3\u30F3\u30B0)(\s+(Theme|Song|Music|Start))?(?![\s:]+End)\s*($|:|[-\u2013\u2014]\s)|(^|[^a-z])(End|Ending|Closing|Early|Final)\s+(Credits?|Titles?)(?![a-z])(?![\s:]+End)";

    public string ChapterAnalyzerPreviewPattern { get; set; } =
        @"(^|\s)(Preview|PV|Avance|Aperçu|Sneak\s?Peek|Coming\s?(Up|Soon)|Next\s+(time|on|episode)|Extra|Teaser|Trailer)(?![\s:]+End)(\s|:|$)";

    public string ChapterAnalyzerRecapPattern { get; set; } =
        @"(^|[-\u2013\u2014|:.()\[\]])\s*(Recap(?![a-z])(?![\s:]+End)|(Last(\s+(time|week|episode|season))?|Catch[ -]?up),?\s+on(?![a-z])|(Summary|Previously|Previous\s+episode|Earlier|Last\s+(time|week|episode|season)|Catch[ -]?up|(The\s+)?(Story|Road)\s+so\s+far)(?![\s:]+End)\s*($|[-\u2013\u2014|:.()\[\]\u2026]))|(^|\s)Previously,?\s+(on|in)(?![a-z])";
    public bool AnalyzeNewContent { get; set; }
    public bool PublishMediaSegments { get; set; }
    public int MaxParallelism { get; set; }
    public string[] SelectedLibraries { get; set; }
    public bool DisableScriptInjectionMiddleware { get; set; }

    /// <summary>
    /// When enabled, trim/reject per-episode intros that disagree with the season median intro window.
    /// </summary>
    public bool EnforceSeasonIntroConsensus { get; set; }

    public int ClampedMaxParallelism => Math.Clamp(MaxParallelism, 1, 4);
}