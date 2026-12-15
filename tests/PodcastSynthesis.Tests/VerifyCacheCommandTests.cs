using NUnit.Framework;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Caching;
using PodcastSynthesis.Cli;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

[Category("RequiresFfmpeg")]
public sealed class VerifyCacheCommandTests {
    private TestWorkspace workspace = null!;
    private CueCacheStore store = null!;

    [SetUp]
    public void SetUp() {
        workspace = new TestWorkspace();
        store = new CueCacheStore(new FfmpegFlacCodec());
    }

    [TearDown]
    public void TearDown() {
        workspace.Dispose();
    }

    [Test]
    public async Task RunAsync_ConsistentPair_ReportsLoadedAsync() {
        string directory = workspace.PathOf("cache");
        await SaveAsync(directory, "01", 1);

        (int exitCode, string stdout, _) = await RunAsync("verify-cache", "--cache-dir", directory);

        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(Lines(stdout), Is.EqualTo(new[] { "01 loaded" }));
        }
    }

    [Test]
    public async Task RunAsync_FlacAndIndexFromDifferentSaves_ReportsInvalidAsync() {
        string directory = workspace.PathOf("cache");
        string other = workspace.PathOf("other");
        await SaveAsync(directory, "01", 1);
        await SaveAsync(other, "01", 2);
        File.Copy(CueCacheStore.FlacPath(other, "01"), CueCacheStore.FlacPath(directory, "01"), true);

        (int exitCode, string stdout, _) = await RunAsync("verify-cache", "--cache-dir", directory);

        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(Lines(stdout), Has.Length.EqualTo(1));
            Assert.That(Lines(stdout)[0], Does.StartWith("01 invalid:"));
        }
    }

    [Test]
    public async Task RunAsync_FlacWithoutIndex_ReportsMissingIndexAsync() {
        string directory = workspace.PathOf("cache");
        await SaveAsync(directory, "01", 1);
        File.Delete(CueCacheStore.IndexPath(directory, "01"));

        (_, string stdout, _) = await RunAsync("verify-cache", "--cache-dir", directory);

        Assert.That(Lines(stdout), Is.EqualTo(new[] { "01 invalid:missing-index" }));
    }

    [Test]
    public async Task RunAsync_IndexWithoutFlac_ReportsMissingFlacAsync() {
        string directory = workspace.PathOf("cache");
        await SaveAsync(directory, "01", 1);
        File.Delete(CueCacheStore.FlacPath(directory, "01"));

        (_, string stdout, _) = await RunAsync("verify-cache", "--cache-dir", directory);

        Assert.That(Lines(stdout), Is.EqualTo(new[] { "01 invalid:missing-flac" }));
    }

    [Test]
    public async Task RunAsync_SeveralEpisodes_ReportsEachInOrderAsync() {
        string directory = workspace.PathOf("cache");
        await SaveAsync(directory, "03", 3);
        await SaveAsync(directory, "01", 1);
        await SaveAsync(directory, "02", 2);
        File.Delete(CueCacheStore.IndexPath(directory, "02"));
        await File.WriteAllTextAsync(Path.Combine(directory, "unrelated.txt"), "x");

        (_, string stdout, _) = await RunAsync("verify-cache", "--cache-dir", directory);

        Assert.That(Lines(stdout), Is.EqualTo(new[] { "01 loaded", "02 invalid:missing-index", "03 loaded" }));
    }

    [Test]
    public async Task RunAsync_NoCacheFiles_PrintsNothingAndSucceedsWithoutFfmpegAsync() {
        string directory = workspace.PathOf("cache");
        Directory.CreateDirectory(directory);
        StringWriter stdout = new();

        int exitCode = await new VerifyCacheCommand(availability: new UnavailableFfmpegAvailability())
            .RunAsync(new CommandLineOptions("verify-cache", CacheDir: directory), stdout, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(stdout.ToString(), Is.Empty);
        }
    }

    [Test]
    public async Task RunAsync_MissingDirectory_ExitsTwoAsync() {
        (int exitCode, _, string stderr) = await RunAsync("verify-cache", "--cache-dir", workspace.PathOf("missing"));

        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.EqualTo(2));
            Assert.That(stderr, Does.Contain("Cache directory was not found"));
        }
    }

    [Test]
    public async Task RunAsync_FfmpegUnavailableWithCacheFiles_ThrowsFfmpegExceptionAsync() {
        string directory = workspace.PathOf("cache");
        await SaveAsync(directory, "01", 1);
        StringWriter stdout = new();

        FfmpegException? thrown = null;
        try {
            await new VerifyCacheCommand(availability: new UnavailableFfmpegAvailability())
                .RunAsync(new CommandLineOptions("verify-cache", CacheDir: directory), stdout, CancellationToken.None);
        } catch (FfmpegException exception) {
            thrown = exception;
        }

        using (Assert.EnterMultipleScope()) {
            Assert.That(thrown, Is.Not.Null);
            Assert.That(stdout.ToString(), Is.Empty);
        }
    }

    [Test]
    public async Task RunAsync_FfmpegUnavailableThroughCommandRunner_ExitsFiveAsync() {
        string directory = workspace.PathOf("cache");
        Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(Path.Combine(directory, "cue-cache-01.flac"), [0]);
        StringWriter stdout = new();
        StringWriter stderr = new();

        int exitCode = await new CommandRunner(new UnavailableFfmpegAvailability())
            .RunAsync(["verify-cache", "--cache-dir", directory], stdout, stderr, CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.EqualTo(5));
            Assert.That(stdout.ToString(), Is.Empty);
            Assert.That(stderr.ToString(), Does.Contain("ffmpeg is not available"));
        }
    }

    private async Task SaveAsync(string directory, string episode, int seed) {
        Random random = new(seed);
        List<KeyValuePair<string, ReadOnlyMemory<byte>>> entries = [];
        for (int i = 1; i <= 3; i++) {
            byte[] pcm = new byte[(2400 + i * 100 * seed) * 2];
            random.NextBytes(pcm);
            entries.Add(new KeyValuePair<string, ReadOnlyMemory<byte>>(CueCacheKey.Compute($"cue-{seed}-{i}"), pcm));
        }
        CueCacheSaveResult saved = await store.SaveAsync(directory, episode, entries, CancellationToken.None);
        Assert.That(saved.Warning, Is.Null);
    }

    private static string[] Lines(string text) {
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(params string[] args) {
        StringWriter stdout = new();
        StringWriter stderr = new();
        int exitCode = await new CommandRunner().RunAsync(args, stdout, stderr, CancellationToken.None);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
