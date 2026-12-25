using System.Xml;
using NUnit.Framework;
using PodcastSynthesis.Episodes;
using PodcastSynthesis.Vtt;

namespace PodcastSynthesis.Tests;

public sealed class CaptionTranslationBuilderTests {
    [Test]
    public void Build_KeywordBlocks_MapsTermAndSentencesToChinese() {
        IReadOnlyDictionary<int, string> translations = Build("""
            <voice name="zh-TW-HsiaoChenNeural">中央處理器</voice>
            <voice name="en-US-PhoebeMultilingualNeural">CPU...
            CPU stands for Central Processing Unit.
            It runs code; keep it cool.</voice>
            <voice name="zh-TW-HsiaoChenNeural">CPU 是縮寫。
            它執行程式碼；要保持低溫。</voice>
            """);

        Assert.That(translations, Is.EqualTo(new Dictionary<int, string> {
            [2] = "中央處理器",
            [3] = "CPU 是縮寫。",
            [4] = "它執行程式碼；要保持低溫。"
        }));
    }

    [Test]
    public void Build_SentenceCountsDiffer_LeavesSentencesUntranslated() {
        IReadOnlyDictionary<int, string> translations = Build("""
            <voice name="en-US-PhoebeMultilingualNeural">One. Two.</voice>
            <voice name="zh-TW-HsiaoChenNeural">一。二。三。</voice>
            """);

        Assert.That(translations, Is.Empty);
    }

    [Test]
    public void Build_DialogueWithInstructions_MapsEnglishCuesInOrder() {
        IReadOnlyDictionary<int, string> translations = Build("""
            <voice name="en-US-PhoebeMultilingualNeural"><prosody rate="+10%">當然。
            First. Second.
            <?caption-zh 第一。?>
            <?caption-zh 第二。?></prosody></voice>
            """);

        Assert.That(translations, Is.EqualTo(new Dictionary<int, string> { [2] = "第一。", [3] = "第二。" }));
    }

    [Test]
    public void Build_InstructionCountDiffers_Throws() {
        Assert.That(() => Build("""
            <voice name="en-US-PhoebeMultilingualNeural"><prosody rate="+10%">First. Second.
            <?caption-zh 第一。?></prosody></voice>
            """), Throws.TypeOf<XmlException>());
    }

    private static IReadOnlyDictionary<int, string> Build(string voices) {
        using TestWorkspace workspace = new();
        string path = workspace.PathOf("episode.xml");
        File.WriteAllText(path, $"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"zh-TW\">{voices}</speak>");
        return new CaptionTranslationBuilder().Build(new EpisodeParser().Parse(path));
    }
}
