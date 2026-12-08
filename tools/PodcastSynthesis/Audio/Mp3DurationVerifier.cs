using PodcastSynthesis.Pipeline;

namespace PodcastSynthesis.Audio;

public sealed class Mp3DurationVerifier {
    public async Task<byte[]> DecodeAsync(string path, CancellationToken cancellationToken) {
        return await new ExternalProcessRunner().RunAsync("ffmpeg", ["-v", "error", "-i", path, "-f", "s16le", "-ar", "24000", "-ac", "1", "pipe:1"], ReadOnlyMemory<byte>.Empty, cancellationToken).ConfigureAwait(false);
    }

    public bool IsWithinFrame(long expectedSamples, int decodedBytes) {
        return decodedBytes % 2 == 0 && Math.Abs(expectedSamples - decodedBytes / 2L) <= SynthesisThresholds.Mp3FrameSamples;
    }
}
