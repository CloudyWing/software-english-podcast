using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using PodcastSynthesis.Audio;
using PodcastSynthesis.Pipeline;

namespace PodcastSynthesis.Caching;

public sealed partial class CueCacheStore(IFlacCodec codec) {
    public static string FlacPath(string directory, string episodeNumber) {
        return Path.Combine(directory, $"cue-cache-{episodeNumber}.flac");
    }

    public static string IndexPath(string directory, string episodeNumber) {
        return Path.Combine(directory, $"cue-cache-{episodeNumber}.json");
    }

    public static bool AnyFileExists(string directory, string episodeNumber) {
        return File.Exists(FlacPath(directory, episodeNumber)) || File.Exists(IndexPath(directory, episodeNumber));
    }

    public async Task<CueCache> LoadAsync(string directory, string episodeNumber, CancellationToken cancellationToken) {
        string flacPath = FlacPath(directory, episodeNumber);
        string indexPath = IndexPath(directory, episodeNumber);
        bool hasFlac = File.Exists(flacPath);
        bool hasIndex = File.Exists(indexPath);
        if (!hasFlac && !hasIndex) {
            return CueCache.Absent;
        }
        if (!hasFlac || !hasIndex) {
            return CueCache.Invalid(hasFlac ? "missing-index" : "missing-flac");
        }

        CueCacheIndex? index;
        try {
            index = CueCacheIndex.Parse(await File.ReadAllTextAsync(indexPath, cancellationToken).ConfigureAwait(false));
        } catch (JsonException) {
            return CueCache.Invalid("index-unreadable");
        }
        string? headerProblem = ValidateHeader(index, episodeNumber);
        if (headerProblem is not null) {
            return CueCache.Invalid(headerProblem);
        }
        string? entryProblem = ValidateEntries(index!);
        if (entryProblem is not null) {
            return CueCache.Invalid(entryProblem);
        }

        byte[] decoded;
        try {
            decoded = await codec.DecodeAsync(flacPath, cancellationToken).ConfigureAwait(false);
        } catch (FfmpegException) {
            return CueCache.Invalid("flac-decode-failed");
        }
        if (decoded.LongLength != index!.TotalSamples * SynthesisThresholds.BytesPerSample) {
            return CueCache.Invalid("sample-count-mismatch");
        }
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(decoded)), index.PcmSha256, StringComparison.Ordinal)) {
            return CueCache.Invalid("pcm-hash-mismatch");
        }

        Dictionary<string, ReadOnlyMemory<byte>> entries = new(StringComparer.Ordinal);
        foreach (CueCacheEntry entry in index.Entries) {
            entries[entry.Key] = new ReadOnlyMemory<byte>(
                decoded,
                checked((int)(entry.StartSample * SynthesisThresholds.BytesPerSample)),
                checked((int)(entry.SampleCount * SynthesisThresholds.BytesPerSample))
            );
        }
        return new CueCache(CueCacheLoadStatus.Loaded, null, entries);
    }

    public async Task<CueCacheSaveResult> SaveAsync(
        string directory,
        string episodeNumber,
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> entries,
        CancellationToken cancellationToken
    ) {
        if (entries.Count == 0) {
            return new CueCacheSaveResult(0, null);
        }

        using MemoryStream combined = new();
        List<CueCacheEntry> indexEntries = [];
        long position = 0;
        foreach ((string key, ReadOnlyMemory<byte> pcm) in entries) {
            long samples = pcm.Length / SynthesisThresholds.BytesPerSample;
            indexEntries.Add(new CueCacheEntry(key, position, samples));
            await combined.WriteAsync(pcm, cancellationToken).ConfigureAwait(false);
            position += samples;
        }
        byte[] allPcm = combined.ToArray();
        string hash = Convert.ToHexStringLower(SHA256.HashData(allPcm));
        CueCacheIndex index = new(
            CueCacheIndex.SchemaName,
            episodeNumber,
            SynthesisThresholds.SampleRate,
            1,
            16,
            position,
            hash,
            indexEntries
        );

        Directory.CreateDirectory(directory);
        string flacPath = FlacPath(directory, episodeNumber);
        string indexPath = IndexPath(directory, episodeNumber);
        string flacTemporary = flacPath + ".tmp";
        string indexTemporary = indexPath + ".tmp";
        try {
            try {
                await codec.EncodeAsync(allPcm, flacTemporary, cancellationToken).ConfigureAwait(false);
                byte[] verified = await codec.DecodeAsync(flacTemporary, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(verified)), hash, StringComparison.Ordinal)) {
                    return new CueCacheSaveResult(0, "cache-write-skipped: FLAC round trip did not match the source PCM");
                }
            } catch (FfmpegException exception) {
                return new CueCacheSaveResult(0, $"cache-write-skipped: {exception.Message.Trim()}");
            }
            await File.WriteAllTextAsync(indexTemporary, index.ToJson(), cancellationToken).ConfigureAwait(false);
            File.Move(flacTemporary, flacPath, true);
            File.Move(indexTemporary, indexPath, true);
            return new CueCacheSaveResult(indexEntries.Count, null);
        } finally {
            foreach (string temporary in new[] { flacTemporary, indexTemporary }) {
                if (File.Exists(temporary)) {
                    File.Delete(temporary);
                }
            }
        }
    }

    private static string? ValidateHeader(CueCacheIndex? index, string episodeNumber) {
        if (index is null) {
            return "index-unreadable";
        }
        if (index.Schema != CueCacheIndex.SchemaName) {
            return "index-schema-mismatch";
        }
        if (index.SampleRate != SynthesisThresholds.SampleRate || index.Channels != 1 || index.BitsPerSample != 16) {
            return "index-format-mismatch";
        }
        return index.Episode == episodeNumber ? null : "index-episode-mismatch";
    }

    private static string? ValidateEntries(CueCacheIndex index) {
        if (index.Entries is null || index.TotalSamples <= 0) {
            return "index-entries-invalid";
        }
        long position = 0;
        HashSet<string> keys = [];
        foreach (CueCacheEntry entry in index.Entries) {
            if (entry.Key is null || !KeyPattern().IsMatch(entry.Key) || !keys.Add(entry.Key)
                || entry.StartSample != position || entry.SampleCount <= 0) {
                return "index-entries-invalid";
            }
            position += entry.SampleCount;
        }
        return position == index.TotalSamples ? null : "index-entries-invalid";
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex KeyPattern();
}
