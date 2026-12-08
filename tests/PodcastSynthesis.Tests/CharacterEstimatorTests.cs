using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Caching;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Estimation;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class CharacterEstimatorTests {
    private static readonly XNamespace Ssml = "http://www.w3.org/2001/10/synthesis";

    [Test]
    public void Estimate_DuplicateSsml_CountsCharsEachTimeButCallCharsOnce() {
        IReadOnlyList<CueRequest> requests = Build("Same words here. Other words follow. Same words here.");

        EpisodeEstimate estimate = new CharacterEstimator().Estimate("Episode 01 - T", requests, CueCache.Absent);

        using (Assert.EnterMultipleScope()) {
            Assert.That(estimate.Cues, Is.EqualTo(3));
            Assert.That(estimate.UniqueKeys, Is.EqualTo(2));
            Assert.That(estimate.Chars, Is.EqualTo(requests.Sum(request => (long)request.Characters)));
            Assert.That(estimate.CallCues, Is.EqualTo(2));
            Assert.That(estimate.CallChars, Is.EqualTo(requests[0].Characters + requests[1].Characters));
        }
    }

    [Test]
    public void Estimate_CachedKey_IsExcludedFromCallCharsOnly() {
        IReadOnlyList<CueRequest> requests = Build("First words here. Second words follow.");
        CueCache cache = new(CueCacheLoadStatus.Loaded, null, new Dictionary<string, ReadOnlyMemory<byte>> {
            [requests[0].Key] = new byte[4]
        });

        EpisodeEstimate estimate = new CharacterEstimator().Estimate("Episode 01 - T", requests, cache);

        using (Assert.EnterMultipleScope()) {
            Assert.That(estimate.HitKeys, Is.EqualTo(1));
            Assert.That(estimate.CallCues, Is.EqualTo(1));
            Assert.That(estimate.CallChars, Is.EqualTo(requests[1].Characters));
            Assert.That(estimate.Chars, Is.EqualTo(requests[0].Characters + requests[1].Characters));
        }
    }

    [Test]
    public void Estimate_NoCacheAndNoDuplicates_CallCharsEqualsChars() {
        IReadOnlyList<CueRequest> requests = Build("First words here. Second words follow. Third words end.");

        EpisodeEstimate estimate = new CharacterEstimator().Estimate("Episode 01 - T", requests, CueCache.Absent);

        using (Assert.EnterMultipleScope()) {
            Assert.That(estimate.CallChars, Is.EqualTo(estimate.Chars));
            Assert.That(estimate.CallCues, Is.EqualTo(estimate.UniqueKeys));
            Assert.That(estimate.HitKeys, Is.Zero);
        }
    }

    [Test]
    public void Build_AnyEpisode_FillsPositiveCharactersFromBillableCount() {
        IReadOnlyList<CueRequest> requests = Build("Count me please.");

        Assert.That(requests[0].Characters, Is.EqualTo(BillableCharacterCounter.Count(requests[0].Ssml)).And.GreaterThan(0));
    }

    private static IReadOnlyList<CueRequest> Build(string text) {
        XElement voice = new(Ssml + "voice", new XAttribute("name", "en-US-AvaNeural"), text);
        return new CueRequestBuilder().Build(new EpisodeDocument(Ssml + "speak", [], [new VoiceBlock(voice)]));
    }
}
