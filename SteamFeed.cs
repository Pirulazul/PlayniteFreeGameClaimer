// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal sealed class SteamFeed : IStoreFeed
    {
        public Store Store => Store.Steam;
        internal const string Origin = "https://store.steampowered.com";

        public async Task<Snapshot> Read(HttpClient client, string country, CancellationToken token)
        {
            var result = new Snapshot();
            var apps = new HashSet<int>();
            const int pageSize = 50;
            for (var offset = 0; offset < 150; offset += pageSize)
            {
                var page = await Feed.Get(client, Origin + "/search/results/?start=" + offset
                    + "&count=50&maxprice=free&specials=1&infinite=1&l=english&cc=" + country, token).ConfigureAwait(false);
                var html = (string)page["results_html"];
                var count = (int?)page["total_count"];
                if (html == null || !count.HasValue) throw new InvalidDataException("Missing Steam search.");
                var matches = Regex.Matches(html, @"\bdata-ds-appid=""(\d+)""", RegexOptions.CultureInvariant);
                if (count > offset && matches.Count == 0) result.Complete = false;
                foreach (Match match in matches)
                    if (int.TryParse(match.Groups[1].Value, out var app) && app > 0) apps.Add(app);
                if (offset + pageSize >= count) break;
                if (offset + pageSize == 150) result.Complete = false;
            }

            foreach (var app in apps)
            {
                var id = app.ToString(CultureInfo.InvariantCulture);
                try
                {
                    var item = await Feed.Get(client, Origin + "/api/appdetails?appids=" + id
                        + "&l=english&cc=" + country, token).ConfigureAwait(false);
                    var data = item[id]?["data"] as JObject;
                    if (data == null) { result.Complete = false; continue; }
                    result.Offers.AddRange(Parse(app, data));
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    result.Complete = false;
                }
            }
            return result;
        }

        internal static IEnumerable<Offer> Parse(int app, JObject data)
        {
            var type = (string)data["type"];
            var title = (string)data["name"];
            if ((type != "game" && type != "dlc") || string.IsNullOrWhiteSpace(title)) yield break;
            foreach (var group in data["package_groups"] as JArray ?? new JArray())
            foreach (var package in group["subs"] as JArray ?? new JArray())
            {
                if ((bool?)package["is_free_license"] != true ||
                    (int?)package["price_in_cents_with_discount"] != 0 ||
                    ((string)package["option_text"] ?? "").IndexOf("Limited Free Promotional Package",
                        StringComparison.OrdinalIgnoreCase) < 0 ||
                    !int.TryParse((string)package["packageid"], out var sub) || sub <= 0) continue;
                yield return new Offer
                {
                    Id = sub.ToString(CultureInfo.InvariantCulture), Title = title,
                    Url = Origin + "/app/" + app.ToString(CultureInfo.InvariantCulture) + "/",
                    Category = type == "dlc" ? Category.Dlc : Category.Game, SteamApp = app, SteamPackage = sub
                };
            }
        }
    }
}
