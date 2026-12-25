using System.Globalization;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Caching;
using PodcastSynthesis.Cli;
using PodcastSynthesis.Estimation;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Reporting;
using PodcastSynthesis.Synthesis;
using PodcastSynthesis.Timeline;
using PodcastSynthesis.Vtt;

namespace PodcastSynthesis.Pipeline;

public sealed class SynthesisPipeline(
    ISpeechSynthesisClient client,
    IMp3Encoder encoder,
    Func<IReadOnlyList<CueAudio>, CueTimeline>? timelineFactory = null,
    VttWriter? vttWriter = null,
    IFlacCodec? flacCodec = null,
    FfmpegAvailability? availability = null,
    RequestRateLimiter? rateLimiter = null
) {
    public async Task<PipelineResult> RunAsync(
        string input,
        string mp3,
        string vtt,
        string? report,
        string? cacheDir,
        CancellationToken cancellationToken
    ) {
        string[] outputs = new[] { mp3, vtt, report }.OfType<string>().ToArray();
        if (outputs.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != outputs.Length
            || outputs.Any(path => string.Equals(Path.GetFullPath(path), Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase))) {
            throw new ArgumentException("Output paths must be distinct.");
        }
        string episodeNumber = string.Empty;
        if (cacheDir is not null && !EpisodeFileName.TryGetNumber(input, out episodeNumber)) {
            throw new ArgumentException("Input file name must match 'Episode NN - ' when a cache directory is used.");
        }

        string episodeName = Path.GetFileNameWithoutExtension(input);
        EpisodeDocument episode = new EpisodeParser().Parse(input);
        IReadOnlyList<CueRequest> requests = new CueRequestBuilder().Build(episode);
        IReadOnlyDictionary<int, string> translations = new CaptionTranslationBuilder().Build(episode);
        using StagedOutputs staged = new();
        string mp3Temporary = staged.Stage(mp3);
        string vttTemporary = staged.Stage(vtt);
        string? reportTemporary = report is null ? null : staged.Stage(report);
        List<string> warnings = [];
        string cacheStatus = cacheDir is null ? "disabled" : CueCache.Absent.StatusText;

        try {
            await (availability ?? new FfmpegAvailability()).EnsureAvailableAsync(cancellationToken).ConfigureAwait(false);
        } catch (FfmpegException exception) {
            Console.Error.WriteLine(exception.Message);
            return await WriteFailureAsync(staged, report, reportTemporary, episodeName, ReportStatus.EncodeFailed,
                ExitCodes.FfmpegFailed, new SynthesisReport.FailureReport(null, Summarize(exception.Message)),
                null, new SynthesisReport.CacheReport(cacheStatus, 0, 0), null, warnings, cancellationToken).ConfigureAwait(false);
        }

        CueCacheStore store = new(flacCodec ?? new FfmpegFlacCodec());
        CueCache cache = cacheDir is null ? CueCache.Absent : await store.LoadAsync(cacheDir, episodeNumber, cancellationToken).ConfigureAwait(false);
        if (cacheDir is not null) {
            cacheStatus = cache.StatusText;
        }

        SynthesisRunResult run = await new CueSynthesizer(client, rateLimiter).SynthesizeAsync(requests, cache.Entries, cancellationToken).ConfigureAwait(false);

        int entriesWritten = 0;
        if (cacheDir is not null) {
            CueCacheSaveResult saved = await store.SaveAsync(cacheDir, episodeNumber, CollectCacheEntries(requests, cache, run), cancellationToken)
                .ConfigureAwait(false);
            entriesWritten = saved.EntriesWritten;
            if (saved.Warning is not null) {
                warnings.Add(saved.Warning);
            }
        }
        SynthesisReport.CacheReport cacheReport = new(cacheStatus, cache.Entries.Count, entriesWritten);
        EpisodeEstimate estimate = new CharacterEstimator().Estimate(episodeName, requests, cache);
        SynthesisReport.CharactersReport characters = new(estimate.Chars, estimate.CallChars, run.AzureRequests, estimate.HitKeys);
        SynthesisReport.ThrottleReport throttle = new(rateLimiter?.MaxRequests, run.RateLimitedResponses);

        if (run.Failure is not null) {
            Console.Error.WriteLine($"Cue {run.Failure.CueIndex}: {run.Failure.ErrorCode}");
            return await WriteFailureAsync(staged, report, reportTemporary, episodeName, ReportStatus.SynthesisFailed,
                ExitCodes.SynthesisFailed, new SynthesisReport.FailureReport(run.Failure.CueIndex, run.Failure.ErrorCode),
                characters, cacheReport, throttle, warnings, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<CueAudio> audio = requests.Select(request => cache.Entries.TryGetValue(request.Key, out ReadOnlyMemory<byte> pcm)
            ? new CueAudio(request.Cue, pcm, null, true, request.Key)
            : new CueAudio(request.Cue, run.Synthesized[request.Key].Pcm, run.Synthesized[request.Key].ReportedDuration, false, request.Key)
        ).ToArray();
        CueTimeline timeline = timelineFactory is null ? new TimelineBuilder().Build(audio) : timelineFactory(audio);
        byte[] decoded;
        try {
            using MemoryStream combined = new();
            foreach (CueAudio item in audio) {
                await combined.WriteAsync(item.Pcm, cancellationToken).ConfigureAwait(false);
            }
            await encoder.EncodeAsync(combined.ToArray(), mp3Temporary, cancellationToken).ConfigureAwait(false);
            decoded = await new Mp3DurationVerifier().DecodeAsync(mp3Temporary, cancellationToken).ConfigureAwait(false);
        } catch (FfmpegException exception) {
            Console.Error.WriteLine(exception.Message);
            return await WriteFailureAsync(staged, report, reportTemporary, episodeName, ReportStatus.EncodeFailed,
                ExitCodes.FfmpegFailed, new SynthesisReport.FailureReport(null, Summarize(exception.Message)),
                characters, cacheReport, throttle, warnings, cancellationToken).ConfigureAwait(false);
        }

        GateEvaluation evaluation = new GateEvaluator().Evaluate(timeline, audio, decoded);
        IReadOnlyList<string> failedGates = evaluation.FailedGates;
        int exitCode = failedGates.Count == 0 ? ExitCodes.Success : ExitCodes.ValidationFailed;
        ReportStatus status = failedGates.Count == 0 ? ReportStatus.Pass : ReportStatus.GateFailed;
        warnings.AddRange(BuildWarnings(evaluation.Gates));

        await (vttWriter ?? new VttWriter()).WriteAsync(vttTemporary, timeline, translations, cancellationToken).ConfigureAwait(false);
        SynthesisReport result = new(
            SynthesisReport.SchemaName,
            episodeName,
            status,
            exitCode,
            failedGates,
            evaluation.Gates.ToDictionary(gate => gate.GateId, GateReport.From),
            new SynthesisReport.TotalsReport(audio.Count, timeline.TotalSamples, evaluation.DecodedSamples, evaluation.DecodedSampleDiff),
            characters,
            cacheReport,
            null,
            warnings,
            evaluation.Cues,
            throttle
        );
        if (reportTemporary is null) {
            WriteGateSummary(evaluation.Gates);
        } else {
            await File.WriteAllTextAsync(reportTemporary, result.ToJson(), cancellationToken).ConfigureAwait(false);
        }
        staged.Commit(outputs);
        return new PipelineResult(exitCode, status, failedGates);
    }

    private static List<KeyValuePair<string, ReadOnlyMemory<byte>>> CollectCacheEntries(
        IReadOnlyList<CueRequest> requests,
        CueCache cache,
        SynthesisRunResult run
    ) {
        List<KeyValuePair<string, ReadOnlyMemory<byte>>> entries = [];
        HashSet<string> seen = [];
        foreach (CueRequest request in requests) {
            if (!seen.Add(request.Key)) {
                continue;
            }
            if (cache.Entries.TryGetValue(request.Key, out ReadOnlyMemory<byte> cachedPcm)) {
                entries.Add(new KeyValuePair<string, ReadOnlyMemory<byte>>(request.Key, cachedPcm));
            } else if (run.Synthesized.TryGetValue(request.Key, out SynthesizedCue? synthesized)) {
                entries.Add(new KeyValuePair<string, ReadOnlyMemory<byte>>(request.Key, synthesized.Pcm));
            }
        }
        return entries;
    }

    private static async Task<PipelineResult> WriteFailureAsync(
        StagedOutputs staged,
        string? report,
        string? reportTemporary,
        string episodeName,
        ReportStatus status,
        int exitCode,
        SynthesisReport.FailureReport failure,
        SynthesisReport.CharactersReport? characters,
        SynthesisReport.CacheReport cacheReport,
        SynthesisReport.ThrottleReport? throttle,
        IReadOnlyList<string> warnings,
        CancellationToken cancellationToken
    ) {
        if (report is not null && reportTemporary is not null) {
            SynthesisReport result = new(
                SynthesisReport.SchemaName,
                episodeName,
                status,
                exitCode,
                [],
                new Dictionary<string, GateReport>(),
                new SynthesisReport.TotalsReport(0, 0, 0, 0),
                characters,
                cacheReport,
                failure,
                warnings,
                [],
                throttle
            );
            await File.WriteAllTextAsync(reportTemporary, result.ToJson(), cancellationToken).ConfigureAwait(false);
            staged.Commit(report);
        }
        return new PipelineResult(exitCode, status, []);
    }

    private static List<string> BuildWarnings(IReadOnlyList<GateResult> gates) {
        return gates.Where(gate => gate.Status == GateStatus.Warn)
            .Select(gate => string.Create(CultureInfo.InvariantCulture,
                $"{gate.GateId}: cue {gate.WorstCueIndex} measured {gate.Measured:0.###} exceeds warn threshold {SynthesisThresholds.SilenceWarnMs}"))
            .ToList();
    }

    private static void WriteGateSummary(IReadOnlyList<GateResult> gates) {
        foreach (GateResult gate in gates) {
            string status = gate.Status switch {
                GateStatus.Pass => "pass",
                GateStatus.Warn => "warn",
                GateStatus.Fail => "fail",
                _ => "na"
            };
            string measured = gate.Measured is null ? "n/a" : gate.Measured.Value.ToString("0.###", CultureInfo.InvariantCulture);
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"GATE {gate.GateId} {status} measured={measured} threshold={gate.Threshold:0.###}"));
        }
    }

    private static string Summarize(string message) {
        string firstLine = message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "ffmpeg failed";
        return firstLine.Length <= 200 ? firstLine : firstLine[..200];
    }
}
