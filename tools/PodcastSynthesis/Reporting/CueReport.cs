namespace PodcastSynthesis.Reporting;

public sealed record CueReport(
    int Index,
    string? Key,
    bool FromCache,
    long StartSample,
    long EndSample,
    long StartMs,
    long EndMs,
    long LeadingSilenceSamples,
    long TrailingSilenceSamples,
    double? ReportedDurationMs,
    double PcmDurationMs,
    double? DurationDiffMs,
    long OnsetOriginalSamples,
    long OnsetDecodedSamples,
    long OnsetDiffSamples
);
