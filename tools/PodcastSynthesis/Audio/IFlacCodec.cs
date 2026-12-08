namespace PodcastSynthesis.Audio;

public interface IFlacCodec {
    Task EncodeAsync(ReadOnlyMemory<byte> pcm, string outputPath, CancellationToken cancellationToken);

    Task<byte[]> DecodeAsync(string path, CancellationToken cancellationToken);
}
