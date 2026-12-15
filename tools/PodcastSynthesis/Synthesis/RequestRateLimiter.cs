using PodcastSynthesis.Pipeline;

namespace PodcastSynthesis.Synthesis;

public sealed class RequestRateLimiter {
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(SynthesisThresholds.RateWindowSeconds);
    public static readonly TimeSpan RateLimitMargin = TimeSpan.FromSeconds(SynthesisThresholds.RateLimitMarginSeconds);

    private readonly IThrottleClock clock;
    private readonly bool smoothSpacing;
    private readonly TimeSpan spacing;
    private readonly Lock gate = new();
    private readonly Queue<DateTimeOffset> sent = new();
    private DateTimeOffset? lastSent;
    private DateTimeOffset blockedUntil = DateTimeOffset.MinValue;

    public RequestRateLimiter(int? maxRequests, IThrottleClock clock, bool smoothSpacing = true) {
        if (maxRequests is <= 0) {
            throw new ArgumentOutOfRangeException(nameof(maxRequests), maxRequests, "The request limit must be positive.");
        }
        MaxRequests = maxRequests;
        this.clock = clock;
        this.smoothSpacing = smoothSpacing;
        // 無條件進位，使任一視窗內的請求數不會因四捨五入超出上限
        spacing = maxRequests is int max ? TimeSpan.FromTicks((Window.Ticks + max - 1) / max) : TimeSpan.Zero;
    }

    public int? MaxRequests { get; }

    public async Task WaitAsync(CancellationToken cancellationToken) {
        while (true) {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan delay;
            lock (gate) {
                DateTimeOffset now = clock.UtcNow;
                DateTimeOffset ready = blockedUntil;
                if (MaxRequests is int max) {
                    // 視窗為半開區間，剛好滿 Window 的請求已不計入
                    while (sent.Count > 0 && sent.Peek() <= now - Window) {
                        sent.Dequeue();
                    }
                    if (sent.Count >= max) {
                        ready = Later(ready, sent.Peek() + Window);
                    }
                    if (smoothSpacing && lastSent is DateTimeOffset previous) {
                        ready = Later(ready, previous + spacing);
                    }
                }
                if (ready <= now) {
                    if (MaxRequests is not null) {
                        sent.Enqueue(now);
                        lastSent = now;
                    }
                    return;
                }
                delay = ready - now;
            }
            await clock.DelayAsync(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    public TimeSpan RegisterRateLimited() {
        lock (gate) {
            DateTimeOffset now = clock.UtcNow;
            DateTimeOffset until = now + Window + RateLimitMargin;
            blockedUntil = Later(blockedUntil, until);
            return blockedUntil - now;
        }
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) {
        return clock.DelayAsync(delay, cancellationToken);
    }

    private static DateTimeOffset Later(DateTimeOffset first, DateTimeOffset second) {
        return first >= second ? first : second;
    }
}
