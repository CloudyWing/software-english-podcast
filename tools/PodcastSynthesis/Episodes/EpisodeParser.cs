using System.Xml;
using System.Xml.Linq;

namespace PodcastSynthesis.Episodes;

public sealed class EpisodeParser {
    public EpisodeDocument Parse(string path) {
        XDocument document = XDocument.Load(path, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        XElement root = document.Root ?? throw new XmlException("Missing root element.");
        XNamespace ssml = "http://www.w3.org/2001/10/synthesis";
        if (root.Name != ssml + "speak") {
            throw new XmlException("Expected speak root.");
        }
        return new EpisodeDocument(root.Name, root.Attributes().Select(a => new XAttribute(a)).ToArray(),
            root.Elements().Select(e => e.Name == ssml + "voice"
                ? new VoiceBlock(e)
                : throw new XmlException($"Unsupported element {e.Name} at line {((IXmlLineInfo)e).LineNumber}.")).ToArray());
    }
}
