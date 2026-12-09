// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Reflection;
using System.Text;
using Jellyfin.Plugin.SmartSkip.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.SmartSkip;

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string PluginGuid = "94369ba4-d89e-4b19-b90d-6e06a79775ac";

    static Plugin()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public override string Name => "Smart Skip";

    public override Guid Id => Guid.Parse(PluginGuid);

    public static Plugin? Instance { get; private set; }

    public override string Description =>
        "Detects intros and credits, publishes media segments, and provides a configurable skip key in the web UI.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                DisplayName = Name,
                EmbeddedResourcePath = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}.Web.configPage.html",
                    GetType().Namespace),
            },
        ];
    }

    internal string BuildScriptTag()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "12.4.0.4";
        var stamp = Uri.EscapeDataString(GetClientConfigStamp());
        return $"<script plugin=\"{Name}\" version=\"{version}\" src=\"../SmartSkip/client.js?v={version}-{stamp}\" defer></script>";
    }

    internal string GetClientConfigStamp()
    {
        var cfg = Configuration;
        return FormattableString.Invariant(
            $"{cfg.SkipKey}|{cfg.SkipIntroWithKey}|{cfg.SkipCreditsWithKey}|{cfg.ShowSkipButton}|{cfg.AutoSkipIntro}|{cfg.AutoSkipCredits}");
    }

    internal static string? ReadEmbeddedWebResource(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = $"{asm.GetName().Name}.Web.{fileName}";
        using var stream = asm.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}