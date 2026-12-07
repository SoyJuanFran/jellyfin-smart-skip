// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

using Jellyfin.Plugin.SmartSkip.Services;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.SmartSkip.Tasks;

public sealed class DetectIntrosCreditsTask : IScheduledTask
{
    private readonly AnalysisCoordinator _coordinator;

    public DetectIntrosCreditsTask(AnalysisCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    public string Name => "Detect intros and credits";

    public string Key => "SmartSkipDetectIntrosCredits";

    public string Description => "Analyzes TV seasons for shared intros and credit roll start using audio fingerprints.";

    public string Category => "Smart Skip";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _coordinator.RunFullLibraryScanAsync(progress, cancellationToken);

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = new TimeSpan(3, 0, 0).Ticks,
        };
    }
}