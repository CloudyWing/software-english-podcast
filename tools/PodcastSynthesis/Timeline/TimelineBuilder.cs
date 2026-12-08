using PodcastSynthesis.Pipeline;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Timeline;

public sealed class TimelineBuilder {
    public CueTimeline Build(IReadOnlyList<CueAudio> audio) {
        List<CueTiming> timings = [];
        long position = 0;
        foreach (CueAudio item in audio) {
            if (item.Pcm.Length % SynthesisThresholds.BytesPerSample != 0) {
                throw new InvalidDataException("PCM length must be even.");
            }
            long end = checked(position + item.Pcm.Length / SynthesisThresholds.BytesPerSample);
            timings.Add(new CueTiming(item.Cue, position, end));
            position = end;
        }
        return new CueTimeline(timings, position);
    }

    public static long ToMilliseconds(long samples) {
        return checked((samples * 1000 + 12000) / SynthesisThresholds.SampleRate);
    }
}
