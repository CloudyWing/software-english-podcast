using System.Xml.Linq;

namespace PodcastSynthesis.Episodes;

public sealed record ContainerElement(XName Name, IReadOnlyList<XAttribute> Attributes);
