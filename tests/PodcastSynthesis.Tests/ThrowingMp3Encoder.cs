using PodcastSynthesis.Audio;

namespace PodcastSynthesis.Tests;

public sealed class ThrowingMp3Encoder : IMp3Encoder {
    public Task EncodeAsync(ReadOnlyMemory<byte> pcm, string outputPath, CancellationToken cancellationToken) {
        throw new FfmpegException("simulated ffmpeg failure");
    }
}
