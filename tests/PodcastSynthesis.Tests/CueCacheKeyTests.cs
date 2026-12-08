using NUnit.Framework;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class CueCacheKeyTests {
    [Test]
    public void Compute_SameSsml_ReturnsSameKey() {
        string first = CueCacheKey.Compute("<speak><voice name=\"v\">Hello.</voice></speak>");
        string second = CueCacheKey.Compute("<speak><voice name=\"v\">Hello.</voice></speak>");

        Assert.That(first, Is.EqualTo(second));
    }

    [Test]
    public void Compute_SingleCharacterChanged_ReturnsDifferentKey() {
        string first = CueCacheKey.Compute("<speak><voice name=\"v\">Hello.</voice></speak>");
        string second = CueCacheKey.Compute("<speak><voice name=\"v\">Hallo.</voice></speak>");

        Assert.That(first, Is.Not.EqualTo(second));
    }

    [Test]
    public void Compute_AnySsml_ReturnsLowercaseHexOfLength64() {
        string key = CueCacheKey.Compute("<speak>你好</speak>");

        Assert.That(key, Does.Match("^[0-9a-f]{64}$"));
    }

    [Test]
    public void Compute_KnownInput_MatchesSha256OfUtf8Bytes() {
        string key = CueCacheKey.Compute("abc");

        Assert.That(key, Is.EqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
    }
}
