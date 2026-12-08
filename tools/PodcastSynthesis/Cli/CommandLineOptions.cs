namespace PodcastSynthesis.Cli;

public sealed record CommandLineOptions(
    string Command,
    string Input = "",
    string Output = "",
    string? Vtt = null,
    string? Report = null,
    string? CacheDir = null,
    string? InputDir = null,
    string? InputList = null,
    long? Budget = null,
    int? MaxRequestsPerMinute = null
);
