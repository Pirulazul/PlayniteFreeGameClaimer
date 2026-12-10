// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace PlayniteFreeGameClaimer
{
    internal sealed class SteamSession
    {
        private readonly IWebViewFactory factory;
        public SteamSession(IWebViewFactory factory) { this.factory = factory; }

        public async Task<JObject> Check(string account, Offer offer, bool claim, CancellationToken token)
        {
            using (var view = factory.CreateOffscreenView(new WebViewSettings { JavaScriptEnabled = true }))
            {
                view.Navigate(SteamFeed.Origin + "/?l=english");
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed < TimeSpan.FromSeconds(15))
                {
                    await Task.Delay(250, token);
                    if (!view.CanExecuteJavascriptInMainFrame ||
                        !Uri.TryCreate(view.GetCurrentAddress(), UriKind.Absolute, out var address) ||
                        address.GetLeftPart(UriPartial.Authority) != SteamFeed.Origin) continue;
                    var ready = await view.EvaluateScriptAsync("document.readyState === 'complete'");
                    if (ready.Success && true.Equals(ready.Result)) break;
                }
                if (watch.Elapsed >= TimeSpan.FromSeconds(15)) throw new TimeoutException();
                var expected = JsonConvert.SerializeObject(account);
                var app = (offer?.SteamApp ?? 0).ToString(CultureInfo.InvariantCulture);
                var package = (offer?.SteamPackage ?? 0).ToString(CultureInfo.InvariantCulture);
                var acquire = claim ? "true" : "false";
                await view.EvaluateScriptAsync(@"window.__pfgcResult = null;
(async function () {
    const report = (state, account) => { window.__pfgcResult = JSON.stringify({state, account}); };
    try {
        if (location.origin !== 'https://store.steampowered.com') return report('unavailable');
        const res = await fetch('/dynamicstore/userdata/?t=' + Date.now(), {cache: 'no-store'});
        if (res.status === 401) return report('login');
        if (res.status === 403) return report('challenge');
        if (!res.ok) return report('unavailable');
        const data = await res.json();
        const account = typeof g_AccountID === 'undefined' ? '' : String(g_AccountID);
        if (!/^[1-9][0-9]*$/.test(account)) return report('login');
        const expected = " + expected + @";
        if (!expected) return report('ready', account);
        if (expected !== account) return report('different');
        if (!Array.isArray(data.rgOwnedApps) || !Array.isArray(data.rgOwnedPackages))
            return report('unavailable');
        const app = " + app + @", sub = " + package + @";
        if (data.rgOwnedApps.includes(app) || data.rgOwnedPackages.includes(sub)) return report('owned');
        if (!" + acquire + @") return report('ready');

        // Reconfirm the exact package at zero before requesting a license.
        const details = await fetch('/api/appdetails?l=english&appids=' + app, {cache: 'no-store'});
        if (!details.ok) return report('unavailable');
        const catalog = await details.json();
        const groups = catalog[app] && catalog[app].data && catalog[app].data.package_groups;
        if (!Array.isArray(groups) || !groups.some(g => Array.isArray(g.subs) && g.subs.some(p =>
            Number(p.packageid) === sub && p.is_free_license === true &&
            p.price_in_cents_with_discount === 0 && /Limited Free Promotional Package/i.test(p.option_text))))
            return report('unavailable');
        if (typeof g_sessionID !== 'string' || !g_sessionID) return report('login');
        const purchase = await fetch('/freelicense/addfreelicense/' + sub, {
            method: 'POST', body: new URLSearchParams({ajax: 'true', sessionid: g_sessionID})
        });
        if (purchase.status === 401) return report('login');
        if (purchase.status === 403 || purchase.redirected) return report('challenge');
        const verify = await fetch('/dynamicstore/userdata/?t=' + Date.now(), {cache: 'no-store'});
        if (!verify.ok) return report('unavailable');
        const owned = await verify.json();
        if (Array.isArray(owned.rgOwnedPackages) && owned.rgOwnedPackages.includes(sub) ||
            Array.isArray(owned.rgOwnedApps) && owned.rgOwnedApps.includes(app))
            return report('claimed');
        return report('unavailable');
    } catch (e) { report('unavailable'); }
})(); true;");
                watch.Restart();
                while (watch.Elapsed < TimeSpan.FromSeconds(25))
                {
                    await Task.Delay(250, token);
                    var result = await view.EvaluateScriptAsync("window.__pfgcResult");
                    if (result.Success && result.Result is string json) return JObject.Parse(json);
                }
                throw new InvalidDataException("Steam session could not be verified.");
            }
        }
    }
}
