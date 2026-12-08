using PodcastSynthesis.Reporting;

namespace PodcastSynthesis.Pipeline;

public sealed record GateEvaluation(
    IReadOnlyList<GateResult> Gates,
    IReadOnlyList<CueReport> Cues,
    long DecodedSamples,
    long DecodedSampleDiff
) {
    public IReadOnlyList<string> FailedGates
        => Gates.Where(gate => gate.Status == GateStatus.Fail).Select(gate => gate.GateId).ToArray();
}
