using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Tests;

public sealed class SsmlCueBuilderTests {
    [Test]
    public void Build_PreservesAttributesAndSubAlias() {
        XNamespace ns = "http://www.w3.org/2001/10/synthesis";
        XNamespace mstts = "http://www.w3.org/2001/mstts";
        XElement root = XElement.Parse("""
            <speak xmlns="http://www.w3.org/2001/10/synthesis" xmlns:mstts="http://www.w3.org/2001/mstts" xml:lang="zh-TW"><voice name="test"><mstts:express-as style="cheerful"><prosody rate="+10%"><lang xml:lang="zh-TW">Test <sub alias="C P U">CPU</sub>.</lang></prosody></mstts:express-as></voice></speak>
            """);
        VoiceBlock voice = new(root.Element(ns + "voice")!);
        EpisodeDocument episode = new(root.Name, root.Attributes().ToArray(), [voice]);
        Cue cue = new CueSegmenter().Segment(voice)[0];
        string ssml = new SsmlCueBuilder().Build(episode, voice, cue);
        XElement rebuilt = XElement.Parse(ssml);
        Assert.Multiple(() => {
            Assert.That(cue.DisplayText, Does.Contain("CPU"));
            Assert.That(ssml, Does.Contain("alias=\"C P U\""));
            Assert.That(rebuilt.Attribute(XNamespace.Xml + "lang")?.Value, Is.EqualTo("zh-TW"));
            Assert.That(rebuilt.Descendants(ns + "prosody").Single().Attribute("rate")?.Value, Is.EqualTo("+10%"));
            Assert.That(rebuilt.Descendants(mstts + "express-as").Single().Attribute("style")?.Value, Is.EqualTo("cheerful"));
            Assert.That(rebuilt.Descendants(ns + "lang").Single().Attribute(XNamespace.Xml + "lang")?.Value, Is.EqualTo("zh-TW"));
        });
    }
}
