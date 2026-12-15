using PodcastSynthesis.Cues;

namespace PodcastSynthesis.Synthesis;

public sealed record CueRequest(Cue Cue, string Ssml, string Key, int Characters);
