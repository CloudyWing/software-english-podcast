namespace PodcastSynthesis.Synthesis;

public sealed record SynthesisOutcome(
    SynthesisStatus Status,
    ReadOnlyMemory<byte> Pcm,
    TimeSpan ReportedDuration,
    string? ErrorCode,
    bool IsTransient,
    bool IsRateLimited = false
);
