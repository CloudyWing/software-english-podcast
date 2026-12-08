namespace PodcastSynthesis.Cues;

public sealed class UnsupportedSsmlElementException : Exception {
    public UnsupportedSsmlElementException(string name, int line) : base($"Unsupported element {name} at line {line}.") {
    }
}
