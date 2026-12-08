using PodcastSynthesis.Cues;

namespace PodcastSynthesis.Synthesis;

public sealed record CueAudio(Cue Cue, ReadOnlyMemory<byte> Pcm, TimeSpan? ReportedDuration, bool FromCache, string Key);
