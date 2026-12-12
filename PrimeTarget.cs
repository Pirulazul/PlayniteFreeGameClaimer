// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal sealed class TargetProduct
    {
        public Destination Destination { get; set; }
        public string Url { get; set; }
    }

    internal sealed class PrimeTarget
    {
        private readonly StoreWeb web;
        private readonly HttpClient http;

        public PrimeTarget(StoreWeb web, HttpClient http)
        {
            this.web = web;
            this.http = http;
        }

        public static TargetProduct ProductLink(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var address) || address.Scheme != "https" ||
                !address.IsDefaultPort || address.UserInfo.Length != 0) return null;
            var path = address.AbsolutePath.TrimEnd('/');
            var epic = Regex.Match(path, @"^/(?:[a-z]{2}(?:-[a-zA-Z]{2})?/)?(p|bundles)/([a-zA-Z0-9_-]+)$");
            var gog = Regex.Match(path, @"^/(?:[a-z]{2}/)?game/([a-zA-Z0-9_-]+)$");
            if (address.Host == "store.epicgames.com" && epic.Success)
                return Product(Destination.Epic, "https://store.epicgames.com/" + epic.Groups[1].Value + "/" + epic.Groups[2].Value);
            if ((address.Host == "www.gog.com" || address.Host == "gog.com") && gog.Success)
                return Product(Destination.Gog, "https://www.gog.com/en/game/" + gog.Groups[1].Value);
            if ((address.Host == "www.xbox.com" || address.Host == "apps.microsoft.com" || address.Host == "www.microsoft.com") &&
                Regex.IsMatch(path, @"(?:/store/(?:detail|apps)|/detail|/games/store)/[^/]+(?:/[a-zA-Z0-9]+)?$", RegexOptions.IgnoreCase))
                return Product(Destination.Microsoft, address.GetLeftPart(UriPartial.Path));
            if ((address.Host == "legacygames.com" || address.Host == "www.legacygames.com") &&
                path.StartsWith("/product/", StringComparison.Ordinal) && path.Count(c => c == '/') == 2)
                return Product(Destination.Legacy, address.GetLeftPart(UriPartial.Path));
            return null;
        }

        private static TargetProduct Product(Destination destination, string url) =>
            new TargetProduct { Destination = destination, Url = url };

        public async Task Resolve(Offer offer, CancellationToken token)
        {
            if (offer.Destination == Destination.AmazonGames) return;
            var existing = ProductLink(offer.TargetProductUrl);
            if (existing != null && existing.Destination == offer.Destination) return;
            if (offer.Destination == Destination.Gog) return;
            if (!Uri.TryCreate(offer.Url, UriKind.Absolute, out var url) || !PrimeFeed.IsLuna(url.Host) ||
                !url.AbsolutePath.Contains("/dp/")) return;
            var path = url.AbsolutePath.TrimEnd('/');
            var result = await web.Read(url.AbsoluteUri, u => PrimeFeed.IsLuna(u.Host) &&
                (u.AbsolutePath.TrimEnd('/') == path || u.AbsolutePath.TrimEnd('/') == path + "/details"), @"
const offer = document.querySelector('[data-a-target=""buy-box""]') ||
    document.querySelector('[data-a-target=""buy-box_call-to-action""]')?.closest('section, article');
const description = document.querySelector('[data-a-target=""offer-details""]');
const containers = [offer, description].filter(Boolean);
const links = containers.flatMap(section => Array.from(section.querySelectorAll('a[href]')).map(a => a.href));
const labels = containers.flatMap(section => Array.from(section.querySelectorAll('img[alt]')).map(img => img.alt));
return {links, labels};", token);
            var target = UniqueProduct(result["links"] as JArray, offer.Destination);
            if (target != null)
            {
                offer.Destination = target.Destination;
                offer.TargetProductUrl = target.Url;
            }
            else if (offer.Destination == Destination.Unknown)
            {
                offer.Destination = DestinationFromLabels(result["labels"] as JArray);
            }
        }

        internal static TargetProduct UniqueProduct(JArray links, Destination expected)
        {
            var candidates = (links ?? new JArray()).Select(link => ProductLink((string)link))
                .Where(link => link != null && (expected == Destination.Unknown || link.Destination == expected))
                .GroupBy(link => link.Url, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }

        internal static Destination DestinationFromLabels(JArray labels)
        {
            var matches = (labels ?? new JArray()).Select(label =>
            {
                switch (((string)label ?? "").Trim().ToLowerInvariant())
                {
                    case "epic games store":
                    case "epic games": return Destination.Epic;
                    case "gog":
                    case "gog.com":
                    case "gog code": return Destination.Gog;
                    case "microsoft store":
                    case "xbox": return Destination.Microsoft;
                    case "amazon games":
                    case "amazon games app": return Destination.AmazonGames;
                    case "legacy games":
                    case "legacy games code": return Destination.Legacy;
                    default: return Destination.Unknown;
                }
            }).Where(destination => destination != Destination.Unknown).Distinct().ToArray();
            return matches.Length == 1 ? matches[0] : Destination.Unknown;
        }

        public async Task<long> GogId(Offer offer, string country, CancellationToken token)
        {
            var target = ProductLink(offer.TargetProductUrl);
            var slug = target?.Destination == Destination.Gog ? new Uri(target.Url).Segments.Last() : null;
            var query = Uri.EscapeDataString("like:" + offer.Title);
            var catalog = await Feed.Get(http, "https://catalog.gog.com/v1/catalog?limit=48&locale=en-US&currencyCode=USD&countryCode=" +
                country + "&query=" + query, token);
            return GogId(catalog, offer.Title, slug);
        }

        internal static long GogId(JObject catalog, string title, string slug)
        {
            var products = catalog["products"] as JArray ?? new JArray();
            if ((int?)catalog["pages"] > 1) return 0;
            var expected = NormalizeTitle(title);
            if (slug == null && expected.Length == 0) return 0;
            var matches = products.Where(product => ((string)product["productType"] == "game" || (string)product["productType"] == "pack") &&
                (slug == null ? NormalizeTitle((string)product["title"]) == expected :
                string.Equals((string)product["slug"], slug, StringComparison.OrdinalIgnoreCase)))
                .Select(p => long.TryParse((string)p["id"], out var id) ? id : 0)
                .Where(id => id > 0).Distinct().ToArray();
            return matches.Length == 1 ? matches[0] : 0;
        }

        internal static string NormalizeTitle(string title)
        {
            var text = (title ?? "").Replace("™", "").Replace("®", "").Normalize(NormalizationForm.FormKC);
            // Keep word boundaries at separators, but join contractions and digit groups.
            text = Regex.Replace(text, @"['’ʼ]|(?<=\d),(?=\d)", "");
            return Regex.Replace(text, @"[\p{P}\s]+", " ").Trim().ToUpperInvariant();
        }

        internal static bool MatchesTitle(string title, JArray headings)
        {
            var key = NormalizeTitle(title);
            return key.Length > 0 && headings != null && headings.Any(h => NormalizeTitle((string)h) == key);
        }

        internal static string UniqueEpicPage(string title, JArray cards)
        {
            if (cards == null) return null;
            var urls = cards.OfType<JObject>()
                .Where(card => MatchesTitle(title, card["titles"] as JArray))
                .Select(card => ProductLink((string)card["url"]))
                .Where(link => link?.Destination == Destination.Epic)
                .Select(link => link.Url).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return urls.Length == 1 ? urls[0] : null;
        }

        public async Task<string> FindEpicPage(string title, CancellationToken token)
        {
            var query = NormalizeTitle(title);
            if (query.Length == 0) return null;
            var url = "https://store.epicgames.com/en-US/browse?q=" + Uri.EscapeDataString(query.ToLowerInvariant())
                + "&sortBy=relevancy&sortDir=DESC&count=40";
            var result = await web.Read(url, u => u.Host == "store.epicgames.com" &&
                u.AbsolutePath.TrimEnd('/').EndsWith("/browse", StringComparison.Ordinal), @"
for (let i = 0; i < 16; i++) {
    const links = Array.from(document.querySelectorAll('main a[href*=""/p/""], main a[href*=""/bundles/""]'));
    if (links.length) {
        const cards = links.map(a => {
            const titles = [a.getAttribute('aria-label'), a.title, ...(a.innerText || '').split('\n')];
            for (const el of a.querySelectorAll('[data-testid=""offer-title""], h2, h3, img[alt]'))
                titles.push(el.alt || el.textContent);
            return {url:a.href, titles:titles.filter(Boolean)};
        });
        return {cards};
    }
    await new Promise(resolve => setTimeout(resolve, 250));
}
return {};", token);
            return UniqueEpicPage(title, result["cards"] as JArray);
        }
    }
}
