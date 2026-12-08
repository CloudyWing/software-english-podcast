using System.Buffers.Binary;
using NUnit.Framework;
using PodcastSynthesis.Audio;

namespace PodcastSynthesis.Tests;

public sealed class SilenceAnalyzerTests {
    [Test]
    public void Analyze_SignalWithSilentEdges_CountsBothEdges() {
        byte[] pcm = new byte[20];
        BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(6), 329);
        BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(12), -329);

        (long leading, long trailing) = new SilenceAnalyzer().Analyze(pcm);

        Assert.That((leading, trailing), Is.EqualTo((3L, 3L)));
    }
}
