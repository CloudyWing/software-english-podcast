using NUnit.Framework;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class RateLimitClassifierTests {
    [TestCase("TooManyRequests", null)]
    [TestCase("ConnectionFailure", "Connection failed (no connection in the pool). Error code: 429 Error details: Quota exceeded")]
    [TestCase("ConnectionFailure", "WebSocket upgrade failed: Too many requests")]
    [TestCase("ConnectionFailure", "WEBSOCKET UPGRADE FAILED: TOO MANY REQUESTS")]
    [TestCase("ConnectionFailure", "Status: 429.")]
    [TestCase("ConnectionFailure", "(429)")]
    [TestCase("ConnectionFailure", "429")]
    [TestCase("ConnectionFailure", "SessionId: 0A1B2C3D4E5F60718293A4B5C6D7E8F9 Error code: 429")]
    public void IsRateLimited_RateLimitSignal_ReturnsTrue(string? errorCode, string? errorDetails) {
        Assert.That(RateLimitClassifier.IsRateLimited(errorCode, errorDetails), Is.True);
    }

    [TestCase("ServiceTimeout", null)]
    [TestCase("AuthenticationFailure", "401")]
    [TestCase("ConnectionFailure", null)]
    [TestCase(null, null)]
    [TestCase("toomanyrequests", null)]
    [TestCase("AuthenticationFailure", "SessionId: 1429ABCDEF0123456789ABCDEF012345")]
    [TestCase("AuthenticationFailure", "SessionId: 0123456789ABCDEF0123456789ABC429")]
    [TestCase("AuthenticationFailure", "SessionId: 01234567-89ab-429f-8000-0123456789ab")]
    [TestCase("AuthenticationFailure", "SessionId: a429b")]
    public void IsRateLimited_OtherErrors_ReturnsFalse(string? errorCode, string? errorDetails) {
        Assert.That(RateLimitClassifier.IsRateLimited(errorCode, errorDetails), Is.False);
    }
}
