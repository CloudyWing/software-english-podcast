using PodcastSynthesis.Audio;
using PodcastSynthesis.Reporting;
using PodcastSynthesis.Synthesis;
using PodcastSynthesis.Timeline;

namespace PodcastSynthesis.Pipeline;

public sealed class GateEvaluator {
    private const double ViolationFloor = SynthesisThresholds.TimelineToleranceMs + 1;
    private readonly SilenceAnalyzer silence = new();

    public GateEvaluation Evaluate(CueTimeline timeline, IReadOnlyList<CueAudio> audio, ReadOnlySpan<byte> decoded) {
        Worst a1 = new();
        Worst a2 = new();
        Worst a3 = new();
        Worst a4 = new();
        Worst a6 = new();
        bool a4Applicable = false;
        List<CueReport> cues = [];
        int count = timeline.Cues.Count;
        for (int i = 0; i < count; i++) {
            CueTiming timing = timeline.Cues[i];
            CueAudio item = audio[i];
            int index = item.Cue.Index;
            long samples = item.Pcm.Length / SynthesisThresholds.BytesPerSample;
            long startMs = TimelineBuilder.ToMilliseconds(timing.StartSample);
            long endMs = TimelineBuilder.ToMilliseconds(timing.EndSample);
            double pcmMs = samples * 1000.0 / SynthesisThresholds.SampleRate;

            a1.Add(Math.Abs(endMs - startMs - pcmMs), index);
            if (endMs <= startMs) {
                a2.Add(ViolationFloor + (startMs - endMs), index);
            }
            if (i == 0 && startMs != 0) {
                a2.Add(ViolationFloor + Math.Abs(startMs), index);
            }
            if (i + 1 < count) {
                long gap = timeline.Cues[i + 1].StartSample - timing.EndSample;
                if (gap != 0) {
                    a2.Add(ViolationFloor + Math.Abs(gap) * 1000.0 / SynthesisThresholds.SampleRate, index);
                }
            } else {
                double lastDeviation = Math.Abs(endMs - timeline.TotalSamples * 1000.0 / SynthesisThresholds.SampleRate);
                if (timing.EndSample != timeline.TotalSamples) {
                    lastDeviation += ViolationFloor + Math.Abs(timing.EndSample - timeline.TotalSamples) * 1000.0 / SynthesisThresholds.SampleRate;
                }
                a2.Add(lastDeviation, index);
            }

            (long leading, long trailing) = silence.Analyze(item.Pcm.Span);
            a3.Add(Math.Max(leading, trailing) * 1000.0 / SynthesisThresholds.SampleRate, index);

            double? reportedMs = item.ReportedDuration?.TotalMilliseconds;
            if (!item.FromCache && reportedMs is not null) {
                a4Applicable = true;
                a4.Add(Math.Max(0, reportedMs.Value - pcmMs), index);
            }

            int start = (int)Math.Min(timing.StartSample * SynthesisThresholds.BytesPerSample, decoded.Length);
            int end = (int)Math.Min(timing.EndSample * SynthesisThresholds.BytesPerSample, decoded.Length);
            long originalOnset = leading;
            long decodedOnset = silence.Analyze(decoded[start..Math.Max(start, end)]).Leading;
            a6.Add(Math.Abs(originalOnset - decodedOnset), index);

            cues.Add(new CueReport(index, item.Key, item.FromCache, timing.StartSample, timing.EndSample, startMs, endMs,
                leading, trailing, reportedMs, pcmMs, reportedMs is null || item.FromCache ? null : reportedMs.Value - pcmMs,
                originalOnset, decodedOnset, decodedOnset - originalOnset));
        }

        long decodedSamples = decoded.Length / SynthesisThresholds.BytesPerSample;
        long decodedDiff = decodedSamples - timeline.TotalSamples;
        bool oddDecoded = decoded.Length % SynthesisThresholds.BytesPerSample != 0;
        double a5Measured = Math.Abs(decodedDiff);

        List<GateResult> gates = [
            new GateResult("A1", a1.Value > SynthesisThresholds.TimelineToleranceMs ? GateStatus.Fail : GateStatus.Pass,
                a1.Value, SynthesisThresholds.TimelineToleranceMs, a1.Cue),
            new GateResult("A2", a2.Value > SynthesisThresholds.TimelineToleranceMs ? GateStatus.Fail : GateStatus.Pass,
                a2.Value, SynthesisThresholds.TimelineToleranceMs, a2.Cue),
            new GateResult("A3", a3.Value > SynthesisThresholds.SilenceFailMs ? GateStatus.Fail
                : a3.Value > SynthesisThresholds.SilenceWarnMs ? GateStatus.Warn : GateStatus.Pass,
                a3.Value, SynthesisThresholds.SilenceFailMs, a3.Cue),
            a4Applicable
                ? new GateResult("A4", a4.Value > SynthesisThresholds.DurationToleranceMs ? GateStatus.Fail : GateStatus.Pass,
                    a4.Value, SynthesisThresholds.DurationToleranceMs, a4.Cue)
                : new GateResult("A4", GateStatus.NotApplicable, null, SynthesisThresholds.DurationToleranceMs, null),
            new GateResult("A5", oddDecoded || a5Measured > SynthesisThresholds.Mp3FrameSamples ? GateStatus.Fail : GateStatus.Pass,
                a5Measured, SynthesisThresholds.Mp3FrameSamples, null),
            new GateResult("A6", a6.Value > SynthesisThresholds.OnsetToleranceSamples ? GateStatus.Fail : GateStatus.Pass,
                a6.Value, SynthesisThresholds.OnsetToleranceSamples, a6.Cue)
        ];
        return new GateEvaluation(gates, cues, decodedSamples, decodedDiff);
    }

    private sealed class Worst {
        public double Value { get; private set; }

        public int? Cue { get; private set; }

        public void Add(double value, int cueIndex) {
            if (Cue is null || value > Value) {
                Value = value;
                Cue = cueIndex;
            }
        }
    }
}
