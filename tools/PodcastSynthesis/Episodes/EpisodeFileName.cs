using System.Text.RegularExpressions;

namespace PodcastSynthesis.Episodes;

public static partial class EpisodeFileName {
    public static bool TryGetNumber(string path, out string number) {
        Match match = NumberPattern().Match(Path.GetFileName(path));
        number = match.Success ? match.Groups[1].Value : string.Empty;
        return match.Success;
    }

    [GeneratedRegex(@"^Episode (\d{2}) - ")]
    private static partial Regex NumberPattern();
}
