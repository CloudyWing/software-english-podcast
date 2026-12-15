using System.Xml.Linq;
using PodcastSynthesis.Episodes;

namespace PodcastSynthesis.Cues;

public sealed record Cue(int Index, string VoiceName, IReadOnlyList<ContainerElement> AncestorChain,
    string DisplayText, IReadOnlyList<XNode> SsmlFragment, int SourceLine);
