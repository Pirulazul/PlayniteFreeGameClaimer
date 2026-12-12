// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Parser.Html;

namespace PlayniteFreeGameClaimer
{
    internal static class PrimeAnnouncements
    {
        public static async Task<bool> FillMissing(HttpClient http, IEnumerable<Cycle> cycles, DateTimeOffset now, CancellationToken token)
        {
            var pending = cycles.Where(c => c.Store == Store.Prime && Ledger.Active(c, now) &&
                c.Offer.Destination == Destination.Unknown).ToList();
            if (pending.Count == 0) return false;

            var articles = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(offset => Read(http, now.AddMonths(-offset), token)));
            return Apply(pending, articles.SelectMany(entries => entries));
        }

        private static async Task<KeyValuePair<string, Destination>[]> Read(HttpClient http, DateTimeOffset month, CancellationToken token)
        {
            var slug = month.ToString("MMMM-yyyy", CultureInfo.InvariantCulture).ToLowerInvariant();
            var url = "https://www.amazongamestudios.com/en-us/news/articles/luna-" + slug;
            try
            {
                using (var response = await http.GetAsync(url, token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode || response.RequestMessage.RequestUri.Host != "www.amazongamestudios.com")
                        return Array.Empty<KeyValuePair<string, Destination>>();
                    var html = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return Parse(html).ToArray();
                }
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                return Array.Empty<KeyValuePair<string, Destination>>();
            }
        }

        internal static IEnumerable<KeyValuePair<string, Destination>> Parse(string html)
        {
            var document = new HtmlParser().Parse(html);
            foreach (var item in document.QuerySelectorAll("li"))
            {
                var match = Regex.Match(item.TextContent.Trim(),
                    @"^(.+?)\s*\(\s*[A-Za-z]+\s+\d{1,2}\s*,\s*([^()]+)\s*\)\.?$");
                if (!match.Success) continue;
                var destination = PrimeTarget.DestinationFromLabels(new Newtonsoft.Json.Linq.JArray(match.Groups[2].Value.Trim()));
                if (destination != Destination.Unknown)
                    yield return new KeyValuePair<string, Destination>(TitleKey(match.Groups[1].Value), destination);
            }
        }

        internal static bool Apply(IEnumerable<Cycle> cycles, IEnumerable<KeyValuePair<string, Destination>> entries)
        {
            var destinations = entries.ToLookup(entry => entry.Key, entry => entry.Value);
            var changed = false;
            foreach (var cycle in cycles.Where(c => c.Store == Store.Prime && c.Offer.Destination == Destination.Unknown))
            {
                var key = TitleKey(cycle.Offer.Title);
                if (key.Length == 0) continue;
                var matches = destinations[key].Distinct().ToArray();
                if (matches.Length != 1) continue;
                cycle.Offer.Destination = matches[0];
                cycle.InvalidateCheck();
                changed = true;
            }
            return changed;
        }

        internal static string TitleKey(string title) => PrimeTarget.NormalizeTitle(title);
    }
}
