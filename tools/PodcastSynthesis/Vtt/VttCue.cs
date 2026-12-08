namespace PodcastSynthesis.Vtt;

public sealed record VttCue(long StartSample, long EndSample, string Text);
