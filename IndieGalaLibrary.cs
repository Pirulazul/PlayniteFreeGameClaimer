// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal sealed class IndieGalaLibrary
    {
        private readonly HashSet<Guid> products = new HashSet<Guid>();

        internal string Status { get; private set; }
        internal int Count => products.Count;

        // Only return matching product UUIDs and a non-sensitive diagnostic.
        internal static async Task<IndieGalaLibrary> Read(StoreWeb web, IEnumerable<Cycle> cycles, CancellationToken token)
        {
            var offers = cycles.Select(c => c.Offer).Where(o => Guid.TryParse(o.Id, out _) &&
                Uri.TryCreate(o.Url, UriKind.Absolute, out var u) && u.Host == "freebies.indiegala.com")
                .Select(o => new { id = o.Id.ToLowerInvariant(), path = new Uri(o.Url).AbsolutePath.TrimEnd('/'),
                    title = PrimeTarget.NormalizeTitle(o.Title) }).ToArray();
            var result = await web.Read("https://www.indiegala.com/library/showcase/1",
                uri => uri.Host == "www.indiegala.com" && uri.IsDefaultPort &&
                    (uri.AbsolutePath.TrimEnd('/') == "/library" ||
                     uri.AbsolutePath.TrimEnd('/') == "/library/showcase" ||
                     uri.AbsolutePath.StartsWith("/library/showcase/", StringComparison.Ordinal) ||
                     uri.AbsolutePath.StartsWith("/login", StringComparison.Ordinal)), @"
const offers = " + JsonConvert.SerializeObject(offers) + @";
if (location.pathname.startsWith('/login') || document.querySelector('.header-top-notlogged'))
    return {state:'login'};
const wanted = new Set(offers.map(o => o.id));
const found = new Set();
const queue = [];
const seen = new Set([location.pathname.replace(/\/$/, '')]);
let pages = 0, reason = 'markup';
function scan(doc) {
    const root = doc.querySelector('.profile-private-page-library-tab-showcase') ||
        (location.pathname.startsWith('/library/showcase') ? doc : null);
    if (!root) return;
    const rows = root.querySelectorAll('ul.profile-private-page-library-list > li, .profile-private-page-library-subitem, [class*=""library-showcase-item""], .profile-private-page-library-item');
    if (rows.length || root.querySelector('.profile-private-page-library-no-results')) {
        pages++;
        reason = 'read';
    }
    for (const row of rows) {
        const ids = row.outerHTML.toLowerCase().match(/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}/g) || [];
        for (const id of ids) if (wanted.has(id)) found.add(id);
        let linked = false;
        for (const a of row.querySelectorAll('a[href]')) {
            let url;
            try { url = new URL(a.getAttribute('href'), location.origin); } catch (_) { continue; }
            if (url.origin !== 'https://freebies.indiegala.com') continue;
            linked = true;
            const offer = offers.find(o => o.path === url.pathname.replace(/\/$/, ''));
            if (offer) found.add(offer.id);
        }
        if (!linked && !ids.length) {
            const title = row.querySelector('.profile-private-page-library-title-row, .profile-private-page-library-title-row-full');
            if (!title) continue;
            const key = title.textContent.replace(/[™®]/g,'').normalize('NFKC').replace(/['’ʼ]|(?<=\d),(?=\d)/g,'')
                .replace(/[\p{P}\s]+/gu,' ').trim().toUpperCase();
            const matches = offers.filter(o => key && o.title === key);
            if (matches.length === 1) found.add(matches[0].id);
        }
    }
    for (const a of doc.querySelectorAll('a[href*=""/library/showcase/""]')) {
        let url;
        try { url = new URL(a.getAttribute('href'), location.origin); } catch (_) { continue; }
        const path = url.pathname.replace(/\/$/, '');
        if (url.origin !== location.origin || !/^\/library\/showcase\/\d+$/.test(path) || seen.has(path)) continue;
        seen.add(path);
        queue.push(path);
    }
}
scan(document);
const controller = new AbortController();
const timeout = setTimeout(() => controller.abort(), 9500);
const config = {signal:controller.signal, credentials:'same-origin', cache:'no-store', redirect:'error'};
if (found.size < wanted.size) {
    try {
        const response = await fetch('/login_new/user_info', config);
        if (!response.ok) reason = 'http' + response.status;
        else {
            const user = await response.json();
            const showcase = user.showcase_content || user.data?.showcase_content;
            const items = showcase?.content?.user_collection;
            if (String(user.user_found ?? user.data?.user_found) === 'false') reason = 'login';
            else if (String(user.user_found ?? user.data?.user_found) === 'true' && String(showcase?.status_code_ok) !== 'false' && Array.isArray(items)) {
                for (const item of items) {
                    const id = String(item?.prod_id_key_name).toLowerCase();
                    if (wanted.has(id)) found.add(id);
                }
                reason = 'read';
            }
        }
    } catch (_) { reason = 'response'; }
}
for (let i = 0; queue.length && i < 10 && found.size < wanted.size; i++) {
    try {
        const response = await fetch(queue.shift(), config);
        if (!response.ok) break;
        scan(new DOMParser().parseFromString(await response.text(), 'text/html'));
    } catch (_) { break; }
}
clearTimeout(timeout);
return {products:Array.from(found), pages, state:reason};", token);
            return Parse(result) ?? new IndieGalaLibrary { Status = (string)result["state"] ?? "response" };
        }

        internal static IndieGalaLibrary Parse(JObject result)
        {
            if (!(result?["products"] is JArray ids)) return null;
            var library = new IndieGalaLibrary { Status = (int?)result["pages"] > 0 ? "read" : (string)result["state"] };
            foreach (var value in ids)
            {
                if (value.Type != JTokenType.String || !Guid.TryParse((string)value, out var id) || id == Guid.Empty)
                    continue;
                library.products.Add(id);
            }
            return ids.Count > 0 && library.products.Count == 0 ? null : library;
        }

        internal bool Confirm(Cycle cycle, Mode mode)
        {
            if (cycle.Store != Store.IndieGala || !Guid.TryParse(cycle.Offer.Id, out var id) || !products.Contains(id))
                return false;
            cycle.LastOwnership = Ownership.Owned;
            cycle.CheckedMode = mode;
            return true;
        }
    }
}
