namespace PodcastSynthesis.Synthesis;

public sealed record SynthesisRunResult(
    IReadOnlyDictionary<string, SynthesizedCue> Synthesized,
    CueFailure? Failure,
    int AzureRequests,
    int RateLimitedResponses = 0
);
