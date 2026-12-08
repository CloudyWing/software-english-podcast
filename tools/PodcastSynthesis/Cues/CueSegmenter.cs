using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Cues;

public sealed class CueSegmenter {
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase) {
        "e.g", "i.e", "vs", "etc", "Mr", "Ms", "Dr", "No"
    };
    private static readonly XNamespace Ssml = "http://www.w3.org/2001/10/synthesis";
    private static readonly XNamespace Mstts = "http://www.w3.org/2001/mstts";
    private readonly DisplayTextExtractor extractor = new();

    public IReadOnlyList<Cue> Segment(VoiceBlock voice, int startIndex = 1) {
        List<Token> tokens = [];
        Flatten(voice.Element, [], tokens);
        List<Draft> drafts = [];
        List<XNode> fragment = [];
        IReadOnlyList<ContainerElement> chain = [];
        int line = 0;

        void Flush() {
            if (fragment.Count > 0 && extractor.Extract(fragment).Length > 0) {
                drafts.Add(new Draft(chain, [.. fragment], line));
            }
            fragment.Clear();
            line = 0;
        }

        for (int i = 0; i < tokens.Count; i++) {
            Token token = tokens[i];
            if (fragment.Count > 0 && !SameChain(chain, token.Chain)) {
                Flush();
            }
            chain = token.Chain;
            if (token.Node is XElement atom) {
                line = line == 0 ? token.Line : line;
                fragment.Add(new XElement(atom));
                continue;
            }
            string text = ((XText)token.Node).Value;
            for (int j = 0; j < text.Length; j++) {
                char ch = text[j];
                if (ch is '\n' or '\r') {
                    Flush();
                    continue;
                }
                line = line == 0 ? token.Line : line;
                Append(fragment, ch);
                char? following = i + 1 < tokens.Count && SameChain(chain, tokens[i + 1].Chain)
                    ? tokens[i + 1].Node is XText followingText && followingText.Value.Length > 0
                        ? followingText.Value[0] : 'x'
                    : null;
                if (IsBoundary(text, j, following)) {
                    while (j + 1 < text.Length && (text[j + 1] == ch && ch is '.' or '…')) {
                        Append(fragment, text[++j]);
                    }
                    while (j + 1 < text.Length && "\"'」』”’)）]】".Contains(text[j + 1])) {
                        Append(fragment, text[++j]);
                    }
                    Flush();
                }
            }
        }
        Flush();

        if (!drafts.Any(d => extractor.Extract(d.Nodes).EnumerateRunes().Any(Rune.IsLetterOrDigit))) {
            Console.Error.WriteLine("W-EMPTY-BLOCK");
            return [];
        }

        for (int i = 0; i < drafts.Count; i++) {
            if (extractor.Extract(drafts[i].Nodes).EnumerateRunes().Any(Rune.IsLetterOrDigit)) {
                continue;
            }
            int target = i > 0 && SameChain(drafts[i - 1].Chain, drafts[i].Chain) ? i - 1
                : i + 1 < drafts.Count && SameChain(drafts[i + 1].Chain, drafts[i].Chain) ? i + 1 : -1;
            if (target >= 0) {
                if (target < i) {
                    drafts[target].Nodes.AddRange(drafts[i].Nodes);
                } else {
                    drafts[target].Nodes.InsertRange(0, drafts[i].Nodes);
                }
                drafts.RemoveAt(i--);
            } else {
                string name = drafts[i].Chain.LastOrDefault()?.Name.ToString() ?? voice.Element.Name.ToString();
                throw new UnsupportedSsmlElementException(name, drafts[i].Line);
            }
        }
        string voiceName = (string?)voice.Element.Attribute("name") ?? "";
        return drafts.Select((d, i) => new Cue(startIndex + i, voiceName, d.Chain,
            extractor.Extract(d.Nodes), d.Nodes, d.Line)).ToArray();
    }

    private static void Flatten(XElement element, IReadOnlyList<ContainerElement> chain, List<Token> tokens) {
        foreach (XNode node in element.Nodes()) {
            int line = (node as IXmlLineInfo)?.LineNumber ?? 0;
            if (node is XText text) {
                tokens.Add(new Token(new XText(text.Value), chain, line));
            } else if (node is XElement child) {
                if (child.Name == Ssml + "sub") {
                    tokens.Add(new Token(child, chain, line));
                } else if (child.Name == Mstts + "express-as" || child.Name == Ssml + "prosody" || child.Name == Ssml + "lang") {
                    ContainerElement container = new(child.Name, child.Attributes().Select(a => new XAttribute(a)).ToArray());
                    Flatten(child, [.. chain, container], tokens);
                } else {
                    throw new UnsupportedSsmlElementException(child.Name.ToString(), line);
                }
            }
        }
    }

    private static bool SameChain(IReadOnlyList<ContainerElement> left, IReadOnlyList<ContainerElement> right) {
        return left.Count == right.Count && left.Zip(right).All(p => ReferenceEquals(p.First, p.Second));
    }

    private static void Append(List<XNode> nodes, char ch) {
        if (nodes.LastOrDefault() is XText text) {
            text.Value += ch;
        } else {
            nodes.Add(new XText(ch.ToString()));
        }
    }

    private static bool IsBoundary(string text, int index, char? following) {
        char ch = text[index];
        if ("。！？；…".Contains(ch)) {
            return true;
        }
        if (ch is not ('.' or '!' or '?')) {
            return false;
        }
        int next = index + 1;
        while (next < text.Length && text[next] == '.' && ch == '.') {
            next++;
        }
        char? nextChar = next < text.Length ? text[next] : following;
        if (nextChar.HasValue && !char.IsWhiteSpace(nextChar.Value) && !"\"'」』”’)）]】".Contains(nextChar.Value)) {
            return false;
        }
        if (ch == '.' && index > 0) {
            if (char.IsDigit(text[index - 1])) {
                return false;
            }
            Match word = Regex.Match(text[..index], @"[\p{L}\.]+$");
            if (Abbreviations.Contains(word.Value)) {
                return false;
            }
        }
        return true;
    }

    private sealed record Token(XNode Node, IReadOnlyList<ContainerElement> Chain, int Line);
    private sealed record Draft(IReadOnlyList<ContainerElement> Chain, List<XNode> Nodes, int Line);
}
