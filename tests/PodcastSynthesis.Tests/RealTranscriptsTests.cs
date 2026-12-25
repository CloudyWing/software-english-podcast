using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Synthesis;
using PodcastSynthesis.Vtt;

namespace PodcastSynthesis.Tests;

public sealed class RealTranscriptsTests {
    [Test]
    public void AllEpisodes_PreserveSubTextAndExcludeSpelledAliases() {
        string[] files = Directory.GetFiles(Path.Combine(TestPaths.Root, "transcripts"), "*.xml");
        Assert.That(files, Has.Length.EqualTo(30));
        XNamespace ns = "http://www.w3.org/2001/10/synthesis";
        foreach (string file in files) {
            EpisodeDocument episode = new EpisodeParser().Parse(file);
            string display = string.Join(" ", episode.Voices.SelectMany(v => new CueSegmenter().Segment(v)).Select(c => c.DisplayText));
            XElement[] subs = episode.Voices.SelectMany(v => v.Element.Descendants(ns + "sub")).ToArray();
            foreach (IGrouping<string, XElement> group in subs.GroupBy(s => s.Value)) {
                Assert.That(Regex.Matches(display, Regex.Escape(group.Key)).Count, Is.GreaterThanOrEqualTo(group.Count()), file);
            }
            foreach (string alias in subs.Select(s => (string?)s.Attribute("alias") ?? "").Where(a => Regex.IsMatch(a, @"^[A-Za-z]( [A-Za-z])+$"))) {
                Assert.That(display, Does.Not.Contain(alias), file);
            }
        }
    }

    [Test]
    public void AllEpisodes_KeywordSentences_AlternateEnglishAndChinese() {
        List<string> grouped = [];
        foreach (string file in Directory.GetFiles(Path.Combine(TestPaths.Root, "transcripts"), "*.xml")) {
            foreach (VoiceBlock voice in new EpisodeParser().Parse(file).Voices) {
                Cue[] sentences = new CueSegmenter().Segment(voice)
                    .Where(c => c.VoiceName.StartsWith("en-", StringComparison.Ordinal) && c.AncestorChain.Count == 0
                        && !Regex.IsMatch(c.DisplayText, @"\.\.\.$|\b(stands|is short) for\b"))
                    .ToArray();
                if (sentences.Length > 1) {
                    grouped.Add($"{Path.GetFileName(file)}:{sentences[0].SourceLine} {sentences[0].DisplayText}");
                }
            }
        }

        Assert.That(grouped, Is.Empty);
    }
}
