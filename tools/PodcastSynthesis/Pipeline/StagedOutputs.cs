namespace PodcastSynthesis.Pipeline;

public sealed class StagedOutputs : IDisposable {
    private readonly List<(string FinalPath, string TemporaryPath)> staged = [];

    public string Stage(string finalPath) {
        string temporaryPath = finalPath + ".tmp";
        staged.Add((finalPath, temporaryPath));
        return temporaryPath;
    }

    public void Commit(params string[] finalPaths) {
        foreach ((string finalPath, string temporaryPath) in staged) {
            if (finalPaths.Contains(finalPath) && File.Exists(temporaryPath)) {
                File.Move(temporaryPath, finalPath, true);
            }
        }
    }

    public void Dispose() {
        foreach ((string _, string temporaryPath) in staged) {
            if (File.Exists(temporaryPath)) {
                File.Delete(temporaryPath);
            }
        }
    }
}
