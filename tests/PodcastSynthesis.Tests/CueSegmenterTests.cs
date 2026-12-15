using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Tests;

public sealed class CueSegmenterTests {
    [TestCase("Hello... Next.", 2)]
    [TestCase("Use .NET now. Next.", 2)]
    [TestCase("Use e.g. examples. Next.", 2)]
    [TestCase("He said \"yes!\" Next.", 2)]
    [TestCase("第一句。第二句！", 2)]
    [TestCase("One line\nAnother line", 2)]
    public void Segment_SplitsSentences(string text, int expected) {
        VoiceBlock voice = new(new XElement(XName.Get("voice", "http://www.w3.org/2001/10/synthesis"), text));
        IReadOnlyList<Cue> cues = new CueSegmenter().Segment(voice);
        Assert.That(cues, Has.Count.EqualTo(expected));
    }

    [Test]
    public void Segment_UnsupportedElementIncludesLine() {
        EpisodeDocument episode = new EpisodeParser().Parse(TestPaths.Fixture);
        UnsupportedSsmlElementException? exception = Assert.Throws<UnsupportedSsmlElementException>(
            () => new CueSegmenter().Segment(episode.Voices[0]));
        Assert.That(exception!.Message, Does.Contain("break").And.Contain("2"));
    }

    [Test]
    public void Segment_IsolatedPunctuationChain_ThrowsUnsupportedElement() {
        XNamespace ns = "http://www.w3.org/2001/10/synthesis";
        VoiceBlock voice = new(new XElement(ns + "voice", "!!!\n", new XElement(ns + "lang", "Words."), " Tail."));
        UnsupportedSsmlElementException? exception = Assert.Throws<UnsupportedSsmlElementException>(
            () => new CueSegmenter().Segment(voice));
        Assert.That(exception!.Message, Does.Contain("voice").And.Contain("line"));
    }

    [Test]
    public void Segment_PunctuationOnlyCueJoinsPreviousCue() {
        XNamespace ns = "http://www.w3.org/2001/10/synthesis";
        VoiceBlock voice = new(new XElement(ns + "voice", "Words.\n!!!"));
        IReadOnlyList<Cue> cues = new CueSegmenter().Segment(voice);
        Assert.That(cues.Select(c => c.DisplayText), Is.EqualTo(new[] { "Words.!!!" }));
    }

    [Test]
    public void Segment_PunctuationOnlyCueJoinsFollowingCue() {
        XNamespace ns = "http://www.w3.org/2001/10/synthesis";
        VoiceBlock voice = new(new XElement(ns + "voice", "!!!\nWords."));

        IReadOnlyList<Cue> cues = new CueSegmenter().Segment(voice);

        Assert.That(cues.Select(c => c.DisplayText), Is.EqualTo(new[] { "!!!Words." }));
    }

    [Test]
    public void Segment_EntireVoiceHasNoLettersOrDigits_EmitsWarningAndNoCues() {
        XNamespace ns = "http://www.w3.org/2001/10/synthesis";
        VoiceBlock voice = new(new XElement(ns + "voice", new XElement(ns + "lang", "!!!")));
        TextWriter original = Console.Error;
        using StringWriter error = new();
        try {
            Console.SetError(error);
            IReadOnlyList<Cue> cues = new CueSegmenter().Segment(voice);

            Assert.That(cues, Is.Empty);
            Assert.That(error.ToString(), Does.Contain("W-EMPTY-BLOCK"));
        } finally {
            Console.SetError(original);
        }
    }

    [Test]
    public void Segment_AtomDoesNotSplitAtItsText() {
        XNamespace ns = "http://www.w3.org/2001/10/synthesis";
        VoiceBlock voice = new(new XElement(ns + "voice", "Use ", new XElement(ns + "sub", new XAttribute("alias", "x"), "a.b"), " now."));
        IReadOnlyList<Cue> cues = new CueSegmenter().Segment(voice);
        Assert.That(cues.Select(c => c.DisplayText), Is.EqualTo(new[] { "Use a.b now." }));
    }
}
