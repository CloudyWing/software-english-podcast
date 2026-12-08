namespace PodcastSynthesis.Caching;

public sealed record CueCacheSaveResult(int EntriesWritten, string? Warning);
