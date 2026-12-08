using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Timeline;
using PodcastSynthesis.Vtt;

namespace PodcastSynthesis.Tests;

public sealed class VttCueSplitterTests {
    [TestCase(false)]
    [TestCase(true)]
    public void Split_LongText_PreservesWordsAndBoundary(bool english) {
        string text = english ? string.Join(' ', Enumerable.Repeat("sample", 40)) : new string('中', 100);
        Cue cue = new(1, "voice", [], text, [new XText(text)], 1);

        IReadOnlyList<VttCue> parts = new VttCueSplitter().Split(new CueTiming(cue, 0, 240000));

        Assert.That(parts, Has.Count.GreaterThan(1));
        Assert.That(parts.All(p => english ? p.Text.Length <= 84 : p.Text.Length <= 42), Is.True);
        Assert.That(string.Join(english ? " " : string.Empty, parts.Select(p => p.Text)), Is.EqualTo(text));
        Assert.That(parts.Zip(parts.Skip(1)).All(pair => pair.First.EndSample == pair.Second.StartSample), Is.True);
        Assert.That(parts[^1].EndSample, Is.EqualTo(240000));
    }

    [TestCase("Hello world", 8, "Hello|world")]
    [TestCase("Hi, there you", 8, "Hi,|there|you")]
    [TestCase("Hello,  world", 8, "Hello,|world")]
    public void Split_CutAtSpaceOrPunctuation_PartsHaveNoSurroundingWhitespace(string text, int maxCueUnits, string expected) {
        Cue cue = new(1, "voice", [], text, [new XText(text)], 1);

        IReadOnlyList<VttCue> parts = new VttCueSplitter(maxCueUnits).Split(new CueTiming(cue, 0, 240000));

        Assert.That(string.Join('|', parts.Select(p => p.Text)), Is.EqualTo(expected));
        Assert.That(parts.All(p => p.Text == p.Text.Trim()), Is.True);
        Assert.That(parts.Zip(parts.Skip(1)).All(pair => pair.First.EndSample == pair.Second.StartSample), Is.True);
        Assert.That(parts[^1].EndSample, Is.EqualTo(240000));
    }

    [Test]
    public void Split_CutAtSpace_WidthIsMeasuredWithoutTheSpace() {
        Cue cue = new(1, "voice", [], "aaaaa bbbbbbbbb", [new XText("aaaaa bbbbbbbbb")], 1);

        IReadOnlyList<VttCue> parts = new VttCueSplitter(10).Split(new CueTiming(cue, 0, 140000));

        Assert.That(parts.Select(p => p.Text), Is.EqualTo(new[] { "aaaaa", "bbbbbbbbb" }));
        Assert.That(parts[0].EndSample, Is.EqualTo(140000L * 5 / 14));
    }
}
