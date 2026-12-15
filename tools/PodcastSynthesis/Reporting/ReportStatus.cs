using System.Text.Json.Serialization;

namespace PodcastSynthesis.Reporting;

public enum ReportStatus {
    [JsonStringEnumMemberName("pass")]
    Pass,
    [JsonStringEnumMemberName("gate-failed")]
    GateFailed,
    [JsonStringEnumMemberName("synthesis-failed")]
    SynthesisFailed,
    [JsonStringEnumMemberName("encode-failed")]
    EncodeFailed
}
