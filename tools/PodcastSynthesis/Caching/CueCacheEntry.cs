namespace PodcastSynthesis.Caching;

public sealed record CueCacheEntry(string Key, long StartSample, long SampleCount);
