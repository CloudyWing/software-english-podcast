namespace PodcastSynthesis.Pipeline;

public sealed record GateResult(string GateId, GateStatus Status, double? Measured, double Threshold, int? WorstCueIndex);
