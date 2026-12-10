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
