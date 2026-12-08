using PodcastSynthesis.Caching;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Estimation;

public sealed class CharacterEstimator {
    public EpisodeEstimate Estimate(string episode, IReadOnlyList<CueRequest> requests, CueCache cache) {
        List<CueRequest> unique = requests.DistinctBy(request => request.Key).ToList();
        List<CueRequest> calls = unique.Where(request => !cache.Entries.ContainsKey(request.Key)).ToList();
        return new EpisodeEstimate(
            episode,
            requests.Count,
            requests.Sum(request => (long)request.Characters),
            unique.Count,
            unique.Count - calls.Count,
            calls.Count,
            calls.Sum(request => (long)request.Characters)
        );
    }
}
