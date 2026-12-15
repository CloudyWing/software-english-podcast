using System.Text.Json.Serialization;

namespace PodcastSynthesis.Pipeline;

public enum GateStatus {
    [JsonStringEnumMemberName("pass")]
    Pass,
    [JsonStringEnumMemberName("warn")]
    Warn,
    [JsonStringEnumMemberName("fail")]
    Fail,
    [JsonStringEnumMemberName("na")]
    NotApplicable
}
