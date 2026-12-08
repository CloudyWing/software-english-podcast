namespace PodcastSynthesis.Audio;

public sealed class FfmpegFlacCodec : IFlacCodec {
    public async Task EncodeAsync(ReadOnlyMemory<byte> pcm, string outputPath, CancellationToken cancellationToken) {
        await new ExternalProcessRunner().RunAsync(
            "ffmpeg",
            ["-v", "error", "-y", "-f", "s16le", "-ar", "24000", "-ac", "1", "-i", "pipe:0", "-c:a", "flac", "-f", "flac", outputPath],
            pcm,
            cancellationToken
        ).ConfigureAwait(false);
    }

    public async Task<byte[]> DecodeAsync(string path, CancellationToken cancellationToken) {
        return await new ExternalProcessRunner().RunAsync(
            "ffmpeg",
            ["-v", "error", "-i", path, "-f", "s16le", "-ar", "24000", "-ac", "1", "pipe:1"],
            ReadOnlyMemory<byte>.Empty,
            cancellationToken
        ).ConfigureAwait(false);
    }
}
