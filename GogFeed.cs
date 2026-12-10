// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal sealed class GogFeed : IStoreFeed
    {
        public Store Store => Store.Gog;
        private const string Page = "https://sections.gog.com/v1/pages/2f";

        public async Task<Snapshot> Read(HttpClient client, string country, CancellationToken token)
        {
            var result = new Snapshot();
            var page = await Feed.Get(client, Page + "?locale=en-US", token).ConfigureAwait(false);
            var sections = page["sections"] as JArray ?? throw new InvalidDataException("Missing GOG sections.");
            foreach (var section in sections)
            {
                var type = (string)section["sectionType"];
                if (type == null) { result.Complete = false; continue; }
                if (type != "GIVEAWAY_SECTION") continue;
                var id = (string)section["sectionId"];
                if (string.IsNullOrWhiteSpace(id)) { result.Complete = false; continue; }
                try
                {
                    var data = await Feed.Get(client, Page + "/sections/" + Uri.EscapeDataString(id)
                        + "?locale=en-US", token).ConfigureAwait(false);
                    var product = data.SelectToken("properties.product");
                    var title = (string)product?["title"];
                    var end = Feed.Date(data.SelectToken("properties.endDate"));
                    if (string.IsNullOrWhiteSpace(title) || !end.HasValue) { result.Complete = false; continue; }
                    if (end <= DateTimeOffset.UtcNow) continue;
                    result.Offers.Add(new Offer
                    {
                        Id = id + "/" + ((string)product["slug"] ?? title),
                        Title = title, End = end, Url = "https://www.gog.com/", Category = Category.Game,
                        GogProduct = long.TryParse((string)product["id"], out var productId) ? productId : 0
                    });
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    result.Complete = false;
                }
            }
            return result;
        }
    }
}
