namespace PodcastSynthesis.Synthesis;

public interface IThrottleClock {
    DateTimeOffset UtcNow { get; }

    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}
