using PodcastSynthesis.Cues;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Estimation;

namespace PodcastSynthesis.Synthesis;

public sealed class CueRequestBuilder {
    public IReadOnlyList<CueRequest> Build(EpisodeDocument episode) {
        CueSegmenter segmenter = new();
        SsmlCueBuilder builder = new();
        List<CueRequest> requests = [];
        foreach (VoiceBlock voice in episode.Voices) {
            foreach (Cue cue in segmenter.Segment(voice, requests.Count + 1)) {
                string ssml = builder.Build(episode, voice, cue);
                requests.Add(new CueRequest(cue, ssml, CueCacheKey.Compute(ssml), BillableCharacterCounter.Count(ssml)));
            }
        }
        if (requests.Count == 0) {
            throw new ArgumentException("Episode has no speakable cues.");
        }
        return requests;
    }
}
