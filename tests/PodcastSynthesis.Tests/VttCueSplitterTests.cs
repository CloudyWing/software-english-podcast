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
    [TestCase("一二三，四五六七八九", 14, "一二三，|四五六七八九")]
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

    [Test]
    public void Split_ShortTextWithTranslation_ReturnsTwoLines() {
        Cue cue = new(1, "voice", [], "Hello.", [new XText("Hello.")], 1);

        IReadOnlyList<VttCue> parts = new VttCueSplitter().Split(new CueTiming(cue, 0, 24000), "你好。");

        Assert.That(parts, Is.EqualTo(new[] { new VttCue(0, 24000, "Hello.\n你好。") }));
    }

    [TestCase(40, 10)]
    [TestCase(5, 100)]
    [TestCase(40, 100)]
    public void Split_LongTextOrTranslation_SplitsOnlyLongLines(int words, int characters) {
        string text = string.Join(' ', Enumerable.Repeat("sample", words));
        string translation = new('中', characters);
        Cue cue = new(1, "voice", [], text, [new XText(text)], 1);

        IReadOnlyList<VttCue> parts = new VttCueSplitter().Split(new CueTiming(cue, 0, 240000), translation);

        string[][] lines = parts.Select(p => p.Text.Split('\n')).ToArray();
        Assert.That(lines, Has.Length.GreaterThan(1));
        Assert.That(lines.All(l => l.Length == 2 && l[0].Length <= 84 && l[1].Length <= 42), Is.True);
        if (text.Length <= 84) {
            Assert.That(lines.Select(l => l[0]), Is.All.EqualTo(text));
        } else {
            Assert.That(string.Join(' ', lines.Select(l => l[0])), Is.EqualTo(text));
        }
        if (characters <= 42) {
            Assert.That(lines.Select(l => l[1]), Is.All.EqualTo(translation));
        } else {
            Assert.That(string.Concat(lines.Select(l => l[1])), Is.EqualTo(translation));
        }
        Assert.That(parts.Zip(parts.Skip(1)).All(pair => pair.First.EndSample == pair.Second.StartSample), Is.True);
        Assert.That(parts[^1].EndSample, Is.EqualTo(240000));
    }
}
