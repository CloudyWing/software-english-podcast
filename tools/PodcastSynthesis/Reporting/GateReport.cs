using PodcastSynthesis.Pipeline;

namespace PodcastSynthesis.Reporting;

public sealed record GateReport(GateStatus Status, double? Measured, double Threshold, int? WorstCueIndex) {
    public static GateReport From(GateResult result) {
        return new GateReport(result.Status, result.Measured, result.Threshold, result.WorstCueIndex);
    }
}
