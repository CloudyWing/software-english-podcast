namespace PodcastSynthesis.Estimation;

public sealed record EpisodeEstimate(string Episode, int Cues, long Chars, int UniqueKeys, int HitKeys, int CallCues, long CallChars);
