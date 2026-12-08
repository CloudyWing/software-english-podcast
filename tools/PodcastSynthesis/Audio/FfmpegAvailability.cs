namespace PodcastSynthesis.Audio;

public class FfmpegAvailability {
    public virtual async Task EnsureAvailableAsync(CancellationToken cancellationToken) {
        await new ExternalProcessRunner().RunAsync("ffmpeg", ["-version"], ReadOnlyMemory<byte>.Empty, cancellationToken)
            .ConfigureAwait(false);
    }
}
