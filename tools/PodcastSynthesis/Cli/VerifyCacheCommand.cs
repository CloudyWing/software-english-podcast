using System.Text.RegularExpressions;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Caching;

namespace PodcastSynthesis.Cli;

public sealed partial class VerifyCacheCommand(IFlacCodec? flacCodec = null, FfmpegAvailability? availability = null) {
    public async Task<int> RunAsync(CommandLineOptions options, TextWriter output, CancellationToken cancellationToken) {
        string directory = options.CacheDir!;
        if (!Directory.Exists(directory)) {
            throw new DirectoryNotFoundException($"Cache directory was not found: {directory}");
        }

        string[] numbers = Directory.GetFiles(directory, "cue-cache-*")
            .Select(path => FileNamePattern().Match(Path.GetFileName(path)))
            .Where(match => match.Success)
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (numbers.Length == 0) {
            return ExitCodes.Success;
        }

        await (availability ?? new FfmpegAvailability()).EnsureAvailableAsync(cancellationToken).ConfigureAwait(false);
        CueCacheStore store = new(flacCodec ?? new FfmpegFlacCodec());
        foreach (string number in numbers) {
            CueCache cache = await store.LoadAsync(directory, number, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"{number} {cache.StatusText}").ConfigureAwait(false);
        }
        return ExitCodes.Success;
    }

    [GeneratedRegex(@"^cue-cache-(\d{2})\.(?:flac|json)$")]
    private static partial Regex FileNamePattern();
}
