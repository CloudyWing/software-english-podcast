using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Timeline;
using PodcastSynthesis.Vtt;

namespace PodcastSynthesis.Tests;

public sealed class VttWriterTests {
    [Test]
    public async Task WriteAsync_ValidCue_WritesEscapedVttAsync() {
        using TestWorkspace workspace = new();
        string path = workspace.PathOf("valid.vtt");
        Cue cue = new(1, "voice", [], "A & B", [new XText("A & B")], 1);

        await new VttWriter().WriteAsync(path, new CueTimeline([new CueTiming(cue, 0, 24000)], 24000), CancellationToken.None);

        string text = await File.ReadAllTextAsync(path);
        Assert.That(text, Is.EqualTo("WEBVTT\n\n1\n00:00:00.000 --> 00:00:01.000\nA &amp; B\n\n"));
    }

    [Test]
    public async Task WriteAsync_NonPositiveDurationCue_StillWritesCueAsync() {
        using TestWorkspace workspace = new();
        string path = workspace.PathOf("zero.vtt");
        Cue cue = new(1, "voice", [], "Short", [new XText("Short")], 1);

        await new VttWriter().WriteAsync(path, new CueTimeline([new CueTiming(cue, 100, 100)], 100), CancellationToken.None);

        string text = await File.ReadAllTextAsync(path);
        Assert.That(text, Does.Contain("Short").And.Contain("00:00:00.004 --> 00:00:00.004"));
    }

    [Test]
    public async Task WriteAsync_CueWithTranslation_WritesTwoEscapedLinesAsync() {
        using TestWorkspace workspace = new();
        string path = workspace.PathOf("bilingual.vtt");
        Cue cue = new(1, "voice", [], "A & B", [new XText("A & B")], 1);

        await new VttWriter().WriteAsync(path, new CueTimeline([new CueTiming(cue, 0, 24000)], 24000),
            new Dictionary<int, string> { [1] = "甲 & 乙" }, CancellationToken.None);

        string text = await File.ReadAllTextAsync(path);
        Assert.That(text, Is.EqualTo("WEBVTT\n\n1\n00:00:00.000 --> 00:00:01.000\nA &amp; B\n甲 &amp; 乙\n\n"));
    }
}
