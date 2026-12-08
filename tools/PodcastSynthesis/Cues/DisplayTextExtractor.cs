using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodcastSynthesis.Cues;

public sealed class DisplayTextExtractor {
    public string Extract(IEnumerable<XNode> nodes) {
        return Regex.Replace(string.Concat(nodes.Select(n => n is XElement element ? element.Value : ((XText)n).Value)), @"\s+", " ").Trim();
    }
}
