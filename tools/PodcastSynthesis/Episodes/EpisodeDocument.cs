using System.Xml.Linq;

namespace PodcastSynthesis.Episodes;

public sealed record EpisodeDocument(XName RootName, IReadOnlyList<XAttribute> RootAttributes, IReadOnlyList<VoiceBlock> Voices);
