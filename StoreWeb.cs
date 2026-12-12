// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace PlayniteFreeGameClaimer
{
    internal sealed class StoreWeb
    {
        private readonly IWebViewFactory factory;
        public StoreWeb(IWebViewFactory factory) { this.factory = factory; }

        public static string Home(Store store)
        {
            switch (store)
            {
                case Store.Epic: return "https://store.epicgames.com/";
                case Store.Gog: return "https://www.gog.com/";
                case Store.Prime: return PrimeFeed.Home;
                case Store.IndieGala: return "https://freebies.indiegala.com/";
                default: throw new ArgumentOutOfRangeException(nameof(store));
            }
        }

        // Only inspect sign-in indicators. Opening settings must never initiate a claim.
        public async Task<string> Session(Store store, CancellationToken token)
        {
            var home = new Uri(Home(store));
            string probe;
            switch (store)
            {
                case Store.Gog:
                    probe = @"
const response = await fetch('/user/data/games', {cache:'no-store', headers:{Accept:'application/json'}});
if (response.status === 401) return {state:'login'};
if (response.ok && !response.redirected && Array.isArray((await response.json()).owned)) return {state:'ready'};
return {};";
                    break;
                case Store.Epic:
                    probe = @"
const login = document.querySelector('egs-navigation')?.getAttribute('isloggedin');
if (login === 'true' || login === 'false') return {state:login === 'true' ? 'ready' : 'login'};";
                    break;
                case Store.Prime:
                    probe = @"
if (document.querySelector('[data-a-target=sign-in-button]')) return {state:'login'};
if (document.querySelector('[data-a-target=user-dropdown-first-name-text]')) return {state:'ready'};";
                    break;
                case Store.IndieGala:
                    // The Freebies page declares a global const, not a window property.
                    probe = @"
if (typeof userIsLogged === 'boolean') return {state:userIsLogged ? 'ready' : 'login'};
const account = document.querySelector('.header-top-user');
if (account?.querySelector('.header-top-notlogged')) return {state:'login'};
if (account?.querySelector('a[href*=""logout""], .header-top-logged')) return {state:'ready'};";
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(store));
            }
            var result = await Read(home.AbsoluteUri,
                u => store == Store.Prime ? PrimeFeed.IsLuna(u.Host) : u.Host == home.Host,
                "for (let i = 0; i < 20; i++) {" + probe + @"
await new Promise(resolve => setTimeout(resolve, 250));
} return {};", token);
            return (string)result["state"];
        }

        public async Task<JObject> Read(string url, Func<Uri, bool> allowed, string script, CancellationToken token)
        {
            using (var view = factory.CreateOffscreenView(new WebViewSettings { JavaScriptEnabled = true }))
            {
                view.Navigate(url);
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed < TimeSpan.FromSeconds(15))
                {
                    await Task.Delay(250, token);
                    if (!view.CanExecuteJavascriptInMainFrame ||
                        !Uri.TryCreate(view.GetCurrentAddress(), UriKind.Absolute, out var address)) continue;
                    var ready = await view.EvaluateScriptAsync("document.readyState === 'complete'");
                    if (!ready.Success || !true.Equals(ready.Result)) continue;
                    if (address.Scheme != "https" || !allowed(address)) continue;
                    var started = await view.EvaluateScriptAsync("window.__pfgcRead = null; (async () => { try { const data = await (async () => {"
                        + script + @"})(); window.__pfgcRead = JSON.stringify(data); }
catch (_) { window.__pfgcRead = '{""state"":""unavailable""}'; } })(); true;");
                    if (!started.Success) throw new InvalidDataException("The store script could not start.");
                    watch.Restart();
                    while (watch.Elapsed < TimeSpan.FromSeconds(20))
                    {
                        await Task.Delay(250, token);
                        if (!Uri.TryCreate(view.GetCurrentAddress(), UriKind.Absolute, out var current) ||
                            current.Scheme != "https" || !allowed(current)) break;
                        var result = await view.EvaluateScriptAsync("window.__pfgcRead");
                        if (result.Success && result.Result is string json) return JObject.Parse(json);
                    }
                    break;
                }
                throw new TimeoutException("The store session did not respond.");
            }
        }
    }
}
