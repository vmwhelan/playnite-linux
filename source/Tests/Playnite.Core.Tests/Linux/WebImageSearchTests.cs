using NUnit.Framework;
using Playnite.Linux;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class WebImageSearchTests
    {
        private sealed class FakeHandler : HttpMessageHandler
        {
            public List<string> Urls { get; } = new();
            public string Reply { get; set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Urls.Add(request.RequestUri.AbsoluteUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Reply) });
            }
        }

        // The shape of Bing's results page: a link per result, details HTML-encoded in m, the size in href.
        private const string Page =
            "<a aria-label=\"x\" class=\"iusc\" style=\"height:285px\" m=\"{&quot;purl&quot;:&quot;https://example.com/page&quot;,&quot;murl&quot;:&quot;https://example.com/cover.jpg&quot;,&quot;turl&quot;:&quot;https://ts4.mm.bing.net/th?id=OIP.a&amp;pid=15.1&quot;,&quot;t&quot;:&quot;Nebula Drift &amp; more&quot;}\" href=\"/images/search?view=detailV2&amp;exph=1500&amp;expw=1000&amp;q=x\" h=\"ID=images\">" +
            "<a class=\"iusc\" m=\"{&quot;murl&quot;:&quot;javascript:alert(1)&quot;}\" href=\"/x\">" +
            "<a class=\"iusc\" m=\"not json\" href=\"/x\">" +
            "<a class=\"iusc\" m=\"{&quot;murl&quot;:&quot;https://example.com/big.png&quot;}\" href=\"/images/search?exph=1080&amp;expw=1920\">";

        [Test]
        public async Task SearchesBingAndParsesResults()
        {
            var handler = new FakeHandler { Reply = Page };
            var images = await new WebImageSearch(new HttpClient(handler)).Search("\"Nebula Drift\" icon", safeSearch: true, transparent: true);

            Assert.AreEqual(1, handler.Urls.Count, "one request per search");
            Assert.That(handler.Urls[0], Does.StartWith("https://www.bing.com/images/async?q=%22Nebula%20Drift%22%20icon")
                .And.Contain("adlt=strict").And.Contain("filterui%3Aphoto-transparent"));
            Assert.AreEqual(2, images.Count, "non-http and broken results are dropped");
            Assert.AreEqual("1000×1500", images[0].SizeText);
            Assert.AreEqual("https://ts4.mm.bing.net/th?id=OIP.a&pid=15.1", images[0].ThumbnailUrl);
            Assert.AreEqual("Nebula Drift & more", images[0].Title);
            Assert.AreEqual("https://example.com/page", images[0].PageUrl);
            Assert.AreEqual("https://example.com/big.png", images[1].ThumbnailUrl, "no thumbnail: the image itself");
            Assert.AreEqual("1920×1080", images[1].SizeText);
        }

        [Test]
        public void SafeSearchLevels()
        {
            Assert.That(WebImageSearch.SearchUrl("x", null, false), Does.Contain("adlt=moderate").And.Not.Contain("qft"));
            Assert.That(WebImageSearch.SearchUrl("x", false, false), Does.Contain("adlt=off"));
        }

        [Test]
        public void ExpandsUpstreamVariables()
        {
            Assert.AreEqual("Nebula Drift 2011 PC (Windows) cover Bluefin Games",
                WebImageSearch.ExpandTerm("{name} {ReleaseYear} {Platform} cover {Developers}", "Nebula Drift", 2011, "PC (Windows)", new[] { "Bluefin Games" }, null));
            Assert.AreEqual("Odd $1 Name wallpaper", WebImageSearch.ExpandTerm("{Name} {ReleaseYear} wallpaper", "Odd $1 Name", null, null, null, null));
            Assert.AreEqual("\"Nebula Drift\" cover", WebImageSearch.ExpandTerm(WebImageSearch.DefaultTerm("cover"), "Nebula Drift", null, null, null, null));
        }
    }
}
