using NUnit.Framework;
using PodcastSynthesis.Estimation;

namespace PodcastSynthesis.Tests;

public sealed class BillableCharacterCounterTests {
    private const string Root = "<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"zh-TW\">";

    [Test]
    public void Count_MinimalSsml_CountsHanAsTwo() {
        string ssml = Root + "<voice name=\"v\">你好 OK</voice></speak>";

        Assert.That(BillableCharacterCounter.Count(ssml), Is.EqualTo(7));
    }

    [Test]
    public void Count_WrappedInProsody_CountsTagAndAttributeCharacters() {
        string ssml = Root + "<voice name=\"v\"><prosody rate=\"+10%\">你好 OK</prosody></voice></speak>";

        Assert.That(BillableCharacterCounter.Count(ssml), Is.EqualTo(38));
    }

    [Test]
    public void Count_SupplementaryPlaneHan_CountsCodePointNotUtf16Units() {
        string ssml = Root + "<voice name=\"v\">\U00020000A</voice></speak>";

        Assert.That(BillableCharacterCounter.Count(ssml), Is.EqualTo(3));
    }

    [Test]
    public void Count_SpeakAndVoiceAttributes_AreNotCounted() {
        string shortRoot = "<speak><voice>Hi</voice></speak>";
        string longRoot = Root + "<voice name=\"en-US-AvaNeural\" xml:lang=\"en-US\">Hi</voice></speak>";

        using (Assert.EnterMultipleScope()) {
            Assert.That(BillableCharacterCounter.Count(shortRoot), Is.EqualTo(2));
            Assert.That(BillableCharacterCounter.Count(longRoot), Is.EqualTo(2));
        }
    }

    [Test]
    public void Count_FullWidthPunctuation_CountsOne() {
        string ssml = Root + "<voice name=\"v\">，。</voice></speak>";

        Assert.That(BillableCharacterCounter.Count(ssml), Is.EqualTo(2));
    }

    [TestCase("あア", 2)]
    [TestCase("ㄅㄆ", 2)]
    [TestCase("A一", 3)]
    public void Count_KanaAndBopomofo_CountOneEach(string text, int expected) {
        string ssml = Root + "<voice name=\"v\">" + text + "</voice></speak>";

        Assert.That(BillableCharacterCounter.Count(ssml), Is.EqualTo(expected));
    }

    [Test]
    public void Count_SubElement_CountsTagAliasAndInnerText() {
        string ssml = Root + "<voice name=\"v\"><sub alias=\"A I\">AI</sub></voice></speak>";

        Assert.That(BillableCharacterCounter.Count(ssml), Is.EqualTo(25));
    }

    [Test]
    public void Count_EscapedMarkupInText_CountsEveryTransmittedCharacter() {
        string ssml = Root + "<voice name=\"v\">a &lt; b</voice></speak>";

        Assert.That(BillableCharacterCounter.Count(ssml), Is.EqualTo(8));
    }
}
