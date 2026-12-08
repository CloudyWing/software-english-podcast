namespace PodcastSynthesis.Audio;

public interface IMp3Encoder {
    Task EncodeAsync(ReadOnlyMemory<byte> pcm, string outputPath, CancellationToken cancellationToken);
}
