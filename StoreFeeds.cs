// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal sealed class Snapshot
    {
        public List<Offer> Offers { get; } = new List<Offer>();
        public bool Complete { get; set; } = true;
    }

    internal interface IStoreFeed
    {
        Store Store { get; }
        Task<Snapshot> Read(HttpClient client, string country, CancellationToken token);
    }

    internal static class Feed
    {
        public static async Task<JObject> Get(HttpClient client, string url, CancellationToken token)
        {
            using (var response = await client.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }

        public static DateTimeOffset? Date(JToken value) =>
            DateTimeOffset.TryParse((string)value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var date) ? date.ToUniversalTime() : (DateTimeOffset?)null;
    }
}
