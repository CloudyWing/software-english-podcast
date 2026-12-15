using System.Xml.Linq;
using NUnit.Framework;
using PodcastSynthesis.Cues;

namespace PodcastSynthesis.Tests;

public sealed class DisplayTextExtractorTests {
    [Test]
    public void Extract_UsesSubContentAndCollapsesWhitespace() {
        XElement sub = new("sub", new XAttribute("alias", "C P U"), "CPU");
        string result = new DisplayTextExtractor().Extract([new XText("  Check  "), sub, new XText(" now  ")]);
        Assert.That(result, Is.EqualTo("Check CPU now"));
    }
}
