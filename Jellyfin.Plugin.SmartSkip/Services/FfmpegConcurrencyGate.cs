// SPDX-FileCopyrightText: 2026 Smart Skip contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace Jellyfin.Plugin.SmartSkip.Services;

public sealed class FfmpegConcurrencyGate
{
    private SemaphoreSlim _semaphore = new(1, 4);

    private int _limit = 1;

    public void EnsureLimit(int maxParallel)
    {
        var limit = Math.Clamp(maxParallel, 1, 4);
        if (limit == _limit)
        {
            return;
        }

        _limit = limit;
        RefreshLimit(limit);
    }

    public void RefreshLimit(int maxParallel)
    {
        var limit = Math.Clamp(maxParallel, 1, 4);
        var old = _semaphore;
        _semaphore = new SemaphoreSlim(limit, 4);
        old.Dispose();
    }

    public Task WaitAsync(CancellationToken cancellationToken) => _semaphore.WaitAsync(cancellationToken);

    public void Release() => _semaphore.Release();
}