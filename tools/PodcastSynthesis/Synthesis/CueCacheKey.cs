using System.Security.Cryptography;
using System.Text;

namespace PodcastSynthesis.Synthesis;

public static class CueCacheKey {
    public static string Compute(string ssml) {
        return Convert.ToHexStringLower(SHA256.HashData(new UTF8Encoding(false).GetBytes(ssml)));
    }
}
