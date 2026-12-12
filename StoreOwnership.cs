// SPDX-License-Identifier: GPL-3.0-only
// Store page selectors and IndieGala claim endpoint adapted from spin311/epic-free-games-claim on 2026-12-10.
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal sealed class StoreOwnership
    {
        private readonly StoreWeb web;
        public StoreOwnership(StoreWeb web) { this.web = web; }

        public async Task<string> Check(Cycle cycle, bool acquire, CancellationToken token)
        {
            var offer = cycle.Offer;
            switch (cycle.Store)
            {
                case Store.Epic:
                    return await Epic(offer.Url, null, token);
                case Store.Gog:
                    if (offer.GogProduct <= 0) return null;
                    return await Gog(offer.GogProduct, acquire, token);
                case Store.IndieGala:
                    return await IndieGala(offer, acquire, token);
                default:
                    return null;
            }
        }

        public async Task<string> Epic(string url, string expectedTitle, CancellationToken token)
        {
            var link = PrimeTarget.ProductLink(url);
            if (link?.Destination != Destination.Epic) return null;
            var epic = new Uri(link.Url);
            var route = epic.AbsolutePath.TrimEnd('/');
            var state = await web.Read(link.Url + "?lang=en-US",
                u => u.Host == epic.Host && u.AbsolutePath.TrimEnd('/').EndsWith(route, StringComparison.Ordinal), @"
for (let i = 0; i < 16; i++) {
    const login = document.querySelector('egs-navigation')?.getAttribute('isloggedin');
    if (login === 'false') return {state:'login'};
    const headings = Array.from(document.querySelectorAll('h1'), h => h.textContent);
    for (const button of document.querySelectorAll('button[class*=""_sidebarBuyButton_""], [data-testid=""purchase-cta-button""]')) {
        const labels = [button.textContent, button.getAttribute('aria-label')].map(text =>
            (text || '').replace(/\s+/g, ' ').trim().toLowerCase());
        if (login === 'true' && button.getClientRects().length &&
            labels.some(label => /^(in (your )?library|en (tu|la) biblioteca|ya en (tu|la) biblioteca)$/.test(label)))
            return {state:'owned', headings};
    }
    await new Promise(resolve => setTimeout(resolve, 250));
}
return {};", token);
            if ((string)state["state"] == "owned" && expectedTitle != null &&
                !PrimeTarget.MatchesTitle(expectedTitle, state["headings"] as JArray)) return null;
            return (string)state["state"];
        }

        public async Task<string> Microsoft(string url, string title, CancellationToken token)
        {
            var link = PrimeTarget.ProductLink(url);
            if (link?.Destination != Destination.Microsoft) return null;
            var product = new Uri(link.Url);
            var productId = product.Segments.Last().Trim('/');
            var state = await web.Read(product.AbsoluteUri, u => PrimeTarget.ProductLink(u.AbsoluteUri)?.Destination == Destination.Microsoft &&
                string.Equals(u.Segments.Last().Trim('/'), productId, StringComparison.OrdinalIgnoreCase), @"
for (let i = 0; i < 16; i++) {
    const main = document.querySelector('main');
    if (main && main.querySelector('h1')) {
        const ctas = main.querySelectorAll('button, [role=button], [role=status]');
        if (Array.from(ctas).some(el => el.getClientRects().length &&
            /^(you own this|you own this game|ya tienes este juego|ya es tuyo)$/i.test((el.getAttribute('aria-label') || el.textContent).trim())))
            return {state:'owned', headings:Array.from(main.querySelectorAll('h1'), h => h.textContent)};
    }
    await new Promise(resolve => setTimeout(resolve, 250));
}
return {};", token);
            return PrimeTarget.MatchesTitle(title, state["headings"] as JArray) ? (string)state["state"] : null;
        }

        public async Task<string> Gog(long product, bool acquire, CancellationToken token)
        {
            var gog = await web.Read("https://www.gog.com/en/", u => u.Host == "www.gog.com", @"
const options = {cache:'no-store', headers:{Accept:'application/json'}};
const id = " + product.ToString(CultureInfo.InvariantCulture) + @";
const first = await fetch('/user/data/games', options);
if (first.status === 401) return {state:'login'};
if (!first.ok || first.redirected) return {};
const library = await first.json();
if (!Array.isArray(library.owned)) return {};
if (library.owned.includes(id)) return {state:'owned'};
if (!" + (acquire ? "true" : "false") + @") return {state:'available'};
const raw = document.querySelector('script#gogcom-store-state[type=""application/json""]');
if (!raw) return {};
const entries = Object.entries(JSON.parse(raw.textContent));
const page = entries.find(([url, data]) => /\/v1\/pages\/[^/]+$/.test(url.split('?')[0]) &&
    Array.isArray(data?.body?.sections));
const giveaways = page ? page[1].body.sections.filter(section => section.sectionType === 'GIVEAWAY_SECTION') : [];
if (giveaways.length !== 1) return {};
const detail = entries.find(([url]) => url.split('?')[0].endsWith('/sections/' + giveaways[0].sectionId));
const current = detail?.[1]?.body?.properties;
const expires = Date.parse(current?.endDate);
if (Number(current?.product?.id) !== id || !Number.isFinite(expires) || expires <= Date.now()) return {};
const status = await fetch('/giveaway/status', options);
if (status.status === 401) return {state:'login'};
if (!status.ok || status.redirected) return {};
const campaign = await status.json();
if (campaign.isClaimed === true) return {state:'owned'};
if (campaign.isClaimed !== false) return {};
const claim = await fetch('/giveaway/claim', options);
if (claim.status === 401) return {state:'login'};
if (claim.status === 403 || claim.redirected) return {state:'challenge'};
if (!claim.ok) return {};
const last = await fetch('/user/data/games', options);
if (!last.ok || last.redirected) return {};
const verify = await last.json();
return Array.isArray(verify.owned) && verify.owned.includes(id) ? {state:'claimed'} : {};", token);
            return (string)gog["state"];
        }

        private async Task<string> IndieGala(Offer offer, bool acquire, CancellationToken token)
        {
            if (!Guid.TryParse(offer.Id, out var product) || !Uri.TryCreate(offer.Url, UriKind.Absolute, out var url) ||
                url.Host != "freebies.indiegala.com" || url.Scheme != "https") return null;
            var slug = url.AbsolutePath.Trim('/');
            if (slug.Length == 0 || slug.Contains("/")) return null;
            var endpoint = "/developers/ajax/add-to-library/" + product.ToString("D") + "/" + slug + "/freebies";
            var state = await web.Read(url.AbsoluteUri, u => u.Host == url.Host && u.AbsolutePath.Trim('/') == slug, @"
const account = document.querySelector('.header-top-user');
const signedIn = typeof userIsLogged === 'boolean' ? userIsLogged : null;
if (signedIn === false || account?.querySelector('.header-top-notlogged')) return {state:'login'};
if (!account && signedIn !== true) return {};
const block = document.querySelector('.developer-product-download');
const text = (block?.innerText || block?.textContent || '').replace(/\s+/g,' ').trim();
const inLibrary = /\b(?:already (?:in|added to|present in)|(?:has been |successfully )?added to|in your|go to your|view in your) (?:your |the )?library\b/i.test(text);
const download = block?.querySelector('.developer-product-download-info-box a[href*=""/download/""], a[download]');
if (signedIn === true && (inLibrary || download || block?.querySelector('button.developer-product-download-button-success')))
    return {state:'owned'};
const inferred = Array.from(document.querySelectorAll('button, a')).some(button =>
    button.getClientRects().length && /^(already in (your )?library|in your library)$/i.test(button.textContent.trim()));
if (inferred) return {state:'owned'};
if (!" + (acquire ? "true" : "false") + @") return {};
const csrf = document.querySelector('input[name=csrfmiddlewaretoken]');
const image = document.querySelector('meta[property=""og:image""]');
if (!csrf || !csrf.value || !image || !image.content.toLowerCase().includes(" + JsonConvert.SerializeObject("/products/" + product.ToString("D") + "/") + @"))
    return {};
const answer = await fetch(" + JsonConvert.SerializeObject(endpoint) + @", {method:'POST',
    headers:{'Content-Type':'application/json','X-CSRFToken':csrf.value,'X-Requested-With':'XMLHttpRequest'}});
if (answer.status === 401) return {state:'login'};
if (answer.status === 403 || answer.redirected) return {state:'challenge'};
if (!answer.ok) return {};
const result = await answer.json();
switch (result.status) {
    case 'ok': return {state:'claimed'};
    case 'added': return {state:'owned'};
    case 'login': return {state:'login'};
    default: return {};
}", token);
            return (string)state["state"];
        }
    }
}
