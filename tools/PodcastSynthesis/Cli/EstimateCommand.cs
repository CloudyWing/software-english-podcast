using PodcastSynthesis.Audio;
using PodcastSynthesis.Caching;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Estimation;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Cli;

public sealed class EstimateCommand(IFlacCodec? flacCodec = null, FfmpegAvailability? availability = null) {
    public async Task<int> RunAsync(CommandLineOptions options, TextWriter output, CancellationToken cancellationToken) {
        IReadOnlyList<string> files = ResolveInputFiles(options);
        string?[] numbers = new string?[files.Count];
        if (options.CacheDir is not null) {
            for (int i = 0; i < files.Count; i++) {
                if (!EpisodeFileName.TryGetNumber(files[i], out string number)) {
                    throw new ArgumentException($"Input file name must match 'Episode NN - ' when --cache-dir is used: {files[i]}");
                }
                numbers[i] = number;
            }
        }

        List<(string Name, IReadOnlyList<CueRequest> Requests)> episodes = [];
        foreach (string file in files) {
            episodes.Add((Path.GetFileNameWithoutExtension(file), new CueRequestBuilder().Build(new EpisodeParser().Parse(file))));
        }

        CueCacheStore store = new(flacCodec ?? new FfmpegFlacCodec());
        if (options.CacheDir is not null && numbers.Any(number => CueCacheStore.AnyFileExists(options.CacheDir, number!))) {
            await (availability ?? new FfmpegAvailability()).EnsureAvailableAsync(cancellationToken).ConfigureAwait(false);
        }

        CharacterEstimator estimator = new();
        List<EpisodeEstimate> estimates = [];
        for (int i = 0; i < episodes.Count; i++) {
            CueCache cache = options.CacheDir is null
                ? CueCache.Absent
                : await store.LoadAsync(options.CacheDir, numbers[i]!, cancellationToken).ConfigureAwait(false);
            estimates.Add(estimator.Estimate(episodes[i].Name, episodes[i].Requests, cache));
        }

        EstimateReport report = EstimateReport.Create(estimates, options.Budget, options.MaxRequestsPerMinute);
        EstimateWriter writer = new();
        await writer.WriteTableAsync(output, report).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(options.Output)) {
            await writer.WriteJsonAsync(options.Output, report, cancellationToken).ConfigureAwait(false);
        }
        return report.Result == EstimateReport.Exceeded ? ExitCodes.BudgetExceeded : ExitCodes.Success;
    }

    private static IReadOnlyList<string> ResolveInputFiles(CommandLineOptions options) {
        List<string> files;
        if (options.InputDir is not null) {
            files = Directory.GetFiles(options.InputDir, "Episode *.xml").Order(StringComparer.Ordinal).ToList();
        } else {
            files = File.ReadAllLines(options.InputList!)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();
        }
        if (files.Count == 0) {
            throw new ArgumentException("No input files were found.");
        }
        return files;
    }
}
