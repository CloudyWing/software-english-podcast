using System.Text.Json;
using NUnit.Framework;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Caching;
using PodcastSynthesis.Pipeline;
using PodcastSynthesis.Synthesis;
using PodcastSynthesis.Timeline;
using PodcastSynthesis.Vtt;

namespace PodcastSynthesis.Tests;

public sealed class SynthesisPipelineTests {
    private const string ThreeSentences = "<speak xmlns=\"http://www.w3.org/2001/10/synthesis\" version=\"1.0\" xml:lang=\"en-US\">"
        + "<voice name=\"en-US-AvaNeural\">First sentence. Second sentence. Third sentence.</voice></speak>";

    private TestWorkspace workspace = null!;
    private string input = null!;
    private string mp3 = null!;
    private string vtt = null!;
    private string report = null!;

    [SetUp]
    public async Task SetUpAsync() {
        workspace = new TestWorkspace();
        input = workspace.PathOf("input.xml");
        mp3 = workspace.PathOf("output.mp3");
        vtt = workspace.PathOf("output.vtt");
        report = workspace.PathOf("output.report.json");
        await File.WriteAllTextAsync(input, ThreeSentences);
    }

    [TearDown]
    public void TearDown() {
        workspace.Dispose();
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_AllGatesPass_ExitsZeroWithMeasurementsAsync() {
        PipelineResult result = await new SynthesisPipeline(new FakeSpeechSynthesisClient(), new FfmpegMp3Encoder())
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        JsonElement root = json.RootElement;
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.Zero);
            Assert.That(result.FailedGates, Is.Empty);
            Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("pass"));
            Assert.That(root.GetProperty("exitCode").GetInt32(), Is.Zero);
            Assert.That(root.GetProperty("failedGates").GetArrayLength(), Is.Zero);
            Assert.That(root.GetProperty("totals").TryGetProperty("decodedSampleDiff", out _), Is.True);
            Assert.That(root.GetProperty("totals").GetProperty("totalSamples").GetInt64(), Is.GreaterThan(0));
            foreach (string gate in new[] { "A1", "A2", "A3", "A4", "A5", "A6" }) {
                Assert.That(root.GetProperty("gates").GetProperty(gate).GetProperty("status").GetString(), Is.EqualTo("pass"), gate);
            }
            foreach (JsonElement cue in root.GetProperty("cues").EnumerateArray()) {
                Assert.That(cue.TryGetProperty("leadingSilenceSamples", out _), Is.True);
                Assert.That(cue.TryGetProperty("trailingSilenceSamples", out _), Is.True);
                Assert.That(cue.TryGetProperty("durationDiffMs", out _), Is.True);
                Assert.That(cue.TryGetProperty("onsetDiffSamples", out _), Is.True);
            }
        }
        string vttText = await File.ReadAllTextAsync(vtt);
        Assert.That(vttText, Does.Contain("First sentence.").And.Contain("Second sentence.").And.Contain("Third sentence."));
        JsonElement[] cues = root.GetProperty("cues").EnumerateArray().ToArray();
        Assert.That(cues, Has.Length.EqualTo(3));
        Assert.That(cues[0].GetProperty("startSample").GetInt64(), Is.Zero);
        Assert.That(cues[0].GetProperty("endSample").GetInt64(), Is.EqualTo(cues[1].GetProperty("startSample").GetInt64()));
        Assert.That(cues[2].GetProperty("endSample").GetInt64(), Is.EqualTo(root.GetProperty("totals").GetProperty("totalSamples").GetInt64()));
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_CaptionInstructions_WritesBilingualVttAsync() {
        await File.WriteAllTextAsync(input, ThreeSentences.Replace(
            "</voice>", "<?caption-zh 第一句。?><?caption-zh 第二句。?><?caption-zh 第三句。?></voice>", StringComparison.Ordinal));

        PipelineResult result = await new SynthesisPipeline(new FakeSpeechSynthesisClient(), new FfmpegMp3Encoder())
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        string vttText = await File.ReadAllTextAsync(vtt);
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.Zero);
            Assert.That(vttText, Does.Contain("First sentence.\n第一句。").And.Contain("Third sentence.\n第三句。"));
            Assert.That(await File.ReadAllTextAsync(report), Does.Not.Contain("第一句"));
        }
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_LongLeadingSilence_KeepsOutputsAndFailsA3Async() {
        FakeSpeechSynthesisClient client = new() { LeadingSilenceMarker = "Second", LeadingSilenceMs = SynthesisThresholds.SilenceFailMs + 100 };

        PipelineResult result = await new SynthesisPipeline(client, new FfmpegMp3Encoder())
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        JsonElement a3 = json.RootElement.GetProperty("gates").GetProperty("A3");
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.EqualTo(3));
            Assert.That(File.Exists(mp3) && File.Exists(vtt) && File.Exists(report), Is.True);
            Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("gate-failed"));
            Assert.That(json.RootElement.GetProperty("failedGates").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(new[] { "A3" }));
            Assert.That(a3.GetProperty("status").GetString(), Is.EqualTo("fail"));
            Assert.That(a3.GetProperty("worstCueIndex").GetInt32(), Is.EqualTo(2));
            Assert.That(a3.GetProperty("measured").GetDouble(), Is.GreaterThanOrEqualTo(SynthesisThresholds.SilenceFailMs + 100));
        }
    }

    [TestCase("A1")]
    [TestCase("A4")]
    [TestCase("A5")]
    [TestCase("A6")]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_SingleGateInjected_FailsOnlyThatGateAsync(string gate) {
        FakeSpeechSynthesisClient client = gate == "A4"
            ? new FakeSpeechSynthesisClient { DurationOffsetMarker = "Second", DurationOffsetMs = 50 }
            : new FakeSpeechSynthesisClient();
        IMp3Encoder encoder = gate switch {
            "A5" => new AlteringMp3Encoder(pcm => pcm[..^2000]),
            "A6" => new AlteringMp3Encoder(pcm => new byte[6000].Concat(pcm[..^6000]).ToArray()),
            _ => new FfmpegMp3Encoder()
        };
        Func<IReadOnlyList<CueAudio>, CueTimeline>? timeline = gate == "A1" ? ShiftSecondCueEnd : null;

        PipelineResult result = await new SynthesisPipeline(client, encoder, timeline)
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.EqualTo(3));
            Assert.That(json.RootElement.GetProperty("failedGates").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(new[] { gate }));
            Assert.That(File.Exists(mp3) && File.Exists(vtt) && File.Exists(report), Is.True);
            foreach (JsonProperty property in json.RootElement.GetProperty("gates").EnumerateObject()) {
                Assert.That(property.Value.GetProperty("status").GetString(), Is.EqualTo(property.Name == gate ? "fail" : "pass"), property.Name);
            }
        }
    }

    [Test]
    public async Task RunAsync_NonTransientSynthesisError_ReportsFailureWithoutMediaAsync() {
        FakeSpeechSynthesisClient client = new() { FailMarker = "Second" };

        PipelineResult result = await new SynthesisPipeline(client, new FfmpegMp3Encoder())
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.EqualTo(4));
            Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("synthesis-failed"));
            Assert.That(json.RootElement.GetProperty("failure").GetProperty("cueIndex").GetInt32(), Is.EqualTo(2));
            Assert.That(File.Exists(mp3), Is.False);
            Assert.That(File.Exists(vtt), Is.False);
            Assert.That(Directory.GetFiles(workspace.Folder, "*.tmp"), Is.Empty);
        }
    }

    [Test]
    public async Task RunAsync_EncoderFails_ReportsEncodeFailedWithoutMediaAsync() {
        PipelineResult result = await new SynthesisPipeline(new FakeSpeechSynthesisClient(), new ThrowingMp3Encoder())
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.EqualTo(5));
            Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("encode-failed"));
            Assert.That(File.Exists(mp3), Is.False);
            Assert.That(File.Exists(vtt), Is.False);
            Assert.That(Directory.GetFiles(workspace.Folder, "*.tmp"), Is.Empty);
        }
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_SecondRunWithCache_MakesNoRequestsAndKeepsTimelineAsync() {
        string episodeInput = await WriteEpisodeInputAsync();
        string cache = workspace.PathOf("cache");
        FakeSpeechSynthesisClient client = new();
        SynthesisPipeline pipeline = new(client, new FfmpegMp3Encoder());
        string secondReport = workspace.PathOf("second.report.json");

        PipelineResult first = await pipeline.RunAsync(episodeInput, mp3, vtt, report, cache, CancellationToken.None);
        int callsAfterFirst = client.CallCount;
        PipelineResult second = await pipeline.RunAsync(
            episodeInput, workspace.PathOf("second.mp3"), workspace.PathOf("second.vtt"), secondReport, cache, CancellationToken.None);

        using JsonDocument firstJson = await ReadReportAsync();
        using JsonDocument secondJson = JsonDocument.Parse(await File.ReadAllTextAsync(secondReport));
        JsonElement[] firstCues = firstJson.RootElement.GetProperty("cues").EnumerateArray().ToArray();
        JsonElement[] secondCues = secondJson.RootElement.GetProperty("cues").EnumerateArray().ToArray();
        using (Assert.EnterMultipleScope()) {
            Assert.That(first.ExitCode, Is.Zero);
            Assert.That(second.ExitCode, Is.Zero);
            Assert.That(callsAfterFirst, Is.EqualTo(3));
            Assert.That(firstJson.RootElement.GetProperty("characters").GetProperty("azureRequests").GetInt32(), Is.EqualTo(3));
            Assert.That(firstJson.RootElement.GetProperty("characters").GetProperty("estimatedAll").GetInt64(), Is.GreaterThan(0));
            Assert.That(firstJson.RootElement.GetProperty("characters").GetProperty("estimatedAzure").GetInt64(),
                Is.EqualTo(firstJson.RootElement.GetProperty("characters").GetProperty("estimatedAll").GetInt64()));
            Assert.That(secondJson.RootElement.GetProperty("characters").GetProperty("azureRequests").GetInt32(), Is.Zero);
            Assert.That(secondJson.RootElement.GetProperty("characters").GetProperty("estimatedAzure").GetInt64(), Is.Zero);
            Assert.That(secondJson.RootElement.GetProperty("characters").GetProperty("cacheHits").GetInt32(), Is.EqualTo(3));
            Assert.That(client.CallCount, Is.EqualTo(callsAfterFirst));
            Assert.That(File.Exists(Path.Combine(cache, "cue-cache-01.flac")), Is.True);
            Assert.That(File.Exists(Path.Combine(cache, "cue-cache-01.json")), Is.True);
            Assert.That(firstJson.RootElement.GetProperty("cache").GetProperty("status").GetString(), Is.EqualTo("absent"));
            Assert.That(firstJson.RootElement.GetProperty("cache").GetProperty("entriesWritten").GetInt32(), Is.EqualTo(3));
            Assert.That(secondJson.RootElement.GetProperty("cache").GetProperty("status").GetString(), Is.EqualTo("loaded"));
            Assert.That(secondJson.RootElement.GetProperty("cache").GetProperty("entriesLoaded").GetInt32(), Is.EqualTo(3));
            Assert.That(secondJson.RootElement.GetProperty("totals").GetProperty("totalSamples").GetInt64(),
                Is.EqualTo(firstJson.RootElement.GetProperty("totals").GetProperty("totalSamples").GetInt64()));
            Assert.That(secondCues.All(cue => cue.GetProperty("fromCache").GetBoolean()), Is.True);
            Assert.That(firstCues.Any(cue => cue.GetProperty("fromCache").GetBoolean()), Is.False);
            Assert.That(secondJson.RootElement.GetProperty("gates").GetProperty("A4").GetProperty("status").GetString(), Is.EqualTo("na"));
            for (int i = 0; i < firstCues.Length; i++) {
                Assert.That(secondCues[i].GetProperty("startSample").GetInt64(), Is.EqualTo(firstCues[i].GetProperty("startSample").GetInt64()));
                Assert.That(secondCues[i].GetProperty("endSample").GetInt64(), Is.EqualTo(firstCues[i].GetProperty("endSample").GetInt64()));
                Assert.That(secondCues[i].GetProperty("key").GetString(), Is.EqualTo(firstCues[i].GetProperty("key").GetString()));
            }
        }
    }

    [Test]
    public async Task RunAsync_SynthesisFailsAfterSomeCues_SavesCompletedCuesToCacheAsync() {
        string episodeInput = await WriteEpisodeInputAsync();
        string cache = workspace.PathOf("cache");
        FakeSpeechSynthesisClient client = new() { FailMarker = "Third" };

        PipelineResult result = await new SynthesisPipeline(client, new FfmpegMp3Encoder())
            .RunAsync(episodeInput, mp3, vtt, report, cache, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        CueCacheIndex index = CueCacheIndex.Parse(await File.ReadAllTextAsync(Path.Combine(cache, "cue-cache-01.json")))!;
        string[] completed = client.Requests.Where(ssml => !ssml.Contains("Third", StringComparison.Ordinal))
            .Select(CueCacheKey.Compute).Order(StringComparer.Ordinal).ToArray();
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.EqualTo(4));
            Assert.That(File.Exists(Path.Combine(cache, "cue-cache-01.flac")), Is.True);
            Assert.That(completed, Is.Not.Empty);
            Assert.That(index.Entries.Select(entry => entry.Key).Order(StringComparer.Ordinal), Is.EqualTo(completed));
            Assert.That(json.RootElement.GetProperty("cache").GetProperty("entriesWritten").GetInt32(), Is.EqualTo(completed.Length));
            Assert.That(File.Exists(mp3) || File.Exists(vtt), Is.False);
        }
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_OnlyVttSplittingChanges_MakesNoRequestsAsync() {
        string episodeInput = await WriteEpisodeInputAsync();
        string cache = workspace.PathOf("cache");
        FakeSpeechSynthesisClient client = new();
        string secondVtt = workspace.PathOf("second.vtt");

        await new SynthesisPipeline(client, new FfmpegMp3Encoder()).RunAsync(episodeInput, mp3, vtt, report, cache, CancellationToken.None);
        int callsAfterFirst = client.CallCount;
        PipelineResult second = await new SynthesisPipeline(client, new FfmpegMp3Encoder(), null, new VttWriter(new VttCueSplitter(10)))
            .RunAsync(episodeInput, workspace.PathOf("second.mp3"), secondVtt, workspace.PathOf("second.report.json"), cache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(second.ExitCode, Is.Zero);
            Assert.That(client.CallCount, Is.EqualTo(callsAfterFirst));
            Assert.That(await File.ReadAllTextAsync(secondVtt), Is.Not.EqualTo(await File.ReadAllTextAsync(vtt)));
        }
    }

    [Test]
    public async Task RunAsync_FfmpegUnavailable_ReportsEncodeFailedBeforeAnyRequestAsync() {
        string episodeInput = await WriteEpisodeInputAsync();
        string cache = workspace.PathOf("cache");
        FakeSpeechSynthesisClient client = new();

        PipelineResult result = await new SynthesisPipeline(client, new FfmpegMp3Encoder(), null, null, null, new UnavailableFfmpegAvailability())
            .RunAsync(episodeInput, mp3, vtt, report, cache, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.EqualTo(5));
            Assert.That(client.CallCount, Is.Zero);
            Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("encode-failed"));
            Assert.That(Directory.Exists(cache), Is.False);
            Assert.That(File.Exists(mp3) || File.Exists(vtt), Is.False);
        }
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_CorruptCache_IsTreatedAsMissAndReplacedAsync() {
        string episodeInput = await WriteEpisodeInputAsync();
        string cache = workspace.PathOf("cache");
        Directory.CreateDirectory(cache);
        await File.WriteAllTextAsync(Path.Combine(cache, "cue-cache-01.flac"), "not a flac file");
        await File.WriteAllTextAsync(Path.Combine(cache, "cue-cache-01.json"), "{}");
        FakeSpeechSynthesisClient client = new();

        PipelineResult first = await new SynthesisPipeline(client, new FfmpegMp3Encoder())
            .RunAsync(episodeInput, mp3, vtt, report, cache, CancellationToken.None);
        using JsonDocument firstJson = await ReadReportAsync();
        PipelineResult second = await new SynthesisPipeline(client, new FfmpegMp3Encoder())
            .RunAsync(episodeInput, workspace.PathOf("b.mp3"), workspace.PathOf("b.vtt"), workspace.PathOf("b.report.json"), cache, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(first.ExitCode, Is.Zero);
            Assert.That(second.ExitCode, Is.Zero);
            Assert.That(firstJson.RootElement.GetProperty("cache").GetProperty("status").GetString(), Does.StartWith("invalid:"));
            Assert.That(client.CallCount, Is.EqualTo(3));
        }
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_WithLimiterAndOneRateLimitedResponse_ReportsThrottleAsync() {
        FakeThrottleClock clock = new();
        FakeSpeechSynthesisClient client = new() { RateLimitedCalls = 1 };

        PipelineResult result = await new SynthesisPipeline(client, new FfmpegMp3Encoder(), rateLimiter: new RequestRateLimiter(18, clock))
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        JsonElement throttle = json.RootElement.GetProperty("throttle");
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.Zero);
            Assert.That(throttle.GetProperty("maxRequestsPerMinute").GetInt32(), Is.EqualTo(18));
            Assert.That(throttle.GetProperty("rateLimitedResponses").GetInt32(), Is.EqualTo(1));
            Assert.That(clock.Delays, Does.Contain(TimeSpan.FromSeconds(61)));
        }
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_WithoutLimiter_ReportsNullMaxRequestsPerMinuteAsync() {
        PipelineResult result = await new SynthesisPipeline(new FakeSpeechSynthesisClient(), new FfmpegMp3Encoder())
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        JsonElement throttle = json.RootElement.GetProperty("throttle");
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.Zero);
            Assert.That(throttle.GetProperty("maxRequestsPerMinute").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(throttle.GetProperty("rateLimitedResponses").GetInt32(), Is.Zero);
        }
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_SynthesisFailsWithPersistentRateLimit_ReportsThrottleAndTooManyRequestsAsync() {
        FakeThrottleClock clock = new();
        FakeSpeechSynthesisClient client = new() { RateLimitedCalls = int.MaxValue };

        PipelineResult result = await new SynthesisPipeline(client, new FfmpegMp3Encoder(), rateLimiter: new RequestRateLimiter(18, clock))
            .RunAsync(input, mp3, vtt, report, null, CancellationToken.None);

        using JsonDocument json = await ReadReportAsync();
        using (Assert.EnterMultipleScope()) {
            Assert.That(result.ExitCode, Is.EqualTo(4));
            Assert.That(json.RootElement.GetProperty("failure").GetProperty("errorCode").GetString(), Is.EqualTo("TooManyRequests"));
            Assert.That(json.RootElement.GetProperty("throttle").GetProperty("maxRequestsPerMinute").GetInt32(), Is.EqualTo(18));
            Assert.That(json.RootElement.GetProperty("throttle").GetProperty("rateLimitedResponses").GetInt32(), Is.GreaterThanOrEqualTo(6));
        }
    }

    [Test]
    public void RunAsync_CacheDirectoryWithNonEpisodeFileName_ThrowsArgumentException() {
        Assert.ThrowsAsync<ArgumentException>(async () => await new SynthesisPipeline(new FakeSpeechSynthesisClient(), new FfmpegMp3Encoder())
            .RunAsync(input, mp3, vtt, report, workspace.PathOf("cache"), CancellationToken.None));
    }

    private async Task<string> WriteEpisodeInputAsync() {
        string path = workspace.PathOf("Episode 01 - Test.xml");
        await File.WriteAllTextAsync(path, ThreeSentences);
        return path;
    }

    private static CueTimeline ShiftSecondCueEnd(IReadOnlyList<CueAudio> audio) {
        CueTimeline original = new TimelineBuilder().Build(audio);
        CueTiming first = original.Cues[0];
        CueTiming second = original.Cues[1] with { EndSample = original.Cues[1].EndSample + 480 };
        CueTiming third = original.Cues[2] with {
            StartSample = original.Cues[2].StartSample + 480,
            EndSample = original.Cues[2].EndSample + 480
        };
        return new CueTimeline([first, second, third], original.TotalSamples + 480);
    }

    private async Task<JsonDocument> ReadReportAsync() {
        return JsonDocument.Parse(await File.ReadAllTextAsync(report));
    }
}
