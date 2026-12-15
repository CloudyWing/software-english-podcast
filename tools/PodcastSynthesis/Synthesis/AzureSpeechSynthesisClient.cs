using Microsoft.CognitiveServices.Speech;

namespace PodcastSynthesis.Synthesis;

public sealed class AzureSpeechSynthesisClient : ISpeechSynthesisClient {
    public async Task<SynthesisOutcome> SynthesizeSsmlAsync(string ssml, CancellationToken cancellationToken) {
        string? key = Environment.GetEnvironmentVariable("SPEECH_KEY");
        string? region = Environment.GetEnvironmentVariable("SPEECH_REGION");
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(region)) {
            return new SynthesisOutcome(SynthesisStatus.Canceled, ReadOnlyMemory<byte>.Empty, TimeSpan.Zero, "Missing credentials", false);
        }

        SpeechConfig config = SpeechConfig.FromSubscription(key, region);
        config.SetSpeechSynthesisOutputFormat(SpeechSynthesisOutputFormat.Raw24Khz16BitMonoPcm);
        using SpeechSynthesizer synthesizer = new(config, null);
        using SpeechSynthesisResult result = await synthesizer.SpeakSsmlAsync(ssml).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (result.Reason == ResultReason.SynthesizingAudioCompleted) {
            return new SynthesisOutcome(SynthesisStatus.Completed, result.AudioData, result.AudioDuration, null, false);
        }
        SpeechSynthesisCancellationDetails details = SpeechSynthesisCancellationDetails.FromResult(result);
        if (RateLimitClassifier.IsRateLimited(details.ErrorCode.ToString(), details.ErrorDetails)) {
            return new SynthesisOutcome(SynthesisStatus.Canceled, ReadOnlyMemory<byte>.Empty, TimeSpan.Zero,
                RateLimitClassifier.RateLimitedErrorCode, true, true);
        }
        bool transient = details.ErrorCode is CancellationErrorCode.ConnectionFailure
            or CancellationErrorCode.ServiceTimeout or CancellationErrorCode.ServiceUnavailable;
        return new SynthesisOutcome(SynthesisStatus.Canceled, ReadOnlyMemory<byte>.Empty, TimeSpan.Zero,
            details.ErrorCode.ToString(), transient);
    }
}
