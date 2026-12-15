using System.Text.Json;

namespace PodcastSynthesis.Caching;

public sealed record CueCacheIndex(
    string Schema,
    string Episode,
    int SampleRate,
    int Channels,
    int BitsPerSample,
    long TotalSamples,
    string PcmSha256,
    IReadOnlyList<CueCacheEntry> Entries
) {
    public const string SchemaName = "cue-cache.v1";

    private static readonly JsonSerializerOptions JsonOptions = new() {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string ToJson() {
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public static CueCacheIndex? Parse(string json) {
        return JsonSerializer.Deserialize<CueCacheIndex>(json, JsonOptions);
    }
}
