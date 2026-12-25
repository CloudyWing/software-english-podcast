using System.Globalization;
using System.Text;
using PodcastSynthesis.Pipeline;
using PodcastSynthesis.Timeline;

namespace PodcastSynthesis.Vtt;

public sealed class VttCueSplitter(int maxCueUnits = SynthesisThresholds.MaxCueUnits) {
    private const double PunctuationWindow = 0.2;

    public IReadOnlyList<VttCue> Split(CueTiming timing, string? translation = null) {
        List<(string Text, string Translation)> pieces = [];
        SplitText(timing.Cue.DisplayText.Trim(), translation?.Trim() ?? string.Empty, pieces);
        int total = pieces.Sum(piece => Width(piece.Text));
        long start = timing.StartSample;
        int cumulative = 0;
        List<VttCue> result = [];
        foreach ((string Text, string Translation) piece in pieces) {
            cumulative += Width(piece.Text);
            long end = cumulative == total ? timing.EndSample
                : timing.StartSample + (timing.EndSample - timing.StartSample) * cumulative / total;
            result.Add(new VttCue(start, end, string.Join('\n', new[] { piece.Text, piece.Translation }.Where(line => line.Length > 0))));
            start = end;
        }
        return result;
    }

    private void SplitText(string text, string translation, List<(string Text, string Translation)> pieces) {
        if (Width(text) <= maxCueUnits && Width(translation) <= maxCueUnits) {
            pieces.Add((text, translation));
            return;
        }
        (string textHead, string textTail) = Halve(text);
        (string translationHead, string translationTail) = Halve(translation);
        SplitText(textHead, translationHead, pieces);
        SplitText(textTail, translationTail, pieces);
    }

    // 單行放得下的語言不切，在切開的每一段都完整顯示。
    private (string Head, string Tail) Halve(string text) {
        if (Width(text) <= maxCueUnits) {
            return (text, text);
        }
        int cut = FindCut(text);
        return (text[..cut].Trim(), text[cut..].Trim());
    }

    private int FindCut(string text) {
        int width = Width(text);
        List<(int Index, int Width, bool IsPunctuation)> candidates = [];
        int offset = 0;
        int measured = 0;
        Rune previous = default;
        foreach (Rune rune in text.EnumerateRunes()) {
            if (offset > 0 && (Rune.IsWhiteSpace(previous) || IsCjk(previous) && IsCjk(rune))) {
                candidates.Add((offset, measured, false));
            }
            measured += RuneWidth(rune);
            offset += rune.Utf16SequenceLength;
            if ("，、；：。！？,;:".Contains(rune.ToString(), StringComparison.Ordinal)) {
                candidates.Add((offset, measured, true));
            }
            previous = rune;
        }
        int cut = candidates.Where(x => x.Index > 0 && x.Index < text.Length)
            .OrderBy(x => x.IsPunctuation && Math.Abs(x.Width - width / 2.0) <= width * PunctuationWindow ? 0 : 1)
            .ThenBy(x => Math.Abs(x.Width - width / 2.0)).Select(x => x.Index).FirstOrDefault();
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
        return cut;
    }

    private static int Width(string value) => value.EnumerateRunes().Sum(RuneWidth);

    private static int RuneWidth(Rune rune) => IsCjk(rune) || rune.Value is >= 0x3001 and <= 0x303F or >= 0xFF01 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 ? 2 : 1;

    internal static bool IsCjk(Rune rune) {
        return Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherLetter
            && (rune.Value is >= 0x3400 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF);
    }
}
