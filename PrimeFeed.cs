// SPDX-License-Identifier: GPL-3.0-only
// Luna GraphQL query and destination suffixes adapted from spin311/epic-free-games-claim on 2026-12-10.
// See NOTICE.md for attribution and original license.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal enum Destination { Unknown, AmazonGames, Epic, Gog, Microsoft, Legacy }

    internal sealed class PrimeFeed
    {
        public const string Home = "https://luna.amazon.com/claims/home";
        private static readonly HashSet<string> Hosts = new HashSet<string>(StringComparer.Ordinal)
        {
            "luna.amazon.com", "luna.amazon.fr", "luna.amazon.de", "luna.amazon.co.uk", "luna.amazon.it",
            "luna.amazon.es", "luna.amazon.ca", "luna.amazon.nl", "luna.amazon.com.be", "luna.amazon.pl", "luna.amazon.se"
        };
        private const string Query = @"query PrimeFreeGames($pageSize: Int) {
  currentUser { isSignedIn isAmazonPrime isTwitchPrime }
  games: items(collectionType: FREE_GAMES, pageSize: $pageSize) {
    items {
      id isFGWP isDirectEntitlement
      assets { title externalClaimLink cardMedia { defaultMedia { src1x } } }
      offers { id endTime offerSelfConnection { eligibility { offerState isClaimed canClaim } } }
    }
  }
}";

        public static bool IsLuna(string host) => Hosts.Contains(host);

        public static bool UsesCode(Destination destination) =>
            destination == Destination.Gog || destination == Destination.Microsoft || destination == Destination.Legacy;

        public async Task<string> CaptureCode(StoreWeb web, Offer offer, bool acquire, CancellationToken token)
        {
            if (!Uri.TryCreate(offer.Url, UriKind.Absolute, out var url) || !IsLuna(url.Host) ||
                !url.AbsolutePath.Contains("/dp/")) return null;
            var path = url.AbsolutePath.TrimEnd('/');
            bool Allowed(Uri current) => IsLuna(current.Host) &&
                (current.AbsolutePath.TrimEnd('/') == path || current.AbsolutePath.TrimEnd('/') == path + "/details");
            if (acquire)
            {
                await web.Read(url.AbsoluteUri, Allowed, @"
for (let i = 0; i < 20; i++) {
    if (document.querySelector('[data-a-target=sign-in-button]')) return {state:'login'};
    if (document.querySelector('[data-a-target=try-prime-button]')) return {state:'unavailable'};
    const cta = document.querySelector('button[data-a-target=buy-box_call-to-action]');
    const signedIn = document.querySelector('[data-a-target=user-dropdown-first-name-text]');
    if (signedIn && cta && !cta.disabled && cta.getClientRects().length) {
        cta.click();
        return {state:'opened'};
    }
    await new Promise(resolve => setTimeout(resolve, 250));
}
return {state:'unavailable'};", token);
                await Task.Delay(1500, token);
            }
            if (!UsesCode(offer.Destination)) return null;
            var response = await web.Read(url.AbsoluteUri.TrimEnd('/') + "/details", Allowed, @"
for (let i = 0; i < 20; i++) {
    for (const input of document.querySelectorAll('input[readonly]:not([type=hidden])')) {
        const code = input.value.trim();
        if (/^(?:[A-Z0-9]{5}(?:-[A-Z0-9]{5}){2,4}|(?=[A-Z0-9]*[A-Z])(?=[A-Z0-9]*[0-9])[A-Z0-9]{12,24})$/.test(code))
            return {code};
    }
    await new Promise(resolve => setTimeout(resolve, 250));
}
return {};", token);
            return (string)response["code"];
        }

        public async Task<JObject> Lookup(StoreWeb web, CancellationToken token)
        {
            var body = JsonConvert.SerializeObject(new { operationName = "PrimeFreeGames", variables = new { pageSize = 999 }, query = Query });
            return await web.Read(Home, u => IsLuna(u.Host), @"
let csrf;
for (let i = 0; i < 16; i++) {
    csrf = document.querySelector('input[name=csrf-key]');
    if (csrf && csrf.value) break;
    if (document.querySelector('[data-a-target=sign-in-button]')) return {state:'login'};
    await new Promise(resolve => setTimeout(resolve, 250));
}
if (!csrf || !csrf.value) return {state:'unavailable'};
const response = await fetch('/graphql', {
    method: 'POST', credentials: 'same-origin', cache: 'no-store',
    headers: {'content-type': 'application/json', 'csrf-token': csrf.value,
        'client-id': 'CarboniteApp', 'prime-gaming-language': 'en-US'},
    body: JSON.stringify(" + body + @")
});
if (response.status === 401) return {state:'login'};
if (!response.ok || response.redirected) return {state:'unavailable'};
return await response.json();", token);
        }

        public static Snapshot Parse(JObject payload, DateTimeOffset now)
        {
            var result = new Snapshot();
            var items = payload.SelectToken("data.games.items") as JArray
                ?? throw new InvalidDataException("Missing Luna catalog.");
            if ((bool?)payload.SelectToken("data.currentUser.isSignedIn") != true ||
                (payload["errors"] as JArray)?.Count > 0) throw new InvalidDataException("Luna account or catalog could not be verified.");

            // This feed is personalized. Absence can also mean a different entitlement or account.
            result.Complete = false;
            foreach (var item in items)
            {
                var title = (string)item.SelectToken("assets.title");
                var itemId = (string)item["id"];
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(itemId)) continue;
                var link = (string)item.SelectToken("assets.externalClaimLink");
                var url = ClaimUrl(link);
                var target = PrimeTarget.ProductLink(link);
                var destination = target?.Destination ?? ToDestination(url, (bool?)item["isDirectEntitlement"] == true);
                foreach (var offer in item["offers"] as JArray ?? new JArray())
                {
                    var eligibility = offer.SelectToken("offerSelfConnection.eligibility");
                    var id = (string)offer["id"];
                    var end = Feed.Date(offer["endTime"]);
                    var claimed = (bool?)eligibility?["isClaimed"];
                    if ((string)eligibility?["offerState"] != "LIVE" || !claimed.HasValue ||
                        string.IsNullOrWhiteSpace(id) || end <= now) continue;
                    if ((bool?)eligibility?["canClaim"] == false && claimed != true) continue;

                    result.Offers.Add(new Offer
                    {
                        Id = itemId + "/" + id, Title = title, Url = url, Category = Category.Game,
                        End = end, Destination = destination, TargetProductUrl = target?.Url, DeliveryClaimed = claimed == true,
                        DeliveryCanClaim = (bool?)eligibility?["canClaim"] == true
                    });
                }
            }
            return result;
        }

        private static string ClaimUrl(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var source) || source.Scheme != "https" ||
                !(source.Host == "gaming.amazon.com" || IsLuna(source.Host))) return Home;
            var path = Regex.Match(source.AbsolutePath, @"^(?:/claims)?(/[a-zA-Z0-9_-]+/dp/[a-zA-Z0-9][a-zA-Z0-9._-]*)(?:/details)?/?$");
            return path.Success ? "https://luna.amazon.com/claims" + path.Groups[1].Value : Home;
        }

        private static Destination ToDestination(string link, bool direct)
        {
            var parts = new Uri(link).AbsolutePath.Split('/');
            var name = parts.Length >= 5 ? parts[2].ToLowerInvariant() : "";
            if (name.EndsWith("-epic") || name.EndsWith("-egs")) return Destination.Epic;
            if (name.EndsWith("-gog")) return Destination.Gog;
            if (name.EndsWith("-microsoft") || name.EndsWith("-ms") || name.EndsWith("-xbox")) return Destination.Microsoft;
            if (name.EndsWith("-legacy")) return Destination.Legacy;
            return direct || name.EndsWith("-aga") || name.EndsWith("-amazon-games") ? Destination.AmazonGames : Destination.Unknown;
        }

        public static string RedeemUrl(Destination destination, string offerUrl)
        {
            switch (destination)
            {
                case Destination.Gog: return "https://www.gog.com/en/redeem";
                case Destination.Microsoft: return "https://account.microsoft.com/billing/redeem";
                case Destination.Legacy: return offerUrl;
                default: return offerUrl;
            }
        }
    }
}
