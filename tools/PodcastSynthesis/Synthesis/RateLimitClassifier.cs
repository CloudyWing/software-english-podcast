using System.Text.RegularExpressions;

namespace PodcastSynthesis.Synthesis;

public static partial class RateLimitClassifier {
    public const string RateLimitedErrorCode = "TooManyRequests";

    public static bool IsRateLimited(string? errorCode, string? errorDetails) {
        if (string.Equals(errorCode, RateLimitedErrorCode, StringComparison.Ordinal)) {
            return true;
        }
        return errorDetails is not null
            && (StatusCode429().IsMatch(errorDetails)
                || errorDetails.Contains("too many requests", StringComparison.OrdinalIgnoreCase));
    }

    // 429 embedded in a hexadecimal identifier (such as a session id) is not a status code.
    [GeneratedRegex("(?<![0-9A-Fa-f])429(?![0-9A-Fa-f])", RegexOptions.CultureInvariant)]
    private static partial Regex StatusCode429();
}
