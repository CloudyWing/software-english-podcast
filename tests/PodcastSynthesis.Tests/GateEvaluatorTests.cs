using System.Buffers.Binary;
using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;
using PodcastSynthesis.Pipeline;
using PodcastSynthesis.Synthesis;
using PodcastSynthesis.Timeline;

namespace PodcastSynthesis.Tests;

public sealed class GateEvaluatorTests {
    private const int Body = 4800;
    private const int SamplesPerMs = SynthesisThresholds.SampleRate / 1000;
    private const int WarnSamples = SynthesisThresholds.SilenceWarnMs * SamplesPerMs;
    private const int FailSamples = SynthesisThresholds.SilenceFailMs * SamplesPerMs;

    [TestCase(WarnSamples, GateStatus.Pass)]
    [TestCase(WarnSamples + 1, GateStatus.Warn)]
    [TestCase(FailSamples, GateStatus.Warn)]
    [TestCase(FailSamples + 1, GateStatus.Fail)]
    public void Evaluate_LeadingSilence_ClassifiesA3AtBoundaries(int leadingSamples, GateStatus expected) {
        IReadOnlyList<CueAudio> audio = [Audio(1, leadingSamples, Body, 100)];

        GateResult a3 = Evaluate(audio, Concat(audio)).Gates.Single(gate => gate.GateId == "A3");

        Assert.That(a3.Status, Is.EqualTo(expected));
    }

    [TestCase(SynthesisThresholds.DurationToleranceMs, GateStatus.Pass)]
    [TestCase(SynthesisThresholds.DurationToleranceMs + 0.5, GateStatus.Fail)]
    [TestCase(SynthesisThresholds.DurationToleranceMs + 1, GateStatus.Fail)]
    [TestCase(-995.0, GateStatus.Pass)]
    [TestCase(-SynthesisThresholds.DurationToleranceMs, GateStatus.Pass)]
    [TestCase(-(SynthesisThresholds.DurationToleranceMs + 1), GateStatus.Pass)]
    public void Evaluate_ReportedDurationOffset_ClassifiesA4OnlyWhenPcmIsShorter(double offsetMs, GateStatus expected) {
        IReadOnlyList<CueAudio> audio = [Audio(1, 100, Body, 100, offsetMs)];

        GateResult a4 = Evaluate(audio, Concat(audio)).Gates.Single(gate => gate.GateId == "A4");

        Assert.That(a4.Status, Is.EqualTo(expected));
    }

    [TestCase(576, GateStatus.Pass)]
    [TestCase(577, GateStatus.Fail)]
    [TestCase(-576, GateStatus.Pass)]
    [TestCase(-577, GateStatus.Fail)]
    public void Evaluate_DecodedSampleDifference_ClassifiesA5AtBoundaries(int extraSamples, GateStatus expected) {
        IReadOnlyList<CueAudio> audio = [Audio(1, 100, Body, 100)];
        byte[] original = Concat(audio);
        byte[] decoded = extraSamples >= 0
            ? original.Concat(new byte[extraSamples * 2]).ToArray()
            : original[..(original.Length + extraSamples * 2)];

        GateResult a5 = Evaluate(audio, decoded).Gates.Single(gate => gate.GateId == "A5");

        Assert.That(a5.Status, Is.EqualTo(expected));
    }

    [TestCase(SynthesisThresholds.OnsetToleranceSamples, GateStatus.Pass)]
    [TestCase(SynthesisThresholds.OnsetToleranceSamples + 1, GateStatus.Fail)]
    public void Evaluate_OnsetShift_ClassifiesA6AtBoundaries(int shiftSamples, GateStatus expected) {
        IReadOnlyList<CueAudio> audio = [Audio(1, 100, Body, 100)];
        byte[] decoded = new byte[shiftSamples * 2].Concat(Concat(audio)).ToArray();

        GateResult a6 = Evaluate(audio, decoded).Gates.Single(gate => gate.GateId == "A6");

        Assert.That(a6.Status, Is.EqualTo(expected));
    }

    [Test]
    public void Evaluate_ConsistentTimeline_PassesA1AndA2() {
        IReadOnlyList<CueAudio> audio = [Audio(1, 100, Body, 100), Audio(2, 100, Body + 7, 100), Audio(3, 100, Body + 13, 100)];

        GateEvaluation evaluation = Evaluate(audio, Concat(audio));

        using (Assert.EnterMultipleScope()) {
            Assert.That(evaluation.Gates.Single(gate => gate.GateId == "A1").Status, Is.EqualTo(GateStatus.Pass));
            Assert.That(evaluation.Gates.Single(gate => gate.GateId == "A2").Status, Is.EqualTo(GateStatus.Pass));
            Assert.That(evaluation.FailedGates, Is.Empty);
        }
    }

    [Test]
    public void Evaluate_GapBetweenCues_FailsA2() {
        IReadOnlyList<CueAudio> audio = [Audio(1, 100, Body, 100), Audio(2, 100, Body, 100)];
        CueTimeline built = new TimelineBuilder().Build(audio);
        CueTimeline gapped = new([built.Cues[0], built.Cues[1] with { StartSample = built.Cues[1].StartSample + 24 }], built.TotalSamples);

        GateEvaluation evaluation = new GateEvaluator().Evaluate(gapped, audio, Concat(audio));

        Assert.That(evaluation.FailedGates, Does.Contain("A2"));
    }

    [Test]
    public void Evaluate_NonPositiveCueDuration_FailsA2() {
        IReadOnlyList<CueAudio> audio = [Audio(1, 0, 10, 0)];

        GateEvaluation evaluation = Evaluate(audio, Concat(audio));

        Assert.That(evaluation.FailedGates, Does.Contain("A2"));
    }

    [Test]
    public void Evaluate_MultipleViolations_ReportsEveryGate() {
        IReadOnlyList<CueAudio> audio = [Audio(1, FailSamples + SamplesPerMs, Body, 100, SynthesisThresholds.DurationToleranceMs + 60)];
        byte[] decoded = new byte[(SynthesisThresholds.OnsetToleranceSamples + 1000) * 2].Concat(Concat(audio)).ToArray();

        GateEvaluation evaluation = Evaluate(audio, decoded);

        Assert.That(evaluation.FailedGates, Is.EqualTo(new[] { "A3", "A4", "A5", "A6" }));
    }

    private static GateEvaluation Evaluate(IReadOnlyList<CueAudio> audio, byte[] decoded) {
        CueTimeline timeline = new TimelineBuilder().Build(audio);
        return new GateEvaluator().Evaluate(timeline, audio, decoded);
    }

    private static byte[] Concat(IReadOnlyList<CueAudio> audio) {
        return audio.SelectMany(item => item.Pcm.ToArray()).ToArray();
    }

    private static CueAudio Audio(int index, int leadingSamples, int bodySamples, int trailingSamples, double durationOffsetMs = 0) {
        int samples = leadingSamples + bodySamples + trailingSamples;
        byte[] pcm = new byte[samples * 2];
        for (int i = leadingSamples; i < leadingSamples + bodySamples; i++) {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), 9000);
        }
        Cue cue = new(index, "voice", [], "text", [new XText("text")], 1);
        return new CueAudio(cue, pcm, TimeSpan.FromMilliseconds(samples / 24.0 + durationOffsetMs), false, $"key-{index}");
    }
}
