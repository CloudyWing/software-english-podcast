using System.Text;
using System.Text.RegularExpressions;

namespace PodcastSynthesis.Estimation;

public static partial class BillableCharacterCounter {
    public static int Count(string ssml) {
        string billable = WrapperTagPattern().Replace(ssml, string.Empty);
        int count = 0;
        foreach (Rune rune in billable.EnumerateRunes()) {
            count += IsHan(rune.Value) ? 2 : 1;
        }
        return count;
    }

    private static bool IsHan(int codePoint) {
        return codePoint is >= 0x3400 and <= 0x4DBF
            or >= 0x4E00 and <= 0x9FFF
            or >= 0xF900 and <= 0xFAFF
            or >= 0x20000 and <= 0x2FA1F;
    }

    [GeneratedRegex(@"</?(?:speak|voice)(?:\s[^>]*)?>")]
    private static partial Regex WrapperTagPattern();
}
