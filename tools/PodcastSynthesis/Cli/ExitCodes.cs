namespace PodcastSynthesis.Cli;

public static class ExitCodes {
    public const int Success = 0;
    public const int UnexpectedError = 1;
    public const int InvalidInput = 2;
    public const int ValidationFailed = 3;
    public const int SynthesisFailed = 4;
    public const int FfmpegFailed = 5;
    public const int BudgetExceeded = 6;
}
