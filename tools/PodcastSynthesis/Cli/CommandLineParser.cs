using System.Globalization;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Cli;

public sealed class CommandLineParser {
    private const string Usage = "Usage: cues --input <xml> --output <json> | "
        + "estimate (--input-dir <dir> | --input-list <txt>) [--cache-dir <dir>] [--budget <chars>] "
        + "[--max-requests-per-minute <n>] [--output <json>] | "
        + "synthesize --input <xml> --mp3 <path> --vtt <path> [--report <path>] [--cache-dir <dir>] "
        + "[--max-requests-per-minute <n>] | "
        + "verify-cache --cache-dir <dir>";

    private static readonly Dictionary<string, string[]> AllowedOptions = new(StringComparer.Ordinal) {
        ["cues"] = ["--input", "--output"],
        ["estimate"] = ["--input-dir", "--input-list", "--cache-dir", "--budget", "--max-requests-per-minute", "--output"],
        ["synthesize"] = ["--input", "--mp3", "--vtt", "--report", "--cache-dir", "--max-requests-per-minute"],
        ["verify-cache"] = ["--cache-dir"]
    };

    private static readonly Dictionary<string, string[]> RequiredOptions = new(StringComparer.Ordinal) {
        ["cues"] = ["--input", "--output"],
        ["estimate"] = [],
        ["synthesize"] = ["--input", "--mp3", "--vtt"],
        ["verify-cache"] = ["--cache-dir"]
    };

    public CommandLineOptions Parse(string[] args) {
        if (args.Length == 0 || args.Length % 2 == 0 || !AllowedOptions.TryGetValue(args[0], out string[]? allowed)) {
            throw new ArgumentException(Usage);
        }
        Dictionary<string, string> options = new(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i += 2) {
            if (!allowed.Contains(args[i]) || string.IsNullOrWhiteSpace(args[i + 1]) || !options.TryAdd(args[i], args[i + 1])) {
                throw new ArgumentException("Invalid, empty or duplicate option.");
            }
        }
        if (RequiredOptions[args[0]].Any(name => !options.ContainsKey(name))) {
            throw new ArgumentException(Usage);
        }

        string? cacheDir = options.GetValueOrDefault("--cache-dir");
        return args[0] switch {
            "cues" => new CommandLineOptions("cues", options["--input"], options["--output"]),
            "estimate" => ParseEstimate(options, cacheDir),
            "verify-cache" => new CommandLineOptions("verify-cache", CacheDir: cacheDir),
            _ => ParseSynthesize(options, cacheDir)
        };
    }

    private static CommandLineOptions ParseSynthesize(Dictionary<string, string> options, string? cacheDir) {
        string input = options["--input"];
        if (cacheDir is not null && !EpisodeFileName.TryGetNumber(input, out _)) {
            throw new ArgumentException("Input file name must match 'Episode NN - ' when --cache-dir is used.");
        }
        return new CommandLineOptions(
            "synthesize",
            input,
            options["--mp3"],
            options["--vtt"],
            options.GetValueOrDefault("--report"),
            cacheDir,
            MaxRequestsPerMinute: ParseMaxRequestsPerMinute(options)
        );
    }

    private static int? ParseMaxRequestsPerMinute(Dictionary<string, string> options) {
        if (!options.TryGetValue("--max-requests-per-minute", out string? text)) {
            return null;
        }
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value <= 0) {
            throw new ArgumentException("--max-requests-per-minute must be a positive integer.");
        }
        return value;
    }

    private static CommandLineOptions ParseEstimate(Dictionary<string, string> options, string? cacheDir) {
        if (options.ContainsKey("--input-dir") == options.ContainsKey("--input-list")) {
            throw new ArgumentException("Specify exactly one of --input-dir or --input-list.");
        }
        long? budget = null;
        if (options.TryGetValue("--budget", out string? text)) {
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value)) {
                throw new ArgumentException("--budget must be a non-negative integer.");
            }
            budget = value;
        }
        return new CommandLineOptions(
            "estimate",
            Output: options.GetValueOrDefault("--output") ?? string.Empty,
            CacheDir: cacheDir,
            InputDir: options.GetValueOrDefault("--input-dir"),
            InputList: options.GetValueOrDefault("--input-list"),
            Budget: budget,
            MaxRequestsPerMinute: ParseMaxRequestsPerMinute(options)
        );
    }
}
