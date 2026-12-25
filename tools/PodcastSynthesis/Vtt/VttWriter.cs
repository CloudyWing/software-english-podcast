using System.Globalization;
using System.Text;
using PodcastSynthesis.Timeline;

namespace PodcastSynthesis.Vtt;

public sealed class VttWriter(VttCueSplitter? splitter = null) {
    public Task WriteAsync(string path, CueTimeline timeline, CancellationToken cancellationToken) {
        return WriteAsync(path, timeline, new Dictionary<int, string>(), cancellationToken);
    }

    public async Task WriteAsync(
        string path,
        CueTimeline timeline,
        IReadOnlyDictionary<int, string> translations,
        CancellationToken cancellationToken
    ) {
        StringBuilder output = new("WEBVTT\n\n");
        int index = 0;
        VttCueSplitter cueSplitter = splitter ?? new VttCueSplitter();
        foreach (CueTiming timing in timeline.Cues) {
            foreach (VttCue cue in cueSplitter.Split(timing, translations.GetValueOrDefault(timing.Cue.Index))) {
                long start = TimelineBuilder.ToMilliseconds(cue.StartSample);
                long end = TimelineBuilder.ToMilliseconds(cue.EndSample);
                output.Append(++index).Append('\n').Append(Format(start)).Append(" --> ").Append(Format(end)).Append('\n')
                    .Append(cue.Text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
                    .Replace(">", "&gt;", StringComparison.Ordinal)).Append("\n\n");
            }
        }
        await File.WriteAllTextAsync(path, output.ToString(), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }

    private static string Format(long milliseconds) {
        long hours = milliseconds / 3600000;
        return string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{milliseconds / 60000 % 60:00}:{milliseconds / 1000 % 60:00}.{milliseconds % 1000:000}");
    }
}
