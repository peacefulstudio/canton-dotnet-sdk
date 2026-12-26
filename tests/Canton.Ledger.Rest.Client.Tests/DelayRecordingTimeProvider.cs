// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace Canton.Ledger.Rest.Client.Tests;

internal sealed class DelayRecordingTimeProvider(bool elapseDelays = true) : FakeTimeProvider
{
    private readonly List<TimeSpan> _requestedDelays = [];
    private readonly TaskCompletionSource _firstDelayRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<TimeSpan> RequestedDelays
    {
        get
        {
            lock (_requestedDelays)
            {
                return [.. _requestedDelays];
            }
        }
    }

    public Task FirstDelayRequested => _firstDelayRequested.Task;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        lock (_requestedDelays)
        {
            _requestedDelays.Add(dueTime);
        }

        _firstDelayRequested.TrySetResult();
        if (elapseDelays)
        {
            Advance(dueTime);
        }

        return timer;
    }
}
