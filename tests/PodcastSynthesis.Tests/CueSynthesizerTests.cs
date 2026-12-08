using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class CueSynthesizerTests {
    private static readonly XNamespace Ssml = "http://www.w3.org/2001/10/synthesis";
    private static readonly IReadOnlyDictionary<string, ReadOnlyMemory<byte>> NoCache = new Dictionary<string, ReadOnlyMemory<byte>>();

    [Test]
    public async Task SynthesizeAsync_AllCuesCached_MakesNoRequestsAsync() {
        IReadOnlyList<CueRequest> requests = BuildRequests(Sentences(10));
        FakeSpeechSynthesisClient seeding = new();
        SynthesisRunResult first = await new CueSynthesizer(seeding).SynthesizeAsync(requests, NoCache, CancellationToken.None);
        FakeSpeechSynthesisClient client = new();

        SynthesisRunResult second = await new CueSynthesizer(client).SynthesizeAsync(requests, ToCache(first), CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(client.CallCount, Is.Zero);
            Assert.That(second.AzureRequests, Is.Zero);
            Assert.That(second.Synthesized, Is.Empty);
            Assert.That(second.Failure, Is.Null);
        }
    }

    [Test]
    public async Task SynthesizeAsync_OneCueChanged_RequestsOnlyThatCueAsync() {
        string[] before = Sentences(10);
        string[] after = Sentences(10);
        after[3] = "A rewritten fourth sentence appears here.";
        IReadOnlyList<CueRequest> originalRequests = BuildRequests(before);
        IReadOnlyList<CueRequest> changedRequests = BuildRequests(after);
        SynthesisRunResult original = await new CueSynthesizer(new FakeSpeechSynthesisClient())
            .SynthesizeAsync(originalRequests, NoCache, CancellationToken.None);
        FakeSpeechSynthesisClient client = new();

        SynthesisRunResult incremental = await new CueSynthesizer(client)
            .SynthesizeAsync(changedRequests, ToCache(original), CancellationToken.None);
        SynthesisRunResult fresh = await new CueSynthesizer(new FakeSpeechSynthesisClient())
            .SynthesizeAsync(changedRequests, NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(client.CallCount, Is.EqualTo(1));
            Assert.That(incremental.Synthesized.Keys, Is.EqualTo(new[] { changedRequests[3].Key }));
            foreach (int index in Enumerable.Range(0, 10).Where(i => i != 3)) {
                Assert.That(changedRequests[index].Key, Is.EqualTo(originalRequests[index].Key));
                Assert.That(fresh.Synthesized[changedRequests[index].Key].Pcm.Span.SequenceEqual(
                    original.Synthesized[originalRequests[index].Key].Pcm.Span), Is.True);
            }
        }
    }

    [Test]
    public async Task SynthesizeAsync_IdenticalSsmlInOneEpisode_RequestsOnceAsync() {
        IReadOnlyList<CueRequest> requests = BuildRequests(["Same words here.", "Different words follow.", "Same words here."]);
        FakeSpeechSynthesisClient client = new();

        SynthesisRunResult result = await new CueSynthesizer(client).SynthesizeAsync(requests, NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(requests[0].Key, Is.EqualTo(requests[2].Key));
            Assert.That(client.CallCount, Is.EqualTo(2));
            Assert.That(result.AzureRequests, Is.EqualTo(2));
            Assert.That(result.Synthesized, Has.Count.EqualTo(2));
        }
    }

    [Test]
    public async Task SynthesizeAsync_NonTransientFailureOnOneCue_ReturnsFailureAndKeepsCompletedCuesAsync() {
        IReadOnlyList<CueRequest> requests = BuildRequests(Sentences(10));
        FakeSpeechSynthesisClient client = new() { FailMarker = "number 5 " };

        SynthesisRunResult result = await new CueSynthesizer(client).SynthesizeAsync(requests, NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(result.Failure, Is.Not.Null);
            Assert.That(result.Failure!.CueIndex, Is.EqualTo(5));
            Assert.That(result.Failure.ErrorCode, Is.EqualTo("AuthenticationFailure"));
            Assert.That(result.Synthesized.Keys, Is.SubsetOf(requests.Select(request => request.Key)));
            Assert.That(result.Synthesized.ContainsKey(requests[4].Key), Is.False);
            Assert.That(result.Synthesized, Is.Not.Empty);
        }
    }

    [Test]
    public async Task SynthesizeAsync_OddPcmLength_FailsCueWithoutKeepingAudioAsync() {
        IReadOnlyList<CueRequest> requests = BuildRequests(Sentences(3));
        FakeSpeechSynthesisClient client = new() { OddBytesMarker = "number 2 " };

        SynthesisRunResult result = await new CueSynthesizer(client).SynthesizeAsync(requests, NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(result.Failure!.CueIndex, Is.EqualTo(2));
            Assert.That(result.Failure.ErrorCode, Is.EqualTo("OddPcmLength"));
            Assert.That(result.Synthesized.ContainsKey(requests[1].Key), Is.False);
        }
    }

    [Test]
    public async Task SynthesizeAsync_TransientFailure_RetriesThreeTimesAsync() {
        FailingClient client = new(true);
        CueSynthesizer synthesizer = new(client, new RequestRateLimiter(null, new FakeThrottleClock()));

        SynthesisRunResult result = await synthesizer.SynthesizeAsync(BuildRequests(["Hello."]), NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(client.Calls, Is.EqualTo(4));
            Assert.That(result.Failure, Is.Not.Null);
            Assert.That(result.AzureRequests, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task SynthesizeAsync_TransientNon429_UsesFixedBackoffThroughClockAsync() {
        FailingClient client = new(true);
        FakeThrottleClock clock = new();

        SynthesisRunResult result = await new CueSynthesizer(client, new RequestRateLimiter(null, clock))
            .SynthesizeAsync(BuildRequests(["Hello."]), NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(clock.Delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8) }));
            Assert.That(client.Calls, Is.EqualTo(4));
            Assert.That(result.Failure, Is.Not.Null);
            Assert.That(result.RateLimitedResponses, Is.Zero);
        }
    }

    [Test]
    public async Task SynthesizeAsync_RateLimitedOnce_WaitsOneWindowPlusMarginAsync() {
        FakeThrottleClock clock = new();
        FakeSpeechSynthesisClient client = new() { RateLimitedCalls = 1 };

        SynthesisRunResult result = await new CueSynthesizer(client, new RequestRateLimiter(null, clock))
            .SynthesizeAsync(BuildRequests(["Hello."]), NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(clock.Delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(61) }));
            Assert.That(client.CallCount, Is.EqualTo(2));
            Assert.That(result.RateLimitedResponses, Is.EqualTo(1));
            Assert.That(result.AzureRequests, Is.EqualTo(1));
            Assert.That(result.Failure, Is.Null);
        }
    }

    [Test]
    public async Task SynthesizeAsync_RateLimitedSixTimes_FailsWithTooManyRequestsAsync() {
        FakeThrottleClock clock = new();
        FakeSpeechSynthesisClient client = new() { RateLimitedCalls = int.MaxValue };

        SynthesisRunResult result = await new CueSynthesizer(client, new RequestRateLimiter(null, clock))
            .SynthesizeAsync(BuildRequests(["Hello."]), NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(client.CallCount, Is.EqualTo(6));
            Assert.That(result.Failure!.ErrorCode, Is.EqualTo("TooManyRequests"));
            Assert.That(clock.Delays, Is.EqualTo(Enumerable.Repeat(TimeSpan.FromSeconds(61), 5)));
            Assert.That(result.RateLimitedResponses, Is.EqualTo(6));
        }
    }

    [Test]
    public async Task SynthesizeAsync_RateLimitedThenSuccess_OtherWorkersAlsoWaitAsync() {
        FakeThrottleClock clock = new(holdDelays: true);
        DateTimeOffset start = clock.UtcNow;
        FakeSpeechSynthesisClient client = new() { RateLimitedCalls = 1, Clock = clock };

        Task<SynthesisRunResult> run = new CueSynthesizer(client, new RequestRateLimiter(null, clock))
            .SynthesizeAsync(BuildRequests(Sentences(8)), NoCache, CancellationToken.None);
        // 第一個工作者收到 429 並進入等待；其餘三個工作者在送出第一個請求之前，也必須等到封鎖解除
        await WaitUntilAsync(() => clock.Delays.Count >= 4);
        int callsDuringBlock = client.CallCount;
        clock.ReleaseDelays();
        SynthesisRunResult result = await run;

        DateTimeOffset unblocked = start + TimeSpan.FromSeconds(61);
        DateTimeOffset[] timestamps = client.Timestamps!.ToArray();
        using (Assert.EnterMultipleScope()) {
            Assert.That(callsDuringBlock, Is.EqualTo(1));
            Assert.That(clock.Delays, Is.EqualTo(Enumerable.Repeat(TimeSpan.FromSeconds(61), 4)));
            Assert.That(timestamps, Has.Length.EqualTo(9));
            Assert.That(timestamps.Count(item => item >= unblocked), Is.EqualTo(8));
            Assert.That(result.Failure, Is.Null);
            Assert.That(result.Synthesized, Has.Count.EqualTo(8));
            Assert.That(result.RateLimitedResponses, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task SynthesizeAsync_WithLimiter_SendsAtMostLimitPerWindowAsync() {
        FakeThrottleClock clock = new();
        FakeSpeechSynthesisClient client = new() { Clock = clock };

        SynthesisRunResult result = await new CueSynthesizer(client, new RequestRateLimiter(18, clock))
            .SynthesizeAsync(BuildRequests(Sentences(60)), NoCache, CancellationToken.None);

        DateTimeOffset[] sent = client.Timestamps!.Order().ToArray();
        TimeSpan window = TimeSpan.FromSeconds(60);
        int maxInWindow = sent.Max(start => sent.Count(item => item >= start && item < start + window));
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.Failure, Is.Null);
            Assert.That(sent, Has.Length.EqualTo(60));
            Assert.That(maxInWindow, Is.LessThanOrEqualTo(18));
        }
    }

    [Test]
    public async Task SynthesizeAsync_AuthenticationError_DoesNotRetryAsync() {
        FailingClient client = new();

        SynthesisRunResult result = await new CueSynthesizer(client).SynthesizeAsync(BuildRequests(["Hello."]), NoCache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(client.Calls, Is.EqualTo(1));
            Assert.That(result.Failure!.CueIndex, Is.EqualTo(1));
        }
    }

    private static string[] Sentences(int count) {
        return Enumerable.Range(1, count).Select(i => $"Sentence number {i} ends here.").ToArray();
    }

    private static IReadOnlyList<CueRequest> BuildRequests(string[] sentences) {
        XElement voice = new(Ssml + "voice", new XAttribute("name", "en-US-AvaNeural"), string.Join(" ", sentences));
        EpisodeDocument episode = new(Ssml + "speak", [], [new VoiceBlock(voice)]);
        return new CueRequestBuilder().Build(episode);
    }

    private static IReadOnlyDictionary<string, ReadOnlyMemory<byte>> ToCache(SynthesisRunResult result) {
        return result.Synthesized.ToDictionary(pair => pair.Key, pair => pair.Value.Pcm);
    }

    private static async Task WaitUntilAsync(Func<bool> condition) {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition()) {
            if (DateTime.UtcNow > deadline) {
                throw new TimeoutException("The expected state was not reached within 10 seconds.");
            }
            await Task.Delay(5);
        }
    }

    private sealed class FailingClient(bool transient = false) : ISpeechSynthesisClient {
        public int Calls { get; private set; }

        public Task<SynthesisOutcome> SynthesizeSsmlAsync(string ssml, CancellationToken cancellationToken) {
            Calls++;
            return Task.FromResult(new SynthesisOutcome(SynthesisStatus.Canceled, ReadOnlyMemory<byte>.Empty, TimeSpan.Zero, transient.ToString(), transient));
        }
    }
}
