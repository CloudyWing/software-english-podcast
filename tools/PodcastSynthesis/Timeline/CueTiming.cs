using PodcastSynthesis.Cues;

namespace PodcastSynthesis.Timeline;

public sealed record CueTiming(Cue Cue, long StartSample, long EndSample);
