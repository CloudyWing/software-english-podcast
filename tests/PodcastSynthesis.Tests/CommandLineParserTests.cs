using NUnit.Framework;
using PodcastSynthesis.Cli;

namespace PodcastSynthesis.Tests;

public sealed class CommandLineParserTests {
    [Test]
    public void Parse_SynthesizeWithCacheDir_ReturnsOptions() {
        string[] args = ["synthesize", "--input", "Episode 01 - Title.xml", "--mp3", "a.mp3", "--vtt", "a.vtt", "--cache-dir", "cache"];

        CommandLineOptions options = new CommandLineParser().Parse(args);

        using (Assert.EnterMultipleScope()) {
            Assert.That(options.Command, Is.EqualTo("synthesize"));
            Assert.That(options.CacheDir, Is.EqualTo("cache"));
            Assert.That(options.Output, Is.EqualTo("a.mp3"));
            Assert.That(options.Vtt, Is.EqualTo("a.vtt"));
        }
    }

    [Test]
    public void Parse_VerifyCache_ReturnsCacheDir() {
        CommandLineOptions options = new CommandLineParser().Parse(["verify-cache", "--cache-dir", "cache"]);

        using (Assert.EnterMultipleScope()) {
            Assert.That(options.Command, Is.EqualTo("verify-cache"));
            Assert.That(options.CacheDir, Is.EqualTo("cache"));
        }
    }

    [TestCase("verify-cache")]
    [TestCase("verify-cache", "--output", "x")]
    public void Parse_VerifyCacheWithoutCacheDirOrWithOtherOptions_Throws(params string[] args) {
        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(args));
    }

    [Test]
    public void Parse_SynthesizeWithoutCacheDir_AcceptsAnyFileName() {
        string[] args = ["synthesize", "--input", "input.xml", "--mp3", "a.mp3", "--vtt", "a.vtt"];

        CommandLineOptions options = new CommandLineParser().Parse(args);

        Assert.That(options.CacheDir, Is.Null);
    }

    [Test]
    public void Parse_CacheDirWithNonEpisodeFileName_ThrowsArgumentException() {
        string[] args = ["synthesize", "--input", "input.xml", "--mp3", "a.mp3", "--vtt", "a.vtt", "--cache-dir", "cache"];

        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(args));
    }

    [TestCase("Episode 1 - Title.xml")]
    [TestCase("episode 01 - Title.xml")]
    [TestCase("Episode 01.xml")]
    public void Parse_CacheDirWithMalformedEpisodeName_ThrowsArgumentException(string fileName) {
        string[] args = ["synthesize", "--input", fileName, "--mp3", "a.mp3", "--vtt", "a.vtt", "--cache-dir", "cache"];

        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(args));
    }

    [Test]
    public void Parse_DuplicateOption_ThrowsArgumentException() {
        string[] args = ["cues", "--input", "a.xml", "--input", "b.xml", "--output", "c.json"];

        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(args));
    }

    [Test]
    public void Parse_UnknownCommand_ThrowsArgumentException() {
        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(["publish", "--input", "a.xml"]));
    }

    [Test]
    public void Parse_SynthesizeWithMaxRequestsPerMinute_ReturnsLimit() {
        string[] args = ["synthesize", "--input", "a.xml", "--mp3", "a.mp3", "--vtt", "a.vtt", "--max-requests-per-minute", "18"];

        CommandLineOptions options = new CommandLineParser().Parse(args);

        Assert.That(options.MaxRequestsPerMinute, Is.EqualTo(18));
    }

    [Test]
    public void Parse_EstimateWithMaxRequestsPerMinute_ReturnsLimit() {
        string[] args = ["estimate", "--input-dir", "episodes", "--max-requests-per-minute", "18"];

        CommandLineOptions options = new CommandLineParser().Parse(args);

        Assert.That(options.MaxRequestsPerMinute, Is.EqualTo(18));
    }

    [Test]
    public void Parse_MaxRequestsPerMinuteNotSpecified_ReturnsNull() {
        string[] synthesize = ["synthesize", "--input", "a.xml", "--mp3", "a.mp3", "--vtt", "a.vtt"];
        string[] estimate = ["estimate", "--input-dir", "episodes"];

        using (Assert.EnterMultipleScope()) {
            Assert.That(new CommandLineParser().Parse(synthesize).MaxRequestsPerMinute, Is.Null);
            Assert.That(new CommandLineParser().Parse(estimate).MaxRequestsPerMinute, Is.Null);
        }
    }

    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("abc")]
    [TestCase("18.5")]
    [TestCase("")]
    [TestCase("2147483648")]
    public void Parse_InvalidMaxRequestsPerMinute_ThrowsArgumentException(string value) {
        string[] synthesize = ["synthesize", "--input", "a.xml", "--mp3", "a.mp3", "--vtt", "a.vtt", "--max-requests-per-minute", value];
        string[] estimate = ["estimate", "--input-dir", "episodes", "--max-requests-per-minute", value];

        using (Assert.EnterMultipleScope()) {
            Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(synthesize));
            Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(estimate));
        }
    }

    [Test]
    public void Parse_DuplicateMaxRequestsPerMinute_ThrowsArgumentException() {
        string[] args = ["estimate", "--input-dir", "episodes", "--max-requests-per-minute", "18", "--max-requests-per-minute", "10"];

        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(args));
    }

    [Test]
    public void Parse_CuesWithMaxRequestsPerMinute_ThrowsArgumentException() {
        string[] args = ["cues", "--input", "a.xml", "--output", "c.json", "--max-requests-per-minute", "18"];

        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(args));
    }

    [Test]
    public void Parse_CuesWithCacheDir_ThrowsArgumentException() {
        string[] args = ["cues", "--input", "Episode 01 - T.xml", "--output", "c.json", "--cache-dir", "cache"];

        Assert.Throws<ArgumentException>(() => new CommandLineParser().Parse(args));
    }
}
