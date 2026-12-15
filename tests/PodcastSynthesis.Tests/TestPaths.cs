namespace PodcastSynthesis.Tests;

public static class TestPaths {
    public static string Root {
        get {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PodcastSynthesis.slnx"))) {
                directory = directory.Parent;
            }
            return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        }
    }

    public static string Fixture => Path.Combine(Root, "tests", "PodcastSynthesis.Tests", "Fixtures", "unsupported.xml");
}
