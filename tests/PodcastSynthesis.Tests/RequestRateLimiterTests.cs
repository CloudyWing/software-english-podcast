using NUnit.Framework;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class RequestRateLimiterTests {
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

    [Test]
    public async Task WaitAsync_SlidingWindow_NeverExceedsLimitAsync() {
        FakeThrottleClock clock = new();
        RequestRateLimiter limiter = new(18, clock);
        List<DateTimeOffset> grants = [];

        for (int i = 0; i < 200; i++) {
            await limiter.WaitAsync(CancellationToken.None);
            grants.Add(clock.LastReadOnThisThread);
        }

        TimeSpan spacing = TimeSpan.FromTicks((Window.Ticks + 17) / 18);
        using (Assert.EnterMultipleScope()) {
            Assert.That(MaxInAnyWindow(grants), Is.LessThanOrEqualTo(18));
            Assert.That(grants[^1] - grants[0], Is.GreaterThanOrEqualTo(199 * spacing));
        }
    }

    [Test]
    public async Task WaitAsync_FourConcurrentCallers_NeverExceedsLimitAsync() {
        FakeThrottleClock clock = new();
        RequestRateLimiter limiter = new(18, clock);
        List<DateTimeOffset> grants = [];

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () => {
            for (int i = 0; i < 50; i++) {
                await limiter.WaitAsync(CancellationToken.None);
                lock (grants) {
                    grants.Add(clock.LastReadOnThisThread);
                }
            }
        })));

        using (Assert.EnterMultipleScope()) {
            Assert.That(grants, Has.Count.EqualTo(200));
            Assert.That(MaxInAnyWindow(grants), Is.LessThanOrEqualTo(18));
        }
    }

    [Test]
    public async Task WaitAsync_WindowFull_WaitsUntilOldestExpiresAsync() {
        FakeThrottleClock clock = new();
        RequestRateLimiter limiter = new(18, clock, smoothSpacing: false);

        for (int i = 0; i < 18; i++) {
            await limiter.WaitAsync(CancellationToken.None);
        }
        Assert.That(clock.Delays, Is.Empty);

        await limiter.WaitAsync(CancellationToken.None);
        TimeSpan[] afterNineteenth = clock.Delays.ToArray();
        await limiter.WaitAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(afterNineteenth, Is.EqualTo(new[] { Window }));
            Assert.That(clock.Delays, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task WaitAsync_OldestRequestHalfWindowAgo_WaitsRemainingHalfAsync() {
        FakeThrottleClock clock = new();
        DateTimeOffset start = clock.UtcNow;
        RequestRateLimiter limiter = new(18, clock, smoothSpacing: false);
        await limiter.WaitAsync(CancellationToken.None);
        clock.UtcNow = start + TimeSpan.FromSeconds(30);
        for (int i = 0; i < 17; i++) {
            await limiter.WaitAsync(CancellationToken.None);
        }
        Assert.That(clock.Delays, Is.Empty);

        await limiter.WaitAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(clock.Delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(30) }));
            Assert.That(clock.UtcNow, Is.EqualTo(start + Window));
        }
    }

    [Test]
    public void RegisterRateLimited_BlocksOneWindowPlusMargin() {
        FakeThrottleClock clock = new();
        RequestRateLimiter limiter = new(18, clock);

        TimeSpan first = limiter.RegisterRateLimited();
        clock.UtcNow += TimeSpan.FromSeconds(5);
        TimeSpan second = limiter.RegisterRateLimited();

        using (Assert.EnterMultipleScope()) {
            Assert.That(first, Is.EqualTo(TimeSpan.FromSeconds(61)));
            Assert.That(second, Is.EqualTo(TimeSpan.FromSeconds(61)));
        }
    }

    [Test]
    public async Task WaitAsync_AfterTwoRateLimitedResponses_DelaysOneBlockNotTheSumAsync() {
        FakeThrottleClock clock = new();
        RequestRateLimiter limiter = new(18, clock);
        limiter.RegisterRateLimited();
        clock.UtcNow += TimeSpan.FromSeconds(5);
        limiter.RegisterRateLimited();

        await limiter.WaitAsync(CancellationToken.None);

        Assert.That(clock.Delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(61) }));
    }

    [Test]
    public async Task WaitAsync_NoLimit_NeverDelaysAsync() {
        FakeThrottleClock clock = new();
        RequestRateLimiter limiter = new(null, clock);

        for (int i = 0; i < 1000; i++) {
            await limiter.WaitAsync(CancellationToken.None);
        }
        Assert.That(clock.Delays, Is.Empty);
        limiter.RegisterRateLimited();
        await limiter.WaitAsync(CancellationToken.None);

        Assert.That(clock.Delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(61) }));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Constructor_NonPositiveLimit_ThrowsArgumentOutOfRangeException(int maxRequests) {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RequestRateLimiter(maxRequests, new FakeThrottleClock()));
    }

    [Test]
    public async Task WaitAsync_CancelledToken_ThrowsOperationCanceledExceptionAsync() {
        RequestRateLimiter limiter = new(18, new FakeThrottleClock());
        using CancellationTokenSource source = new();
        await source.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await limiter.WaitAsync(source.Token));
    }

    private static int MaxInAnyWindow(List<DateTimeOffset> grants) {
        DateTimeOffset[] sorted = grants.Order().ToArray();
        int max = 0;
        foreach (DateTimeOffset start in sorted) {
            int count = sorted.Count(item => item >= start && item < start + Window);
            max = Math.Max(max, count);
        }
        return max;
    }
}
