namespace PodcastSynthesis.Timeline;

public sealed record CueTimeline(IReadOnlyList<CueTiming> Cues, long TotalSamples);
