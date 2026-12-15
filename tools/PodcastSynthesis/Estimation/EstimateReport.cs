using System.Text.Json;

namespace PodcastSynthesis.Estimation;

public sealed record EstimateReport(
    string Schema,
    IReadOnlyList<EpisodeEstimate> Episodes,
    EstimateReport.TotalReport Total,
    long? Budget,
    string Result,
    int? RequestsPerMinute = null
) {
    public const string SchemaName = "synthesis-estimate.v1";
    public const string Within = "WITHIN";
    public const string Exceeded = "EXCEEDED";
    public const string NotSet = "NOT-SET";

    private static readonly JsonSerializerOptions JsonOptions = new() {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static EstimateReport Create(IReadOnlyList<EpisodeEstimate> episodes, long? budget, int? requestsPerMinute = null) {
        int callCues = episodes.Sum(item => item.CallCues);
        // 節流下限：不含 429 封鎖與行程開銷
        int? estimatedMinutes = requestsPerMinute is int limit ? (int)Math.Ceiling(callCues / (double)limit) : null;
        TotalReport total = new(
            episodes.Sum(item => item.Cues),
            episodes.Sum(item => item.Chars),
            episodes.Sum(item => item.UniqueKeys),
            episodes.Sum(item => item.HitKeys),
            callCues,
            episodes.Sum(item => item.CallChars),
            estimatedMinutes
        );
        string result = budget is null ? NotSet : total.CallChars > budget ? Exceeded : Within;
        return new EstimateReport(SchemaName, episodes, total, budget, result, requestsPerMinute);
    }

    public string ToJson() {
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public sealed record TotalReport(
        int Cues,
        long Chars,
        int UniqueKeys,
        int HitKeys,
        int CallCues,
        long CallChars,
        int? EstimatedMinutes = null
    );
}
