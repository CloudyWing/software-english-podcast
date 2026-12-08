using PodcastSynthesis.Audio;

namespace PodcastSynthesis.Tests;

public sealed class UnavailableFfmpegAvailability : FfmpegAvailability {
    public override Task EnsureAvailableAsync(CancellationToken cancellationToken) {
        throw new FfmpegException("ffmpeg is not available");
    }
}
