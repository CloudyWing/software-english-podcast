using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodcastSynthesis.Reporting;

public sealed record SynthesisReport(
    string Schema,
    string Episode,
    ReportStatus Status,
    int ExitCode,
    IReadOnlyList<string> FailedGates,
    IReadOnlyDictionary<string, GateReport> Gates,
    SynthesisReport.TotalsReport Totals,
    SynthesisReport.CharactersReport? Characters,
    SynthesisReport.CacheReport? Cache,
    SynthesisReport.FailureReport? Failure,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<CueReport> Cues,
    SynthesisReport.ThrottleReport? Throttle = null
) {
    public const string SchemaName = "synthesis-report.v1";

    private static readonly JsonSerializerOptions JsonOptions = new() {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ToJson() {
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public sealed record TotalsReport(int Cues, long TotalSamples, long DecodedSamples, long DecodedSampleDiff);

    public sealed record CharactersReport(long EstimatedAll, long EstimatedAzure, int AzureRequests, int CacheHits);

    public sealed record CacheReport(string Status, int EntriesLoaded, int EntriesWritten);

    public sealed record FailureReport(int? CueIndex, string ErrorCode);

    public sealed record ThrottleReport(int? MaxRequestsPerMinute, int RateLimitedResponses);
}
