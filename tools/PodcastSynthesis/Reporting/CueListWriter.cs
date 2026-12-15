using System.Text.Json;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Reporting;

public sealed class CueListWriter {
    public void Write(string path, string episodeName, EpisodeDocument episode) {
        List<object> output = [];
        foreach (CueRequest request in new CueRequestBuilder().Build(episode)) {
            Cue cue = request.Cue;
            output.Add(new {
                index = cue.Index,
                voice = cue.VoiceName,
                chain = cue.AncestorChain.Select(c => c.Name.ToString()),
                displayText = cue.DisplayText,
                ssml = request.Ssml,
                key = request.Key,
                characters = request.Characters,
                sourceLine = cue.SourceLine
            });
        }
        string json = JsonSerializer.Serialize(new { episode = episodeName, cues = output }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
