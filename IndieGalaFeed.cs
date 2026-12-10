// SPDX-License-Identifier: GPL-3.0-only
// IndieGala catalog selectors adapted from spin311/epic-free-games-claim on 2026-12-10.
// See NOTICE.md for attribution and original license.
using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Parser.Html;

namespace PlayniteFreeGameClaimer
{
    internal sealed class IndieGalaFeed : IStoreFeed
    {
        public Store Store => Store.IndieGala;
        private const string Home = "https://freebies.indiegala.com/";

        public async Task<Snapshot> Read(HttpClient client, string country, CancellationToken token)
        {
            using (var response = await client.GetAsync(Home, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage.RequestUri.Host != "freebies.indiegala.com")
                    throw new InvalidDataException("Unexpected IndieGala host.");
                return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }

        internal static Snapshot Parse(string html)
        {
            var result = new Snapshot();
            var cards = new HtmlParser().Parse(html).QuerySelectorAll(".products-col-inner");
            if (cards.Length == 0) throw new InvalidDataException("IndieGala catalog could not be verified.");
            foreach (var card in cards)
            {
                var href = card.QuerySelector("a.fit-click")?.GetAttribute("href");
                var title = card.QuerySelector(".product-title")?.TextContent?.Trim();
                var image = card.QuerySelector("img")?.GetAttribute("data-img-src") ?? "";
                var match = Regex.Match(image, @"/imgs/devs/freebies/products/([^/]+)/", RegexOptions.IgnoreCase);
                if (!Guid.TryParse(match.Groups[1].Value, out var product) || string.IsNullOrWhiteSpace(title) ||
                    string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(new Uri(Home), href, out var url) ||
                    url.Scheme != "https" || url.Host != "freebies.indiegala.com" ||
                    url.AbsolutePath.Trim('/').Length == 0 || url.AbsolutePath.Trim('/').Contains("/"))
                {
                    result.Complete = false;
                    continue;
                }

                result.Offers.Add(new Offer
                {
                    Id = product.ToString("D"), Title = title, Url = url.GetLeftPart(UriPartial.Path),
                    Category = Category.Game
                });
            }
            return result;
        }
    }
}
