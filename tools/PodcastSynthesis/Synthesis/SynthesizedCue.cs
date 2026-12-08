namespace PodcastSynthesis.Synthesis;

public sealed record SynthesizedCue(ReadOnlyMemory<byte> Pcm, TimeSpan ReportedDuration);
