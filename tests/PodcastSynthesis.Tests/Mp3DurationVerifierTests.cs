using NUnit.Framework;
using PodcastSynthesis.Audio;

namespace PodcastSynthesis.Tests;

public sealed class Mp3DurationVerifierTests {
    [TestCase(1000, 3152, true)]
    [TestCase(1000, 3154, false)]
    public void IsWithinFrame_DecodedSampleCounts_UsesFrameTolerance(long expected, int bytes, bool accepted) {
        bool result = new Mp3DurationVerifier().IsWithinFrame(expected, bytes);

        Assert.That(result, Is.EqualTo(accepted));
    }
}
