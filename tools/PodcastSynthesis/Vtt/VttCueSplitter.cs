using System.Globalization;
using System.Text;
using PodcastSynthesis.Pipeline;
using PodcastSynthesis.Timeline;

namespace PodcastSynthesis.Vtt;

public sealed class VttCueSplitter(int maxCueUnits = SynthesisThresholds.MaxCueUnits) {
    public IReadOnlyList<VttCue> Split(CueTiming timing) {
        List<string> pieces = [];
        SplitText(timing.Cue.DisplayText.Trim(), pieces);
        int total = pieces.Sum(Width);
        long start = timing.StartSample;
        int cumulative = 0;
        List<VttCue> result = [];
        foreach (string piece in pieces) {
            cumulative += Width(piece);
            long end = cumulative == total ? timing.EndSample
                : timing.StartSample + (timing.EndSample - timing.StartSample) * cumulative / total;
            result.Add(new VttCue(start, end, piece));
            start = end;
        }
        return result;
    }

    private void SplitText(string text, List<string> pieces) {
        int width = Width(text);
        if (width <= maxCueUnits) {
            pieces.Add(text);
            return;
        }
        List<(int Index, int Width)> candidates = [];
        int offset = 0;
        int measured = 0;
        Rune previous = default;
        foreach (Rune rune in text.EnumerateRunes()) {
            if (offset > 0 && (Rune.IsWhiteSpace(previous) || IsCjk(previous) && IsCjk(rune))) {
                candidates.Add((offset, measured));
            }
            measured += RuneWidth(rune);
            offset += rune.Utf16SequenceLength;
            if ("，、；：。！？,;:".Contains(rune.ToString(), StringComparison.Ordinal)) {
                candidates.Add((offset, measured));
            }
            previous = rune;
        }
        int cut = candidates.Where(x => x.Index > 0 && x.Index < text.Length)
            .OrderBy(x => Math.Abs(x.Width - width / 2.0)).Select(x => x.Index).FirstOrDefault();
        if (cut == 0) {
            int units = 0;
            foreach (Rune rune in text.EnumerateRunes()) {
                if (units + RuneWidth(rune) > maxCueUnits) {
                    break;
                }
                units += RuneWidth(rune);
                cut += rune.Utf16SequenceLength;
            }
        }
        SplitText(text[..cut].Trim(), pieces);
        SplitText(text[cut..].Trim(), pieces);
    }

    private static int Width(string value) => value.EnumerateRunes().Sum(RuneWidth);

    private static int RuneWidth(Rune rune) => IsCjk(rune) || rune.Value is >= 0x3001 and <= 0x303F or >= 0xFF01 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 ? 2 : 1;

    private static bool IsCjk(Rune rune) {
        return Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherLetter
            && (rune.Value is >= 0x3400 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF);
    }
}
