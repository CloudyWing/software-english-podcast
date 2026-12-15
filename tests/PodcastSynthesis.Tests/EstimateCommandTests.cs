using System.Text.Json;
using NUnit.Framework;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Caching;
using PodcastSynthesis.Cli;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

public sealed class EstimateCommandTests {
    private const string Header = "<speak xmlns=\"http://www.w3.org/2001/10/synthesis\" version=\"1.0\" xml:lang=\"en-US\"><voice name=\"en-US-AvaNeural\">";

    private TestWorkspace workspace = null!;
    private string episodes = null!;

    [SetUp]
    public async Task SetUpAsync() {
        workspace = new TestWorkspace();
        episodes = workspace.PathOf("episodes");
        Directory.CreateDirectory(episodes);
        await File.WriteAllTextAsync(Path.Combine(episodes, "Episode 01 - Alpha.xml"), Header + "First words here. Second words follow.</voice></speak>");
        await File.WriteAllTextAsync(Path.Combine(episodes, "Episode 02 - Beta.xml"), Header + "Third words here.</voice></speak>");
    }

    [TearDown]
    public void TearDown() {
        workspace.Dispose();
    }

    [Test]
    public async Task RunAsync_BudgetBelowCallChars_ExitsSixAndPrintsBothValuesAsync() {
        (int exitCode, string stdout, _) = await RunAsync("estimate", "--input-dir", episodes, "--budget", "1");

        long callChars = await ReadTotalCallCharsAsync();
        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.EqualTo(6));
            Assert.That(stdout, Does.Contain($"callChars={callChars}"));
            Assert.That(stdout, Does.Contain("budget=1 "));
            Assert.That(stdout, Does.Contain("EXCEEDED"));
        }
    }

    [Test]
    public async Task RunAsync_BudgetEqualToCallChars_ExitsZeroAsync() {
        long callChars = await ReadTotalCallCharsAsync();

        (int exitCode, string stdout, _) = await RunAsync("estimate", "--input-dir", episodes, "--budget", callChars.ToString());

        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(stdout, Does.Contain("WITHIN"));
        }
    }

    [Test]
    public async Task RunAsync_BudgetAboveCallChars_ExitsZeroAsync() {
        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", episodes, "--budget", "999999999");

        Assert.That(exitCode, Is.Zero);
    }

    [Test]
    public async Task RunAsync_NoBudget_ReportsNotSetAndWritesJsonAsync() {
        string output = workspace.PathOf("estimate.json");

        (int exitCode, string stdout, _) = await RunAsync("estimate", "--input-dir", episodes, "--output", output);

        using JsonDocument json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        JsonElement root = json.RootElement;
        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(stdout, Does.Contain("NOT-SET"));
            Assert.That(root.GetProperty("schema").GetString(), Is.EqualTo("synthesis-estimate.v1"));
            Assert.That(root.GetProperty("episodes").GetArrayLength(), Is.EqualTo(2));
            Assert.That(root.GetProperty("budget").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("result").GetString(), Is.EqualTo("NOT-SET"));
            Assert.That(root.GetProperty("total").GetProperty("callChars").GetInt64(), Is.EqualTo(root.GetProperty("total").GetProperty("chars").GetInt64()));
            foreach (JsonElement item in root.GetProperty("episodes").EnumerateArray()) {
                Assert.That(item.GetProperty("callCues").GetInt32(), Is.EqualTo(item.GetProperty("uniqueKeys").GetInt32()));
            }
        }
    }

    [Test]
    public async Task RunAsync_WithRequestsPerMinute_ReportsEstimatedMinutesAsync() {
        string output = workspace.PathOf("estimate.json");

        (int exitCode, string stdout, _) = await RunAsync("estimate", "--input-dir", episodes, "--max-requests-per-minute", "2", "--output", output);

        using JsonDocument json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        JsonElement total = json.RootElement.GetProperty("total");
        string[] lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(total.GetProperty("callCues").GetInt32(), Is.EqualTo(3));
            Assert.That(json.RootElement.GetProperty("requestsPerMinute").GetInt32(), Is.EqualTo(2));
            Assert.That(total.GetProperty("estimatedMinutes").GetInt32(), Is.EqualTo(2));
            Assert.That(lines[^1], Is.EqualTo("estimatedMinutes=2 requestsPerMinute=2"));
        }
    }

    [Test]
    public async Task RunAsync_WithoutRequestsPerMinute_LeavesEstimatedMinutesNullAsync() {
        string output = workspace.PathOf("estimate.json");

        (_, string stdout, _) = await RunAsync("estimate", "--input-dir", episodes, "--output", output);

        using JsonDocument json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        using (Assert.EnterMultipleScope()) {
            Assert.That(json.RootElement.GetProperty("requestsPerMinute").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(json.RootElement.GetProperty("total").GetProperty("estimatedMinutes").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(stdout, Does.Not.Contain("estimatedMinutes"));
        }
    }

    [Test]
    public async Task RunAsync_InvalidRequestsPerMinute_ExitsTwoAsync() {
        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", episodes, "--max-requests-per-minute", "0");

        Assert.That(exitCode, Is.EqualTo(2));
    }

    [Test]
    public async Task RunAsync_BudgetExceeded_StillWritesJsonAsync() {
        string output = workspace.PathOf("estimate.json");

        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", episodes, "--budget", "1", "--output", output);

        using JsonDocument json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.EqualTo(6));
            Assert.That(json.RootElement.GetProperty("result").GetString(), Is.EqualTo("EXCEEDED"));
            Assert.That(json.RootElement.GetProperty("budget").GetInt64(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task RunAsync_InputListAndInputDirTogether_ExitsTwoAsync() {
        string list = workspace.PathOf("list.txt");
        await File.WriteAllTextAsync(list, Path.Combine(episodes, "Episode 01 - Alpha.xml"));

        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", episodes, "--input-list", list);

        Assert.That(exitCode, Is.EqualTo(2));
    }

    [Test]
    public async Task RunAsync_InputList_EstimatesListedFilesOnlyAsync() {
        string list = workspace.PathOf("list.txt");
        string output = workspace.PathOf("estimate.json");
        await File.WriteAllTextAsync(list, Path.Combine(episodes, "Episode 02 - Beta.xml") + "\n\n");

        (int exitCode, _, _) = await RunAsync("estimate", "--input-list", list, "--output", output);

        using JsonDocument json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(json.RootElement.GetProperty("episodes").GetArrayLength(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task RunAsync_EmptyInputDirectory_ExitsTwoAsync() {
        string empty = workspace.PathOf("empty");
        Directory.CreateDirectory(empty);

        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", empty);

        Assert.That(exitCode, Is.EqualTo(2));
    }

    [TestCase("-1")]
    [TestCase("abc")]
    [TestCase("1.5")]
    public async Task RunAsync_InvalidBudget_ExitsTwoAsync(string budget) {
        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", episodes, "--budget", budget);

        Assert.That(exitCode, Is.EqualTo(2));
    }

    [Test]
    public async Task RunAsync_UnsupportedElement_ExitsTwoAsync() {
        string folder = workspace.PathOf("bad");
        Directory.CreateDirectory(folder);
        File.Copy(TestPaths.Fixture, Path.Combine(folder, "Episode 01 - Bad.xml"));

        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", folder);

        Assert.That(exitCode, Is.EqualTo(2));
    }

    [Test]
    [Category("RequiresFfmpeg")]
    public async Task RunAsync_WithCache_DeductsCachedKeysFromCallCharsAsync() {
        string cache = workspace.PathOf("cache");
        string firstFile = Path.Combine(episodes, "Episode 01 - Alpha.xml");
        IReadOnlyList<CueRequest> requests = new CueRequestBuilder().Build(new EpisodeParser().Parse(firstFile));
        await new CueCacheStore(new FfmpegFlacCodec()).SaveAsync(cache, "01", [
            new KeyValuePair<string, ReadOnlyMemory<byte>>(requests[0].Key, new byte[2400])
        ], CancellationToken.None);
        string output = workspace.PathOf("estimate.json");

        (int exitCode, _, _) = await RunAsync("estimate", "--input-dir", episodes, "--cache-dir", cache, "--output", output);

        using JsonDocument json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        JsonElement first = json.RootElement.GetProperty("episodes")[0];
        using (Assert.EnterMultipleScope()) {
            Assert.That(exitCode, Is.Zero);
            Assert.That(first.GetProperty("hitKeys").GetInt32(), Is.EqualTo(1));
            Assert.That(first.GetProperty("callChars").GetInt64(), Is.EqualTo(requests[1].Characters));
            Assert.That(first.GetProperty("chars").GetInt64(), Is.EqualTo(requests[0].Characters + requests[1].Characters));
        }
    }

    private async Task<long> ReadTotalCallCharsAsync() {
        string output = workspace.PathOf("probe.json");
        await RunAsync("estimate", "--input-dir", episodes, "--output", output);
        using JsonDocument json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        return json.RootElement.GetProperty("total").GetProperty("callChars").GetInt64();
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(params string[] args) {
        StringWriter stdout = new();
        StringWriter stderr = new();
        int exitCode = await new CommandRunner().RunAsync(args, stdout, stderr, CancellationToken.None);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
