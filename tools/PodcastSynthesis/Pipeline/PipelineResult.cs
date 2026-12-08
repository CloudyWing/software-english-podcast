using PodcastSynthesis.Reporting;

namespace PodcastSynthesis.Pipeline;

public sealed record PipelineResult(int ExitCode, ReportStatus Status, IReadOnlyList<string> FailedGates);
