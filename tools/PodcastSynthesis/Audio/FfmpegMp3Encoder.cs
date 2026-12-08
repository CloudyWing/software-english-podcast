namespace PodcastSynthesis.Audio;

public sealed class FfmpegMp3Encoder : IMp3Encoder {
    public async Task EncodeAsync(ReadOnlyMemory<byte> pcm, string outputPath, CancellationToken cancellationToken) {
        await new ExternalProcessRunner().RunAsync("ffmpeg", ["-v", "error", "-y", "-f", "s16le", "-ar", "24000", "-ac", "1", "-i", "pipe:0", "-c:a", "libmp3lame", "-b:a", "128k", "-ar", "24000", "-f", "mp3", outputPath], pcm, cancellationToken).ConfigureAwait(false);
    }
}
