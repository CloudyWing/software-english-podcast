using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using PodcastSynthesis.Pipeline;

namespace PodcastSynthesis.Synthesis;

public sealed class CueSynthesizer {
    private readonly ISpeechSynthesisClient client;
    private readonly RequestRateLimiter limiter;

    public CueSynthesizer(ISpeechSynthesisClient client, RequestRateLimiter? limiter = null) {
        this.client = client;
        this.limiter = limiter ?? new RequestRateLimiter(null, new SystemThrottleClock());
    }

    public async Task<SynthesisRunResult> SynthesizeAsync(
        IReadOnlyList<CueRequest> requests,
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> cached,
        CancellationToken cancellationToken
    ) {
        HashSet<string> seen = [];
        ConcurrentQueue<CueRequest> pending = new(
            requests.Where(request => !cached.ContainsKey(request.Key) && seen.Add(request.Key))
        );
        ConcurrentDictionary<string, SynthesizedCue> synthesized = new();
        List<CueFailure> failures = [];
        StrongBox<int> rateLimited = new();
        int dispatched = 0;
        int stopped = 0;

        async Task WorkAsync() {
            while (Volatile.Read(ref stopped) == 0 && pending.TryDequeue(out CueRequest? request)) {
                Interlocked.Increment(ref dispatched);
                (SynthesizedCue? cue, string? errorCode) = await SynthesizeOneAsync(request, rateLimited, cancellationToken).ConfigureAwait(false);
                if (cue is not null) {
                    synthesized[request.Key] = cue;
                    continue;
                }
                lock (failures) {
                    failures.Add(new CueFailure(request.Cue.Index, errorCode ?? "EmptyAudio"));
                }
                Volatile.Write(ref stopped, 1);
            }
        }

        await Task.WhenAll(Enumerable.Range(0, SynthesisThresholds.MaxParallelism).Select(_ => WorkAsync()))
            .ConfigureAwait(false);
        CueFailure? failure = failures.OrderBy(item => item.CueIndex).FirstOrDefault();
        return new SynthesisRunResult(synthesized, failure, dispatched, Volatile.Read(ref rateLimited.Value));
    }

    private async Task<(SynthesizedCue? Cue, string? ErrorCode)> SynthesizeOneAsync(
        CueRequest request,
        StrongBox<int> rateLimited,
        CancellationToken cancellationToken
    ) {
        int rateLimitRetries = 0;
        int transientRetries = 0;
        while (true) {
            // 每次嘗試（含重試）都消耗服務端配額，因此每次都先取得發送名額
            await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            SynthesisOutcome outcome;
            try {
                outcome = await client.SynthesizeSsmlAsync(request.Ssml, cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception exception) {
                bool transient = exception is TimeoutException or IOException;
                outcome = new SynthesisOutcome(SynthesisStatus.Canceled, ReadOnlyMemory<byte>.Empty, TimeSpan.Zero, exception.Message, transient);
            }
            if (outcome.Status == SynthesisStatus.Completed && !outcome.Pcm.IsEmpty) {
                if (outcome.Pcm.Length % SynthesisThresholds.BytesPerSample != 0) {
                    return (null, "OddPcmLength");
                }
                return (new SynthesizedCue(outcome.Pcm, outcome.ReportedDuration), null);
            }
            if (outcome.IsRateLimited) {
                Interlocked.Increment(ref rateLimited.Value);
                if (rateLimitRetries >= SynthesisThresholds.RateLimitRetryCount) {
                    return (null, RateLimitClassifier.RateLimitedErrorCode);
                }
                rateLimitRetries++;
                // 等待由下一次迴圈的 WaitAsync 完成；封鎖狀態由全部工作者共用
                limiter.RegisterRateLimited();
                continue;
            }
            if (transientRetries >= SynthesisThresholds.RetryCount || (!outcome.IsTransient && !outcome.Pcm.IsEmpty)
                || (outcome.Status == SynthesisStatus.Canceled && !outcome.IsTransient)) {
                return (null, outcome.ErrorCode);
            }
            await limiter.DelayAsync(TimeSpan.FromSeconds(2 << transientRetries), cancellationToken).ConfigureAwait(false);
            transientRetries++;
        }
    }
}
