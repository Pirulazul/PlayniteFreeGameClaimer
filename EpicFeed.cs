// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal sealed class EpicFeed : IStoreFeed
    {
        public Store Store => Store.Epic;

        public async Task<Snapshot> Read(HttpClient client, string country, CancellationToken token)
        {
            var json = await Feed.Get(client, "https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions"
                + "?locale=" + (country == "ES" ? "es-ES" : "en-US") + "&country=" + country
                + "&allowCountries=" + country, token).ConfigureAwait(false);
            return Parse(json);
        }

        internal static Snapshot Parse(JObject json)
        {
            var result = new Snapshot();
            var elements = json.SelectToken("data.Catalog.searchStore.elements") as JArray
                ?? throw new InvalidDataException("Missing Epic catalog.");
            foreach (var item in elements)
            {
                if (!(item is JObject product) || product.Property("promotions") == null)
                {
                    result.Complete = false;
                    continue;
                }
                var promotions = item["promotions"] as JObject;
                if (promotions == null)
                {
                    if (item["promotions"].Type != JTokenType.Null) result.Complete = false;
                    continue;
                }
                foreach (var key in new[] { "promotionalOffers", "upcomingPromotionalOffers" })
                {
                    if (!(promotions[key] is JArray groups))
                    {
                        result.Complete = false;
                        continue;
                    }
                    foreach (var group in groups)
                    {
                        if (!(group["promotionalOffers"] is JArray offers))
                        {
                            result.Complete = false;
                            continue;
                        }
                        foreach (var offer in offers.Where(o => (int?)o.SelectToken("discountSetting.discountPercentage") == 0))
                            Add(result, item, offer, key == "promotionalOffers");
                    }
                }
            }
            return result;
        }

        private static void Add(Snapshot result, JToken item, JToken promotion, bool currentGroup)
        {
            var id = (string)item["id"];
            var ns = (string)item["namespace"];
            var title = (string)item["title"];
            var start = Feed.Date(promotion["startDate"]);
            var end = Feed.Date(promotion["endDate"]);
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(ns) ||
                string.IsNullOrWhiteSpace(title) || start == null || end == null || start >= end)
            {
                result.Complete = false;
                return;
            }

            var price = item.SelectToken("price.totalPrice");
            var categories = (item["categories"] as JArray)?.Select(x => (string)x["path"]).ToArray() ?? new string[0];
            var kind = (string)item["offerType"];
            var vaulted = categories.Contains("freegames/vaulted", StringComparer.Ordinal) &&
                categories.Contains("games", StringComparer.Ordinal);
            var slug = (item["catalogNs"]?["mappings"] as JArray)?.FirstOrDefault(x => (string)x["pageType"] == "productHome")?["pageSlug"]?.ToString();
            slug = slug ?? (item["offerMappings"] as JArray)?.FirstOrDefault()?["pageSlug"]?.ToString()
                ?? (string)item["productSlug"];
            if (vaulted)
            {
                // Epic exposes a separate zero-price offer for the revealed product.
                // The teaser has only a campaign URL, with no product page.
                if (!Regex.IsMatch(slug ?? "", @"^[A-Za-z0-9][A-Za-z0-9_-]*(?:/home)?$")) return;
                if ((int?)price?["discountPrice"] == null) { result.Complete = false; return; }
                if ((int?)price["discountPrice"] != 0) return;
            }
            else
            {
                if ((bool?)item["isCodeRedemptionOnly"] == true ||
                    (int?)price?["originalPrice"] <= 0 ||
                    (currentGroup && (int?)price?["discountPrice"] > 0)) return;
                if ((int?)price?["originalPrice"] == null ||
                    (currentGroup && (int?)price?["discountPrice"] == null))
                {
                    result.Complete = false;
                    return;
                }
                if (categories.Any(x => x != null && x.StartsWith("applications", StringComparison.Ordinal)) ||
                    !(kind == "BASE_GAME" || kind == "DLC" || kind == "ADD_ON" || kind == "BUNDLE" || kind == "EDITION")) return;
            }
            slug = slug ?? (string)item["urlSlug"];
            var url = "https://store.epicgames.com/free-games";
            if (!string.IsNullOrWhiteSpace(slug) && slug != "[]")
                url = "https://store.epicgames.com/" + (kind == "BUNDLE" ? "bundles/" : "p/")
                    + Uri.EscapeDataString(slug.Split('/')[0]);
            result.Offers.Add(new Offer
            {
                Id = ns + "/" + id, Title = title, Url = url, Start = start, End = end,
                Category = kind == "DLC" || kind == "ADD_ON" ? Category.Dlc : Category.Game
            });
        }
    }
}
