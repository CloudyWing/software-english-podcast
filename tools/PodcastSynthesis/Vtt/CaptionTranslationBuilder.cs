using System.Xml;
using System.Xml.Linq;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Vtt;

public sealed class CaptionTranslationBuilder {
    public const string InstructionName = "caption-zh";

    public IReadOnlyDictionary<int, string> Build(EpisodeDocument episode) {
        CueSegmenter segmenter = new();
        List<IReadOnlyList<Cue>> blocks = [];
        int nextIndex = 1;
        foreach (VoiceBlock voice in episode.Voices) {
            IReadOnlyList<Cue> cues = segmenter.Segment(voice, nextIndex);
            nextIndex += cues.Count;
            blocks.Add(cues);
        }

        Dictionary<int, string> translations = [];
        for (int i = 0; i < blocks.Count; i++) {
            XProcessingInstruction[] instructions = episode.Voices[i].Element.DescendantNodes()
                .OfType<XProcessingInstruction>()
                .Where(instruction => instruction.Target == InstructionName)
                .ToArray();
            if (instructions.Length > 0) {
                AddInstructions(blocks[i], instructions, translations);
            } else if (IsKeywordBlock(blocks[i], "en-")) {
                AddKeywordTranslations(
                    i > 0 ? blocks[i - 1] : [],
                    blocks[i],
                    i + 1 < blocks.Count ? blocks[i + 1] : [],
                    translations
                );
            }
        }
        return translations;
    }

    private static void AddInstructions(
        IReadOnlyList<Cue> cues,
        XProcessingInstruction[] instructions,
        Dictionary<int, string> translations
    ) {
        Cue[] targets = cues.Where(cue => !ContainsCjk(cue.DisplayText)).ToArray();
        if (targets.Length != instructions.Length) {
            throw new XmlException($"Expected {targets.Length} {InstructionName} instructions but found {instructions.Length} at line {((IXmlLineInfo)instructions[0]).LineNumber}.");
        }
        for (int i = 0; i < targets.Length; i++) {
            translations[targets[i].Index] = instructions[i].Data.Trim();
        }
    }

    private static void AddKeywordTranslations(
        IReadOnlyList<Cue> previous,
        IReadOnlyList<Cue> english,
        IReadOnlyList<Cue> next,
        Dictionary<int, string> translations
    ) {
        Cue[] terms = english.Where(cue => cue.DisplayText.EndsWith("...", StringComparison.Ordinal)).ToArray();
        if (terms.Length == 1 && IsKeywordBlock(previous, "zh-")
            && ContainsCjk(previous[^1].DisplayText) && !previous[^1].DisplayText.EndsWith('。')) {
            translations[terms[0].Index] = previous[^1].DisplayText;
        }

        Cue[] sentences = english.Except(terms).ToArray();
        if (sentences.Length == 0 || !IsKeywordBlock(next, "zh-")) {
            return;
        }
        List<string> chinese = JoinClauses(next);
        if (sentences.Length == 1) {
            translations[sentences[0].Index] = string.Concat(chinese);
        } else if (sentences.Length == chinese.Count) {
            for (int i = 0; i < sentences.Length; i++) {
                translations[sentences[i].Index] = chinese[i];
            }
        }
    }

    // 切句以全形分號斷句，英文的分號不斷句，合併後兩邊句數才能對應。
    private static List<string> JoinClauses(IReadOnlyList<Cue> cues) {
        List<string> sentences = [];
        foreach (Cue cue in cues) {
            if (sentences.Count > 0 && sentences[^1].EndsWith('；')) {
                sentences[^1] += cue.DisplayText;
            } else {
                sentences.Add(cue.DisplayText);
            }
        }
        return sentences;
    }

    private static bool IsKeywordBlock(IReadOnlyList<Cue> cues, string voicePrefix) {
        return cues.Count > 0
            && cues.All(cue => cue.AncestorChain.Count == 0
                && cue.VoiceName.StartsWith(voicePrefix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsCjk(string text) => text.EnumerateRunes().Any(VttCueSplitter.IsCjk);
}
