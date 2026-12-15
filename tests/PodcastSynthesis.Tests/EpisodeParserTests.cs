using NUnit.Framework;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Tests;

public sealed class EpisodeParserTests {
    [Test]
    public void Parse_PreservesRootVoiceAndLineInformation() {
        EpisodeDocument episode = new EpisodeParser().Parse(TestPaths.Fixture);
        Assert.Multiple(() => {
            Assert.That(episode.RootAttributes.Any(a => a.Name.LocalName == "lang" && a.Value == "zh-TW"), Is.True);
            Assert.That(episode.Voices, Has.Count.EqualTo(1));
            Assert.That(episode.Voices[0].Element.Attribute("name")?.Value, Is.EqualTo("test"));
        });
    }
}
