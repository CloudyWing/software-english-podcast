using System.Xml;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Pipeline;
using PodcastSynthesis.Reporting;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Cli;

public sealed class CommandRunner(FfmpegAvailability? availability = null) {
    public async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken) {
        try {
            CommandLineOptions options = new CommandLineParser().Parse(args);
            if (options.Command == "synthesize") {
                RequestRateLimiter limiter = new(options.MaxRequestsPerMinute, new SystemThrottleClock());
                PipelineResult result = await new SynthesisPipeline(
                    new AzureSpeechSynthesisClient(),
                    new FfmpegMp3Encoder(),
                    rateLimiter: limiter
                ).RunAsync(options.Input, options.Output, options.Vtt!, options.Report, options.CacheDir, cancellationToken)
                    .ConfigureAwait(false);
                return result.ExitCode;
            }
            if (options.Command == "estimate") {
                return await new EstimateCommand().RunAsync(options, output, cancellationToken).ConfigureAwait(false);
            }
            if (options.Command == "verify-cache") {
                return await new VerifyCacheCommand(availability: availability).RunAsync(options, output, cancellationToken).ConfigureAwait(false);
            }
            EpisodeDocument episode = new EpisodeParser().Parse(options.Input);
            new CueListWriter().Write(options.Output, Path.GetFileNameWithoutExtension(options.Input), episode);
            return ExitCodes.Success;
        } catch (FfmpegException exception) {
            await error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return ExitCodes.FfmpegFailed;
        } catch (Exception exception) when (exception is ArgumentException or XmlException or UnsupportedSsmlElementException
            or FileNotFoundException or DirectoryNotFoundException) {
            await error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return ExitCodes.InvalidInput;
        } catch (Exception exception) {
            await error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return ExitCodes.UnexpectedError;
        }
    }
}
