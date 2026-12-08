namespace PodcastSynthesis.Caching;

public sealed record CueCache(
    CueCacheLoadStatus Status,
    string? Reason,
    IReadOnlyDictionary<string, ReadOnlyMemory<byte>> Entries
) {
    public static CueCache Absent { get; } = new(CueCacheLoadStatus.Absent, null, new Dictionary<string, ReadOnlyMemory<byte>>());

    public static CueCache Invalid(string reason) {
        return new CueCache(CueCacheLoadStatus.Invalid, reason, new Dictionary<string, ReadOnlyMemory<byte>>());
    }

    public string StatusText => Status switch {
        CueCacheLoadStatus.Loaded => "loaded",
        CueCacheLoadStatus.Absent => "absent",
        _ => $"invalid:{Reason}"
    };
}
