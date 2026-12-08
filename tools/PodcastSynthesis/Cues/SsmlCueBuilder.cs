using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Cues;

public sealed class SsmlCueBuilder {
    public string Build(EpisodeDocument episode, VoiceBlock voice, Cue cue) {
        XElement root = new(episode.RootName, episode.RootAttributes.Select(a => new XAttribute(a)));
        XElement voiceElement = new(voice.Element.Name, voice.Element.Attributes().Select(a => new XAttribute(a)));
        root.Add(voiceElement);
        XElement current = voiceElement;
        foreach (ContainerElement container in cue.AncestorChain) {
            XElement child = new(container.Name, container.Attributes.Select(a => new XAttribute(a)));
            current.Add(child);
            current = child;
        }
        List<XNode> nodes = cue.SsmlFragment.Select(node => node is XElement element
            ? (XNode)new XElement(element) : new XText(Regex.Replace(((XText)node).Value, @"\s+", " "))).ToList();
        if (nodes.FirstOrDefault() is XText first) {
            first.Value = first.Value.TrimStart();
        }
        if (nodes.LastOrDefault() is XText last) {
            last.Value = last.Value.TrimEnd();
        }
        foreach (XNode node in nodes) {
            current.Add(node);
        }
        return root.ToString(SaveOptions.DisableFormatting);
    }
}
