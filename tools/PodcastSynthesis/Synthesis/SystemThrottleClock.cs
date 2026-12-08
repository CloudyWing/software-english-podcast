namespace PodcastSynthesis.Synthesis;

public sealed class SystemThrottleClock : IThrottleClock {
    public DateTimeOffset UtcNow => TimeProvider.System.GetUtcNow();

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) {
        return Task.Delay(delay, cancellationToken);
    }
}
