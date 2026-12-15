using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Synthesis;
using PodcastSynthesis.Timeline;

namespace PodcastSynthesis.Tests;

public sealed class TimelineBuilderTests {
    [Test]
    public void Build_VaryingSampleCounts_PreservesSampleBoundaries() {
        Cue cue = new(1, "voice", [], "A", [new XText("A")], 1);
        CueAudio[] audio = [new(cue, new byte[48000], TimeSpan.Zero, false, "key"), new(cue, new byte[24690], TimeSpan.Zero, false, "key"), new(cue, new byte[2], TimeSpan.Zero, false, "key")];

        CueTimeline timeline = new TimelineBuilder().Build(audio);

        Assert.That(timeline.Cues.Select(x => x.StartSample), Is.EqualTo(new long[] { 0, 24000, 36345 }));
        Assert.That(timeline.Cues.Select(x => x.EndSample), Is.EqualTo(new long[] { 24000, 36345, 36346 }));
        Assert.That(new long[] { 0, 24000, 36345, 36346 }.Select(TimelineBuilder.ToMilliseconds), Is.EqualTo(new long[] { 0, 1000, 1514, 1514 }));
    }
}
