using System.Text.Json.Nodes;
using NUnit.Framework;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Caching;
using PodcastSynthesis.Synthesis;

namespace PodcastSynthesis.Tests;

[Category("RequiresFfmpeg")]
public sealed class CueCacheStoreTests {
    private TestWorkspace workspace = null!;
    private string directory = null!;
    private CueCacheStore store = null!;
    private List<KeyValuePair<string, ReadOnlyMemory<byte>>> entries = null!;

    [SetUp]
    public void SetUp() {
        workspace = new TestWorkspace();
        directory = workspace.PathOf("cache");
        store = new CueCacheStore(new FfmpegFlacCodec());
        Random random = new(20261113);
        entries = [];
        for (int i = 1; i <= 5; i++) {
            byte[] pcm = new byte[(2400 + i * 731) * 2];
            random.NextBytes(pcm);
            entries.Add(new KeyValuePair<string, ReadOnlyMemory<byte>>(CueCacheKey.Compute($"cue-{i}"), pcm));
        }
    }

    [TearDown]
    public void TearDown() {
        workspace.Dispose();
    }

    [Test]
    public async Task SaveAsync_ThenLoadAsync_ReturnsByteIdenticalPcmAsync() {
        CueCacheSaveResult saved = await store.SaveAsync(directory, "01", entries, CancellationToken.None);

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(saved.EntriesWritten, Is.EqualTo(5));
            Assert.That(saved.Warning, Is.Null);
            Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Loaded));
            Assert.That(loaded.Entries, Has.Count.EqualTo(5));
            foreach (KeyValuePair<string, ReadOnlyMemory<byte>> entry in entries) {
                Assert.That(loaded.Entries[entry.Key].Span.SequenceEqual(entry.Value.Span), Is.True, entry.Key);
            }
        }
    }

    [Test]
    public async Task SaveAsync_WrittenIndex_RecordsSampleCountsThatSumToTotalAsync() {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);

        CueCacheIndex index = CueCacheIndex.Parse(await File.ReadAllTextAsync(CueCacheStore.IndexPath(directory, "01")))!;
        byte[] decoded = await new FfmpegFlacCodec().DecodeAsync(CueCacheStore.FlacPath(directory, "01"), CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(index.Entries.Select(entry => entry.SampleCount), Is.EqualTo(entries.Select(entry => (long)(entry.Value.Length / 2))));
            Assert.That(index.Entries.Sum(entry => entry.SampleCount), Is.EqualTo(index.TotalSamples));
            Assert.That(decoded.Length, Is.EqualTo(index.TotalSamples * 2));
            Assert.That(index.Entries.Select(entry => entry.StartSample), Is.EqualTo(new long[] { 0, 3131, 6993, 11586, 16910 }));
        }
    }

    [Test]
    public async Task LoadAsync_TruncatedFlac_IsInvalidWithNoHitsAsync() {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);
        string flac = CueCacheStore.FlacPath(directory, "01");
        byte[] bytes = await File.ReadAllBytesAsync(flac);
        await File.WriteAllBytesAsync(flac, bytes[..(bytes.Length / 2)]);

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Invalid));
            Assert.That(loaded.Entries, Is.Empty);
        }
    }

    [TestCase("sampleRate", 16000)]
    [TestCase("channels", 2)]
    [TestCase("bitsPerSample", 24)]
    public async Task LoadAsync_IndexFormatChanged_IsInvalidAsync(string property, int value) {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);
        await EditIndexAsync(node => node[property] = value);

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Invalid));
            Assert.That(loaded.Entries, Is.Empty);
        }
    }

    [Test]
    public async Task LoadAsync_IndexBelongsToAnotherEpisode_IsInvalidAsync() {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);
        await EditIndexAsync(node => node["episode"] = "02");

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Invalid));
    }

    [Test]
    public async Task LoadAsync_PcmHashChanged_IsInvalidAsync() {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);
        await EditIndexAsync(node => node["pcmSha256"] = new string('0', 64));

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Invalid));
            Assert.That(loaded.Reason, Is.EqualTo("pcm-hash-mismatch"));
        }
    }

    [Test]
    public async Task LoadAsync_EntryRangesNotContiguous_IsInvalidAsync() {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);
        await EditIndexAsync(node => node["entries"]![1]!["startSample"] = 1);

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Invalid));
    }

    [Test]
    public async Task LoadAsync_MissingDirectory_IsAbsentAsync() {
        CueCache loaded = await store.LoadAsync(workspace.PathOf("missing"), "01", CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Absent));
            Assert.That(loaded.Entries, Is.Empty);
        }
    }

    [Test]
    public async Task LoadAsync_OnlyIndexPresent_IsInvalidAsync() {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);
        File.Delete(CueCacheStore.FlacPath(directory, "01"));

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        Assert.That(loaded.Status, Is.EqualTo(CueCacheLoadStatus.Invalid));
    }

    [Test]
    public async Task SaveAsync_NoEntries_CreatesNoFilesAsync() {
        CueCacheSaveResult saved = await store.SaveAsync(directory, "01", [], CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(saved.EntriesWritten, Is.Zero);
            Assert.That(Directory.Exists(directory), Is.False);
        }
    }

    [Test]
    public async Task SaveAsync_Twice_LeavesNoTemporaryFilesAsync() {
        await store.SaveAsync(directory, "01", entries, CancellationToken.None);
        await store.SaveAsync(directory, "01", entries.Take(3).ToList(), CancellationToken.None);

        CueCache loaded = await store.LoadAsync(directory, "01", CancellationToken.None);

        using (Assert.EnterMultipleScope()) {
            Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
            Assert.That(loaded.Entries, Has.Count.EqualTo(3));
        }
    }

    private async Task EditIndexAsync(Action<JsonNode> edit) {
        string path = CueCacheStore.IndexPath(directory, "01");
        JsonNode node = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        edit(node);
        await File.WriteAllTextAsync(path, node.ToJsonString());
    }
}
