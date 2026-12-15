using PodcastSynthesis.Audio;

namespace PodcastSynthesis.Tests;

public sealed class AlteringMp3Encoder(Func<byte[], byte[]> transform) : IMp3Encoder {
    public async Task EncodeAsync(ReadOnlyMemory<byte> pcm, string outputPath, CancellationToken cancellationToken) {
        await new FfmpegMp3Encoder().EncodeAsync(transform(pcm.ToArray()), outputPath, cancellationToken).ConfigureAwait(false);
    }
}
