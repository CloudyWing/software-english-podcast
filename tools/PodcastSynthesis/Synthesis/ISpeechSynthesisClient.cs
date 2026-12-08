namespace PodcastSynthesis.Synthesis;

public interface ISpeechSynthesisClient {
    Task<SynthesisOutcome> SynthesizeSsmlAsync(string ssml, CancellationToken cancellationToken);
}
