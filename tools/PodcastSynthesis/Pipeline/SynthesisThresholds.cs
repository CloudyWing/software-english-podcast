namespace PodcastSynthesis.Pipeline;

public static class SynthesisThresholds {
    public const int SampleRate = 24000;
    public const int BytesPerSample = 2;
    public const int Mp3FrameSamples = 576;
    public const int TimelineToleranceMs = 1;
    public const int DurationToleranceMs = 20;
    public const int SilenceWarnMs = 500;
    public const int SilenceFailMs = 800;
    public const int OnsetToleranceSamples = 2400;
    public const int MaxCueUnits = 84;
    public const int MaxParallelism = 4;
    public const int RetryCount = 3;
    public const int RateWindowSeconds = 60;
    public const int RateLimitMarginSeconds = 1;
    public const int RateLimitRetryCount = 5;
}
