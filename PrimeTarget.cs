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
        // Canonical Epic product pages, independently checked against their storefront titles.
        private static readonly Dictionary<string, string> EpicProductSlugs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CLEM"] = "clem-d637c0",
            ["BLOODSHED"] = "bloodshed-849737",
            ["RADIOLIGHT"] = "radiolight-2c8925",
            ["WARHAMMER 40,000: SPACE MARINE - MASTER CRAFTED EDITION"] = "warhammer-40000-space-marine-master-crafted-edition"
        };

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
            var matches = products.Where(product => ((string)product["productType"] == "game" || (string)product["productType"] == "pack") &&
                (slug == null ? NormalizeTitle((string)product["title"]) == expected :
                string.Equals((string)product["slug"], slug, StringComparison.OrdinalIgnoreCase)))
                .Select(p => long.TryParse((string)p["id"], out var id) ? id : 0)
                .Where(id => id > 0).Distinct().ToArray();
            return matches.Length == 1 ? matches[0] : 0;
        }

        internal static string NormalizeTitle(string title) =>
            Regex.Replace((title ?? "").Replace("™", "").Replace("®", "").Normalize(NormalizationForm.FormKC), @"\s+", " ")
                .Trim().ToUpperInvariant();

        internal static string EpicCandidate(Offer offer)
        {
            var official = OfficialEpicPage(offer.Title);
            if (official != null) return official;
            if (!Uri.TryCreate(offer.Url, UriKind.Absolute, out var url) || !PrimeFeed.IsLuna(url.Host)) return null;
            var slug = Regex.Match(url.AbsolutePath, @"^/claims/([a-z0-9][a-z0-9-]*)-(?:epic|egs)/dp/[^/]+$", RegexOptions.IgnoreCase);
            if (slug.Success) return "https://store.epicgames.com/p/" + slug.Groups[1].Value.ToLowerInvariant();
            var title = Regex.Replace(NormalizeTitle(offer.Title).ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
            return title.Length == 0 ? null : "https://store.epicgames.com/p/" + title;
        }

        internal static string OfficialEpicPage(string title) =>
            EpicProductSlugs.TryGetValue(PrimeAnnouncements.TitleKey(title), out var slug)
                ? "https://store.epicgames.com/p/" + slug : null;
    }
}
