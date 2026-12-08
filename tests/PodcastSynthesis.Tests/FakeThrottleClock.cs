using System.Collections.Concurrent;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class FakeThrottleClock : IThrottleClock {
    [ThreadStatic]
    private static long lastReadTicks;

    private readonly ConcurrentQueue<TimeSpan> delays = new();
    private readonly bool holdDelays;
    private readonly List<(long Target, TaskCompletionSource Release)> held = [];
    private long ticks;

    /// <summary>
    /// 初始化假時鐘。<paramref name="holdDelays"/> 為 <see langword="true" /> 時，<see cref="DelayAsync" /> 不會自行完成，
    /// 直到呼叫 <see cref="ReleaseDelays" />，用於觀察等待期間其他工作者的行為。
    /// </summary>
    public FakeThrottleClock(DateTimeOffset? start = null, bool holdDelays = false) {
        ticks = (start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).UtcTicks;
        this.holdDelays = holdDelays;
    }

    public DateTimeOffset UtcNow {
        get {
            long current = Interlocked.Read(ref ticks);
            lastReadTicks = current;
            return new DateTimeOffset(current, TimeSpan.Zero);
        }
        set => Interlocked.Exchange(ref ticks, value.UtcTicks);
    }

    /// <summary>
    /// 取得目前執行緒最後一次讀取 <see cref="UtcNow" /> 的值。限流器放行的當下就是最後一次讀取，
    /// 因此放行後立刻讀這個值，才不會混入其他執行緒在放行之後推進的虛擬時間。
    /// </summary>
    public DateTimeOffset LastReadOnThisThread => new(lastReadTicks, TimeSpan.Zero);

    public IReadOnlyCollection<TimeSpan> Delays => delays;

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) {
        delays.Enqueue(delay);
        long target = Interlocked.Read(ref ticks) + delay.Ticks;
        if (holdDelays) {
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (held) {
                held.Add((target, release));
            }
            return release.Task;
        }
        AdvanceTo(target);
        return Task.CompletedTask;
    }

    public void ReleaseDelays() {
        List<(long Target, TaskCompletionSource Release)> pending;
        lock (held) {
            pending = [.. held];
            held.Clear();
        }
        foreach ((long target, _) in pending) {
            AdvanceTo(target);
        }
        foreach ((_, TaskCompletionSource release) in pending) {
            release.TrySetResult();
        }
    }

    private void AdvanceTo(long target) {
        // 並行的睡眠者共用同一條虛擬時間軸：推進到「讀取當下加上延遲」，而不是各自累加
        long current = Interlocked.Read(ref ticks);
        while (current < target) {
            long observed = Interlocked.CompareExchange(ref ticks, target, current);
            if (observed == current) {
                break;
            }
            current = observed;
        }
    }
}
