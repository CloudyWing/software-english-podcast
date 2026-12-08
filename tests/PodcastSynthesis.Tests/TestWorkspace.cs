namespace PodcastSynthesis.Tests;

public sealed class TestWorkspace : IDisposable {
    public TestWorkspace() {
        Folder = System.IO.Path.Combine(TestPaths.Root, ".local", "ai-sessions", "scratch", $"t-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Folder);
    }

    public string Folder { get; }

    public string PathOf(string name) => System.IO.Path.Combine(Folder, name);

    public void Dispose() {
        if (Directory.Exists(Folder)) {
            Directory.Delete(Folder, true);
        }
    }
}
