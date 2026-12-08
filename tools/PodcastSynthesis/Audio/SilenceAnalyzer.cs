using System.Buffers.Binary;

namespace PodcastSynthesis.Audio;

public sealed class SilenceAnalyzer {
    public (long Leading, long Trailing) Analyze(ReadOnlySpan<byte> pcm) {
        int count = pcm.Length / 2;
        int first = 0;
        while (first < count && Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm[(first * 2)..])) <= 328) {
            first++;
        }
        int last = count - 1;
        while (last >= 0 && Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm[(last * 2)..])) <= 328) {
            last--;
        }
        return (first, count - 1 - last);
    }
}
