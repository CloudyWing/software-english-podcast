using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class FakeSpeechSynthesisClient : ISpeechSynthesisClient {
    private readonly ConcurrentQueue<string> requests = new();
    private readonly ConcurrentQueue<DateTimeOffset> timestamps = new();
    private int callCount;

    public int CallCount => Volatile.Read(ref callCount);

    public IReadOnlyCollection<string> Requests => requests;

    public string? LeadingSilenceMarker { get; init; }

    public int LeadingSilenceMs { get; init; }

    public string? DurationOffsetMarker { get; init; }

    public int DurationOffsetMs { get; init; }

    public string? FailMarker { get; init; }

    public string FailErrorCode { get; init; } = "AuthenticationFailure";

    public bool FailTransient { get; init; }

    public string? OddBytesMarker { get; init; }

    /// <summary>
    /// 取得或設定前幾次呼叫要回傳 429 的次數；<see cref="int.MaxValue" /> 代表恆回傳 429。
    /// </summary>
    public int RateLimitedCalls { get; init; }

    public IThrottleClock? Clock { get; init; }

    public IReadOnlyList<DateTimeOffset>? Timestamps => Clock is null ? null : timestamps.ToArray();

    public Task<SynthesisOutcome> SynthesizeSsmlAsync(string ssml, CancellationToken cancellationToken) {
        int call = Interlocked.Increment(ref callCount);
        requests.Enqueue(ssml);
        if (Clock is not null) {
            timestamps.Enqueue(Clock is FakeThrottleClock fake ? fake.LastReadOnThisThread : Clock.UtcNow);
        }
        if (call <= RateLimitedCalls) {
            return Task.FromResult(new SynthesisOutcome(SynthesisStatus.Canceled, ReadOnlyMemory<byte>.Empty, TimeSpan.Zero,
                RateLimitClassifier.RateLimitedErrorCode, true, true));
        }
        if (FailMarker is not null && ssml.Contains(FailMarker, StringComparison.Ordinal)) {
            return Task.FromResult(new SynthesisOutcome(SynthesisStatus.Canceled, ReadOnlyMemory<byte>.Empty, TimeSpan.Zero,
                FailErrorCode, FailTransient));
        }

        int frequency = 300 + SHA256.HashData(Encoding.UTF8.GetBytes(ssml))[0];
        int leading = LeadingSilenceMarker is not null && ssml.Contains(LeadingSilenceMarker, StringComparison.Ordinal)
            ? LeadingSilenceMs * 24
            : 0;
        int bodySamples = 12000 + ssml.Length * 8;
        int samples = leading + bodySamples;
        byte[] pcm = new byte[samples * 2];
        for (int i = leading + 1200; i < samples - 1200; i++) {
            short sample = (short)(Math.Sin(i * 2 * Math.PI * frequency / 24000) * 9000);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), sample);
        }
        if (OddBytesMarker is not null && ssml.Contains(OddBytesMarker, StringComparison.Ordinal)) {
            pcm = pcm[..^1];
        }
        double offset = DurationOffsetMarker is not null && ssml.Contains(DurationOffsetMarker, StringComparison.Ordinal)
            ? DurationOffsetMs
            : 0;
        return Task.FromResult(new SynthesisOutcome(SynthesisStatus.Completed, pcm,
            TimeSpan.FromMilliseconds(samples / 24.0 + offset), null, false));
    }
}
