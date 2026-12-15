using System.Globalization;

namespace PodcastSynthesis.Estimation;

public sealed class EstimateWriter {
    public async Task WriteTableAsync(TextWriter writer, EstimateReport report) {
        await writer.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"{"Episode",-70} {"Cues",6} {"Chars",9} {"Unique",7} {"Hits",6} {"CallCues",9} {"CallChars",10}")).ConfigureAwait(false);
        foreach (EpisodeEstimate item in report.Episodes) {
            await writer.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"{Truncate(item.Episode, 70),-70} {item.Cues,6} {item.Chars,9} {item.UniqueKeys,7} {item.HitKeys,6} {item.CallCues,9} {item.CallChars,10}"))
                .ConfigureAwait(false);
        }
        EstimateReport.TotalReport total = report.Total;
        await writer.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"{"TOTAL",-70} {total.Cues,6} {total.Chars,9} {total.UniqueKeys,7} {total.HitKeys,6} {total.CallCues,9} {total.CallChars,10}"))
            .ConfigureAwait(false);
        string budget = report.Budget is null ? "not-set" : report.Budget.Value.ToString(CultureInfo.InvariantCulture);
        await writer.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"callChars={total.CallChars} budget={budget} result={report.Result}")).ConfigureAwait(false);
        if (report.RequestsPerMinute is int requestsPerMinute) {
            await writer.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"estimatedMinutes={total.EstimatedMinutes} requestsPerMinute={requestsPerMinute}")).ConfigureAwait(false);
        }
    }

    public async Task WriteJsonAsync(string path, EstimateReport report, CancellationToken cancellationToken) {
        string temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, report.ToJson(), cancellationToken).ConfigureAwait(false);
        File.Move(temporary, path, true);
    }

    private static string Truncate(string value, int length) {
        return value.Length <= length ? value : value[..length];
    }
}
