// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Newtonsoft.Json.Linq;
using static PlayniteFreeGameClaimer.Labels;

namespace PlayniteFreeGameClaimer
{
    public sealed class Claimer : GenericPlugin
    {
        public override Guid Id { get; } = new Guid("7ce56a72-c9d6-4d33-8c76-3d3f751e739e");
        private readonly IStoreFeed[] feeds = { new EpicFeed(), new SteamFeed(), new GogFeed(), new IndieGalaFeed() };
        private readonly HttpClient http = new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 8 * 1024 * 1024 };

        private readonly Settings settings;
        private readonly string path;
        private readonly DispatcherTimer timer;
        private readonly DispatcherTimer historyTimer;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly Dictionary<Store, string> feedStatus = new Dictionary<Store, string>();
        private Ledger ledger;
        private OffersView view;
        private bool busy;
        private bool checking;
        private bool started;
        private readonly Dictionary<Store, string> startupIssues = new Dictionary<Store, string>();
        private bool checkingStartup;
        private bool checkingUpdates;
        private bool installingUpdate;
        private JObject pendingRelease;
        private bool InstallOnClick => settings.Current.CheckUpdates && settings.Current.InstallOnClick;
        private string UpdateId => Id + ":update";
        private string message;

        private sealed class StoreResult
        {
            public Store Store { get; set; }
            public Snapshot Snapshot { get; set; }
            public string Problem { get; set; }
        }

        public Claimer(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = true };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PlayniteFreeGameClaimer/" + UpdateCheck.Display(UpdateCheck.Installed));
            Preferences saved = null;
            try { saved = LoadPluginSettings<Preferences>(); }
            catch (Exception) { message = T("Se usó la configuración predeterminada.", "Default settings were loaded."); }
            settings = new Settings(this, saved);
            path = Path.Combine(GetPluginUserDataPath(), "promotions.json");
            LoadHistory();
            timer = new DispatcherTimer(DispatcherPriority.Background, api.MainView.UIDispatcher);
            timer.Tick += async (_, __) => await Run();
            historyTimer = new DispatcherTimer(DispatcherPriority.Background, api.MainView.UIDispatcher)
            {
                Interval = TimeSpan.FromMinutes(1)
            };
            historyTimer.Tick += (_, __) =>
            {
                if (!busy && CleanHistory()) Render();
            };
        }

        public override ISettings GetSettings(bool firstRunSettings) => settings;
        public override UserControl GetSettingsView(bool firstRunSettings) => settings.View();
        internal void Persist(Preferences preferences) => SavePluginSettings(preferences);
        internal void SettingsChanged()
        {
            Schedule();
            Render();
            if (pendingRelease != null && PlayniteApi.Notifications.Messages.Any(n => n.Id == UpdateId))
            {
                PlayniteApi.Notifications.Remove(UpdateId);
                if (settings.Current.CheckUpdates) ShowUpdate(pendingRelease);
            }
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            var icon = new TextBlock { Text = "🎁", FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center };
            icon.SetResourceReference(FrameworkElement.StyleProperty, "BaseTextBlockStyle");
            yield return new SidebarItem
            {
                Title = "Playnite Free Game Claimer",
                Type = SiderbarItemType.View,
                Icon = icon,
                Opened = OpenPanel
            };
        }

        internal Window CreateDialog(string title, Panel content)
        {
            var dialog = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
            dialog.Title = title;
            dialog.Content = content;
            dialog.SizeToContent = SizeToContent.WidthAndHeight;
            dialog.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            return dialog;
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem
            {
                MenuSection = "Playnite Free Game Claimer",
                Description = T("Comprobar", "Check"),
                Action = async _ => await Run()
            };
            yield return new MainMenuItem
            {
                MenuSection = "Playnite Free Game Claimer",
                Description = T("Comprobar todos", "Check all"),
                Action = async _ => await Run(checkAll: true)
            };
        }

        private Control OpenPanel()
        {
            if (view == null) view = new OffersView(this);
            if (!busy) CleanHistory();
            Render();
            return view;
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            PlayniteApi.MainView.UIDispatcher.InvokeAsync(async () =>
            {
                if (stop.IsCancellationRequested || started) return;
                started = true;
                if (CleanHistory()) Render();
                historyTimer.Start();
                Schedule();
                _ = CheckForUpdates(manual: false);
                if (settings.Current.Startup) await Run(startup: true);
            });
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            timer.Stop();
            historyTimer.Stop();
            stop.Cancel();
            http.Dispose();
        }

        internal async Task<string> CheckForUpdates(bool manual)
        {
            if (stop.IsCancellationRequested || (!manual && !settings.Current.CheckUpdates)) return "";
            if (checkingUpdates) return T("Ya hay una búsqueda en curso.", "Already checking for updates.");
            checkingUpdates = true;
            try
            {
                var release = await UpdateCheck.Find(http, stop.Token);
                if (stop.IsCancellationRequested || (!manual && !settings.Current.CheckUpdates)) return "";
                var newer = UpdateCheck.NewerRelease(release, UpdateCheck.Installed);
                if (newer == null) return T("No hay actualizaciones disponibles.", "No updates available.");
                ShowUpdate(release);
                return T("Nueva versión disponible ", "New version available ") + UpdateCheck.Display(newer);
            }
            catch (Exception)
            {
                return T("No se pudo consultar GitHub. Inténtalo más tarde.", "Could not check GitHub. Try again later.");
            }
            finally { checkingUpdates = false; }
        }

        private void ShowUpdate(JObject release)
        {
            var version = UpdateCheck.Display(UpdateCheck.NewerRelease(release, UpdateCheck.Installed));
            var install = InstallOnClick;
            var text = "Playnite Free Game Claimer " + version + (install
                ? T(" disponible. Pulsa para descargar e instalar.", " is available. Click to download and install.")
                : T(" disponible. Pulsa para ver las versiones en GitHub.", " is available. Click to view releases on GitHub."));
            var existing = PlayniteApi.Notifications.Messages.FirstOrDefault(n => n.Id == UpdateId);
            if (existing?.Text == text) return;
            if (existing != null) PlayniteApi.Notifications.Remove(UpdateId);
            pendingRelease = release;
            PlayniteApi.Notifications.Add(new NotificationMessage(UpdateId, text, NotificationType.Info, async () =>
            {
                if (install && InstallOnClick) await InstallUpdate(release);
                else OpenReleases();
            }));
        }

        private async Task InstallUpdate(JObject release)
        {
            if (installingUpdate || stop.IsCancellationRequested) return;
            installingUpdate = true;
            try
            {
                var directory = Path.Combine(Path.GetTempPath(), "PlayniteFreeGameClaimer-" + Guid.NewGuid().ToString("N"));
                var package = await UpdateCheck.Download(http, release, UpdateCheck.Installed, Id, directory, stop.Token);
                if (stop.IsCancellationRequested || !InstallOnClick) return;
                // Hand off to Playnite's normal extension installer. It reads the file asynchronously.
                Process.Start(UpdateCheck.Installer(PlayniteApi.Paths.ApplicationPath, package))?.Dispose();
            }
            catch (Exception) when (!stop.IsCancellationRequested)
            {
                PlayniteApi.Notifications.Add(new NotificationMessage(Id + ":update-error",
                    T("No se pudo descargar, verificar o instalar la actualización de Playnite Free Game Claimer. Pulsa para abrir GitHub.",
                      "Could not download, verify or install the Playnite Free Game Claimer update. Click to open GitHub."),
                    NotificationType.Error, OpenReleases));
            }
            catch (Exception) when (stop.IsCancellationRequested) { }
            finally { installingUpdate = false; }
        }

        private void OpenReleases()
        {
            try { Process.Start(new ProcessStartInfo(UpdateCheck.Releases) { UseShellExecute = true }); }
            catch (Exception)
            {
                PlayniteApi.Dialogs.ShowMessage(T("No se pudo abrir el navegador.", "Could not open the browser.") +
                    Environment.NewLine + UpdateCheck.Releases);
            }
        }

        private void Schedule()
        {
            timer.Stop();
            if (!started || stop.IsCancellationRequested || !settings.Current.Periodic) return;
            timer.Interval = TimeSpan.FromHours(settings.Current.Hours);
            timer.Start();
        }

        private void LoadHistory()
        {
            try { ledger = Ledger.Load(path); }
            catch (Exception)
            {
                ledger = null;
                message = T("No se pudo leer el historial; se pausaron las consultas.", "History could not be read; checks are paused.");
            }
        }

        private bool SaveHistory()
        {
            try { ledger.Save(path); return true; }
            catch (Exception)
            {
                LoadHistory();
                message = T("No se pudo guardar el historial.", "History could not be saved.");
                return false;
            }
        }

        private bool CleanHistory()
        {
            if (ledger?.PruneHistory(DateTimeOffset.UtcNow) != true) return false;
            SaveHistory();
            return true;
        }

        private async Task<IndieGalaLibrary> ReadIndieLibrary(List<Cycle> current)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(27));
                try { return await IndieGalaLibrary.Read(new StoreWeb(PlayniteApi.WebViews), current, deadline.Token); }
                catch (Exception error) when (!stop.IsCancellationRequested)
                {
                    feedStatus[Store.IndieGala] += error is TimeoutException || deadline.IsCancellationRequested
                        ? T(" · biblioteca web sin respuesta", " · web library timed out")
                        : T(" · error de lectura de Showcase", " · Showcase read error");
                    return null;
                }
            }
        }

        internal async Task Run(bool checkAll = false, bool startup = false)
        {
            if (busy || stop.IsCancellationRequested) return;
            if (ledger == null) LoadHistory();
            if (ledger == null) { Render(); return; }
            busy = true;
            checking = true;
            checkingStartup = startup;
            message = null;
            Render();
            try
            {
                var country = settings.Current.Country;
                var reads = feeds.Where(f => settings.Current.Stores[f.Store].Mode != Mode.Disabled)
                    .Select(f => ReadStore(f, country, startup)).ToList();
                if (settings.Current.Stores[Store.Prime].Mode != Mode.Disabled)
                    reads.Add(ReadPrimeResult());
                var results = await Task.WhenAll(reads);
                if (startup)
                    foreach (var result in results.Where(r => !string.IsNullOrEmpty(r.Problem)))
                        startupIssues[result.Store] = result.Problem;
                foreach (var result in results)
                {
                    if (stop.IsCancellationRequested) return;
                    var options = settings.Current.Stores[result.Store];
                    if (options.Mode == Mode.Disabled || country != settings.Current.Country) continue;
                    if (result.Snapshot == null)
                    {
                        feedStatus[result.Store] = result.Problem ?? T("Falló la consulta", "Check failed");
                        if (result.Store == Store.Prime) await FillPrimeDestinations(DateTimeOffset.UtcNow);
                        feedStatus[result.Store] += " · " + DateTime.Now.ToString("g");
                        continue;
                    }

                    var now = DateTimeOffset.UtcNow;
                    var snapshot = result.Snapshot;
                    var market = result.Store == Store.Epic || result.Store == Store.Steam ? country : null;
                    ledger.Observe(result.Store, snapshot.Offers, now, snapshot.Complete, market);
                    if (result.Store == Store.Prime) await FillPrimeDestinations(now);
                    if (!SaveHistory()) return;
                    feedStatus[result.Store] = (snapshot.Complete || result.Store == Store.Prime ? T("Comprobada", "Checked") :
                        T("Consulta parcial", "Partial check")) + " · " + now.ToLocalTime().ToString("g");
                    if (result.Problem != null) feedStatus[result.Store] += " · " + result.Problem;

                    var current = ledger.Cycles.Where(c => c.Store == result.Store && Ledger.Active(c, now) &&
                        snapshot.Offers.Contains(c.Offer) && options.Includes(c.Offer.Category)).ToList();
                    var toCheck = current.Where(c => c.NeedsCheck(options.Mode, checkAll)).ToList();
                    if (result.Store == Store.IndieGala && current.Count > 0)
                    {
                        var library = await ReadIndieLibrary(current);
                        if (stop.IsCancellationRequested) return;
                        if (library != null)
                        {
                            // Include earlier unresolved attempts, even on a partial check.
                            foreach (var cycle in current)
                            {
                                if (library.Confirm(cycle, options.Mode)) toCheck.Remove(cycle);
                            }
                            var reason = library.Status;
                            feedStatus[result.Store] += library.Count > 0 || reason == "read"
                                ? T(" · coincidencias en Showcase: ", " · Showcase matches: ") + library.Count + "/" + current.Count
                                : reason == "login" ? T(" · inicia sesión en www.indiegala.com", " · sign in at www.indiegala.com")
                                : reason == "http403" ? T(" · acceso a biblioteca denegado (403)", " · library access denied (403)")
                                : T(" · formato de biblioteca sin reconocer", " · unrecognized library response");
                        }
                        // Pending attempts only inspect the product page, never submit another claim.
                        foreach (var cycle in current.Where(c => c.RequestedIndieClaim && !c.OtherStoreClaimed &&
                            !c.ConfirmedManually && !IsOwned(c) && !toCheck.Contains(c))) toCheck.Add(cycle);
                    }
                    if (result.Store == Store.Steam)
                        await ProcessSteam(toCheck, options);
                    else if (result.Store == Store.Prime)
                        await ProcessPrime(toCheck, options);
                    else
                        await ProcessWebStore(toCheck, options);
                    if (stop.IsCancellationRequested) return;
                    if (result.Store == Store.IndieGala && current.Count > 0)
                        feedStatus[result.Store] += T(" · en propiedad: ", " · owned: ") +
                            current.Count(c => IsOwned(c) || c.OtherStoreClaimed) + "/" + current.Count;

                    var notifications = ledger.MarkNotifications(result.Store, now, c => current.Contains(c) &&
                        !IsOwned(c) && !(c.Store == Store.Prime && c.Offer.DeliveryClaimed &&
                            c.Offer.Destination == Destination.AmazonGames));
                    if (!SaveHistory()) return;
                    foreach (var cycle in notifications)
                        PlayniteApi.Notifications.Add(new NotificationMessage(Id + ":" + cycle.Id,
                            $"It's FREE! - {cycle.Offer.Title} ({Shop(cycle.Store)})", NotificationType.Info, () => OpenOffer(cycle)));
                    if (result.Store == Store.Steam && settings.Current.SyncSteam) SyncSteam();
                    if (result.Store != Store.Steam && settings.Current.SyncOtherStores) SyncOther(result.Store);
                    Render();
                }
                message = reads.Count == 0 ? T("Activa una tienda en Ajustes.", "Enable a store in Settings.") : "";
            }
            catch (Exception) when (!stop.IsCancellationRequested)
            {
                message = T("La comprobación se interrumpió.", "The check was interrupted.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally
            {
                checking = false;
                busy = false;
                checkingStartup = false;
                if (!stop.IsCancellationRequested) CleanHistory();
                Render();
                if (startup) NotifyStartupIssues();
            }
        }

        private async Task<StoreResult> ReadStore(IStoreFeed feed, string country, bool startup)
        {
            var result = new StoreResult { Store = feed.Store };
            var session = startup ? SessionProblem(feed.Store, stop.Token) : Task.FromResult<string>(null);
            try
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(45));
                    result.Snapshot = await feed.Read(http, country, deadline.Token);
                }
            }
            catch (Exception error)
            {
                result.Problem = CatalogProblem(error);
            }
            var issue = await session;
            if (issue != null) result.Problem = result.Problem == null ? issue : issue + " · " + result.Problem;
            return result;
        }

        private static string CatalogProblem(Exception error) =>
            error is TimeoutException || error is OperationCanceledException
                ? T("El catálogo no responde", "Catalog timed out")
                : T("No se pudo consultar el catálogo", "Could not read the catalog");

        private void NotifyStartupIssues()
        {
            var lines = startupIssues.Where(p => settings.Current.Stores[p.Key].Mode != Mode.Disabled)
                .OrderBy(p => p.Key).Select(p => Shop(p.Key) + " · " + p.Value).ToArray();
            startupIssues.Clear();
            if (lines.Length == 0 || stop.IsCancellationRequested) return;
            var text = T("⚠ Playnite Free Game Claimer · Revisa las tiendas en Ajustes",
                "⚠ Playnite Free Game Claimer · Review stores in Settings");
            PlayniteApi.Notifications.Add(new NotificationMessage(Id + ":startup-stores",
                text + Environment.NewLine + string.Join(Environment.NewLine, lines), NotificationType.Error, OpenSettings));
        }

        private void WarnSession(Store store, string reason)
        {
            if (checkingStartup)
            {
                if (!startupIssues.ContainsKey(store)) startupIssues[store] = reason;
                return;
            }
            PlayniteApi.Notifications.Add(new NotificationMessage(Id + ":session:" + store,
                Shop(store) + " · " + reason, NotificationType.Info, OpenSettings));
        }

        private async Task ProcessSteam(IEnumerable<Cycle> cycles, StoreOptions options)
        {
            var account = ledger.SteamAccount;
            if (account == null || ledger.SteamPaused) return;
            var session = new SteamSession(PlayniteApi.WebViews);
            foreach (var cycle in cycles)
            {
                if (stop.IsCancellationRequested || settings.Current.Stores[Store.Steam].Mode != options.Mode) break;
                try
                {
                    cycle.LastOwnership = Ownership.Unknown;
                    var acquire = options.Mode == Mode.Automatic && !cycle.RequestedSteamClaim && !cycle.ConfirmedManually;
                    if (acquire)
                    {
                        // An ambiguous result must not lead to another license request on restart.
                        cycle.RequestedSteamClaim = true;
                        if (!SaveHistory()) throw new IOException();
                    }

                    var result = await session.Check(account, cycle.Offer, acquire, stop.Token);
                    if (stop.IsCancellationRequested) return;
                    switch ((string)result["state"])
                    {
                        case "claimed":
                            cycle.ClaimedAutomatically = true;
                            cycle.OwnedBy = account;
                            break;
                        case "owned":
                            cycle.OwnedBy = account;
                            cycle.LastOwnership = Ownership.Owned;
                            break;
                        case "ready":
                            cycle.LastOwnership = Ownership.Available;
                            break;
                        case "login":
                        case "different":
                            cycle.RequestedSteamClaim = false;
                            goto case "challenge";
                        case "challenge":
                            ledger.SteamPaused = true;
                            InvalidateChecks(Store.Steam);
                            if (!SaveHistory()) throw new IOException();
                            WarnSession(Store.Steam, T("Revisa la sesión y vuelve a vincular la cuenta.",
                                "Check the session and link the account again."));
                            return;
                        case "unavailable":
                            feedStatus[Store.Steam] += T(" · sesión o reclamación sin verificar", " · session or claim unverified");
                            return;
                        default:
                            break;
                    }
                    cycle.CheckedMode = options.Mode;
                    if (!SaveHistory()) throw new IOException();
                }
                catch (Exception) when (!stop.IsCancellationRequested && ledger != null)
                {
                    feedStatus[Store.Steam] += T(" · sesión o reclamación sin verificar", " · session or claim unverified");
                    break;
                }
            }
        }

        private async Task<StoreResult> ReadPrimeResult()
        {
            var result = new StoreResult { Store = Store.Prime };
            try
            {
                var response = await new PrimeFeed().Lookup(new StoreWeb(PlayniteApi.WebViews), stop.Token);
                if (stop.IsCancellationRequested) return result;
                if ((string)response["state"] == "login" || (bool?)response.SelectToken("data.currentUser.isSignedIn") == false)
                {
                    result.Problem = T("Inicia sesión en Amazon Luna", "Sign in to Amazon Luna");
                    if (!ledger.PrimeNeedsLogin)
                    {
                        ledger.PrimeNeedsLogin = true;
                        InvalidateChecks(Store.Prime);
                        if (SaveHistory() && !checkingStartup) WarnSession(Store.Prime, result.Problem);
                    }
                    return result;
                }
                result.Snapshot = PrimeFeed.Parse(response, DateTimeOffset.UtcNow);
                ledger.PrimeNeedsLogin = false;
            }
            catch (Exception error)
            {
                result.Problem = CatalogProblem(error);
            }
            return result;
        }

        private async Task FillPrimeDestinations(DateTimeOffset now)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    if (await PrimeAnnouncements.FillMissing(http, ledger.Cycles, now, deadline.Token)) SaveHistory();
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
            }
        }

        private async Task ProcessPrime(IEnumerable<Cycle> cycles, StoreOptions options)
        {
            var prime = new PrimeFeed();
            var web = new StoreWeb(PlayniteApi.WebViews);
            var target = new PrimeTarget(web, http);
            var ownership = new StoreOwnership(web);
            foreach (var cycle in cycles)
            {
                if (stop.IsCancellationRequested) return;
                var offer = cycle.Offer;
                await VerifyPrimeOwnership(cycle, target, ownership);
                if (stop.IsCancellationRequested) return;
                cycle.CheckedMode = options.Mode;
                if (IsOwned(cycle)) continue;
                var usesCode = PrimeFeed.UsesCode(offer.Destination);
                if (cycle.ConfirmedManually || cycle.CodeRedeemed || !string.IsNullOrEmpty(cycle.EncryptedCode)) continue;
                var acquire = offer.DeliveryCanClaim && !offer.DeliveryClaimed && !cycle.RequestedPrimeClaim && options.Mode == Mode.Automatic &&
                    settings.Current.Stores[Store.Prime].Mode == Mode.Automatic &&
                    (usesCode || offer.Destination == Destination.AmazonGames) && offer.Url != PrimeFeed.Home;
                if (!acquire && !(usesCode && offer.DeliveryClaimed)) continue;
                try
                {
                    if (acquire)
                    {
                        cycle.RequestedPrimeClaim = true;
                        if (!SaveHistory()) throw new IOException();
                    }
                    var code = await prime.CaptureCode(web, offer, acquire, stop.Token);
                    if (stop.IsCancellationRequested) return;
                    if (code != null)
                    {
                        cycle.EncryptedCode = Redemption.Protect(code);
                        offer.DeliveryClaimed = true;
                    }
                    if (acquire && offer.Destination == Destination.AmazonGames)
                    {
                        var status = PrimeFeed.Parse(await prime.Lookup(web, stop.Token), DateTimeOffset.UtcNow);
                        var confirmed = status.Offers.Any(o => o.Id == offer.Id && o.DeliveryClaimed);
                        if (confirmed) { offer.DeliveryClaimed = true; cycle.OtherStoreClaimed = true; }
                    }
                    if (!SaveHistory()) throw new IOException();
                }
                catch (Exception) when (!stop.IsCancellationRequested && ledger != null)
                {
                    feedStatus[Store.Prime] += T(" · reclamación sin verificar", " · claim unverified");
                    return;
                }
            }
        }

        private async Task VerifyPrimeOwnership(Cycle cycle, PrimeTarget target, StoreOwnership ownership)
        {
            var offer = cycle.Offer;
            cycle.LastOwnership = Ownership.Unknown;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(20));
                if (offer.Destination == Destination.Epic && string.IsNullOrEmpty(offer.TargetProductUrl))
                {
                    try { offer.TargetProductUrl = await target.FindEpicPage(offer.Title, deadline.Token); }
                    catch (Exception) when (!stop.IsCancellationRequested) { }
                    cycle.EpicSearchAttempted = true;
                }
                try { await target.Resolve(offer, deadline.Token); }
                catch (Exception) when (!stop.IsCancellationRequested) { }
                if (stop.IsCancellationRequested) return;

                try
                {
                    if (offer.Destination == Destination.AmazonGames && offer.DeliveryClaimed)
                        cycle.LastOwnership = Ownership.Owned;
                    else if (offer.Destination == Destination.Gog)
                    {
                        if (offer.GogProduct <= 0)
                            offer.GogProduct = await target.GogId(offer, settings.Current.Country, deadline.Token);
                        if (offer.GogProduct > 0)
                            RecordTargetOwnership(cycle, await ownership.Gog(offer.GogProduct, false, deadline.Token));
                    }
                    else if (offer.Destination == Destination.Epic)
                    {
                        var link = PrimeTarget.ProductLink(offer.TargetProductUrl);
                        if (link?.Destination == Destination.Epic)
                            RecordTargetOwnership(cycle, await ownership.Epic(link.Url, offer.Title, deadline.Token));
                    }
                    else if (offer.Destination == Destination.Microsoft)
                        RecordTargetOwnership(cycle, await ownership.Microsoft(offer.TargetProductUrl, offer.Title, deadline.Token));
                }
                catch (Exception) when (!stop.IsCancellationRequested) { }
            }
        }

        private void RecordTargetOwnership(Cycle cycle, string state)
        {
            if (state == "owned") cycle.LastOwnership = Ownership.Owned;
            else if (state == "available") cycle.LastOwnership = Ownership.Available;
        }

        internal async Task LinkPrimeTarget(Cycle cycle, string url)
        {
            if (busy || ledger == null || cycle.Store != Store.Prime) return;
            var product = PrimeTarget.ProductLink(url);
            if (product == null || (cycle.Offer.Destination != Destination.Unknown && cycle.Offer.Destination != product.Destination))
            {
                message = T("Introduce la ficha oficial del juego en su tienda de destino.",
                    "Enter the game's official product page on its destination store.");
                Render();
                return;
            }
            busy = true;
            Render();
            try
            {
                cycle.InvalidateCheck();
                cycle.Offer.Destination = product.Destination;
                cycle.Offer.TargetProductUrl = product.Url;
                cycle.Offer.GogProduct = 0;
                var web = new StoreWeb(PlayniteApi.WebViews);
                await VerifyPrimeOwnership(cycle, new PrimeTarget(web, http), new StoreOwnership(web));
                if (cycle.LastOwnership != Ownership.Unknown) cycle.CheckedMode = settings.Current.Stores[Store.Prime].Mode;
                if (!stop.IsCancellationRequested && SaveHistory())
                    message = IsOwned(cycle) ? T("Propiedad confirmada en destino.", "Ownership confirmed at destination.") :
                        T("Ficha guardada. Consulta el estado en la lista.", "Product page saved. See its status in the list.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { busy = false; Render(); }
        }

        private async Task ProcessWebStore(IEnumerable<Cycle> cycles, StoreOptions options)
        {
            var session = new StoreOwnership(new StoreWeb(PlayniteApi.WebViews));
            foreach (var cycle in cycles)
            {
                if (stop.IsCancellationRequested || ledger.PausedWebStores.Contains(cycle.Store)) return;
                var claimSupported = cycle.Store == Store.IndieGala && !cycle.RequestedIndieClaim ||
                    cycle.Store == Store.Gog && cycle.Offer.GogProduct > 0 && !cycle.RequestedGogClaim;
                var acquire = claimSupported && options.Mode == Mode.Automatic &&
                    settings.Current.Stores[cycle.Store].Mode == Mode.Automatic &&
                    !cycle.ConfirmedManually && !cycle.OtherStoreClaimed;
                try
                {
                    cycle.LastOwnership = Ownership.Unknown;
                    if (acquire)
                    {
                        if (cycle.Store == Store.Gog) cycle.RequestedGogClaim = true;
                        else cycle.RequestedIndieClaim = true;
                        if (!SaveHistory()) throw new IOException();
                    }
                    switch (await session.Check(cycle, acquire, stop.Token))
                    {
                        case "owned": cycle.LastOwnership = Ownership.Owned; break;
                        case "available": cycle.LastOwnership = Ownership.Available; break;
                        case "claimed": cycle.OtherStoreClaimed = true; break;
                        case "login":
                        case "challenge":
                            if (acquire)
                            {
                                cycle.RequestedGogClaim = false;
                                cycle.RequestedIndieClaim = false;
                            }
                            ledger.PausedWebStores.Add(cycle.Store);
                            InvalidateChecks(cycle.Store);
                            if (!SaveHistory()) throw new IOException();
                            WarnSession(cycle.Store, T("Revisa la sesión en Ajustes.", "Check the session in Settings."));
                            return;
                    }
                    cycle.CheckedMode = options.Mode;
                }
                catch (Exception) when (!stop.IsCancellationRequested && ledger != null)
                {
                    feedStatus[cycle.Store] += T(" · propiedad sin verificar", " · ownership unverified");
                    return;
                }
            }
        }

        internal bool IsOwned(Cycle cycle) => cycle.LastOwnership == Ownership.Owned && !cycle.ClaimedAutomatically &&
            !cycle.OtherStoreClaimed;
        internal bool IsAvailable(Cycle cycle) => cycle.LastOwnership == Ownership.Available;

        private void InvalidateChecks(Store store)
        {
            foreach (var cycle in ledger.Cycles.Where(c => c.Store == store ||
                (c.Store == Store.Prime && (store == Store.Gog && c.Offer.Destination == Destination.Gog ||
                    store == Store.Epic && c.Offer.Destination == Destination.Epic))))
                cycle.InvalidateCheck();
        }

        internal async Task<string> AccountStatus(Store store, CancellationToken token) =>
            await SessionProblem(store, token) ?? T("Cuenta vinculada", "Account linked");

        private async Task<string> SessionProblem(Store store, CancellationToken token)
        {
            var unknown = T("Sesión sin verificar", "Session unverified");
            if (store == Store.Steam && ledger == null) return unknown;
            if (store == Store.Steam && string.IsNullOrEmpty(ledger.SteamAccount))
                return T("Sin vincular. Vincula tu sesión de Steam", "Not linked. Link your Steam session");
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, token))
            {
                lifetime.CancelAfter(TimeSpan.FromSeconds(20));
                try
                {
                    string state;
                    if (store == Store.Steam)
                    {
                        var result = await new SteamSession(PlayniteApi.WebViews).Check(null, null, false, lifetime.Token);
                        state = (string)result["state"];
                        if (state == "ready" && (string)result["account"] != ledger.SteamAccount)
                            return T("Otra cuenta activa. Vuelve a vincular Steam", "Different account. Relink Steam");
                    }
                    else state = await new StoreWeb(PlayniteApi.WebViews).Session(store, lifetime.Token);
                    if (state == "login") return T("Inicia sesión", "Sign in");
                    if (state == "challenge") return T("Verifica tu cuenta en la tienda", "Verify your account in the store");
                    if (state != "ready") return unknown;
                    if (store == Store.Steam && ledger.SteamPaused)
                        return T("Sesión en pausa. Vuelve a vincular Steam", "Session paused. Relink Steam");
                    if (ledger?.PausedWebStores.Contains(store) == true)
                        return T("Sesión en pausa. Abre la cuenta", "Session paused. Open account");
                    return null;
                }
                catch (Exception error) when (error is TimeoutException || error is OperationCanceledException)
                { return T("La tienda no responde", "Store timed out"); }
                catch (Exception) { return unknown; }
            }
        }

        internal async Task OpenAccount(Store store)
        {
            if (store == Store.Steam) { await LinkSteam(true); return; }
            if (busy || ledger == null || stop.IsCancellationRequested) return;
            message = null;
            busy = true;
            Render();
            var ready = false;
            try
            {
                OpenWeb(StoreWeb.Home(store));
                ledger.PausedWebStores.Remove(store);
                InvalidateChecks(store);
                ready = SaveHistory();
            }
            catch (Exception)
            {
                message = T("No se pudo abrir la cuenta.", "Could not open the account.");
            }
            finally { busy = false; Render(); }
            if (ready) await Run();
        }

        internal void SaveCode(Cycle cycle, string code)
        {
            if (busy || ledger == null || cycle.Store != Store.Prime) return;
            try
            {
                cycle.EncryptedCode = Redemption.Protect(code);
                cycle.CodeRedeemed = false;
                SaveHistory();
            }
            catch (Exception) { message = T("No se pudo guardar el código.", "Could not save the code."); }
            Render();
        }

        internal void CopyCode(Cycle cycle)
        {
            if (string.IsNullOrEmpty(cycle.EncryptedCode) || cycle.CodeRedeemed) return;
            try { Clipboard.SetText(Redemption.Open(cycle.EncryptedCode)); }
            catch (Exception) { message = T("No se pudo copiar el código.", "Could not copy the code."); Render(); }
        }

        internal void Redeem(Cycle cycle)
        {
            if (cycle.Store != Store.Prime) return;
            try { OpenWeb(PrimeFeed.RedeemUrl(cycle.Offer.Destination, cycle.Offer.Url)); }
            catch (Exception) { message = T("No se pudo abrir el canje.", "Could not open redemption."); Render(); }
        }

        internal void ConfirmCode(Cycle cycle)
        {
            if (busy || ledger == null || cycle.Store != Store.Prime || string.IsNullOrEmpty(cycle.EncryptedCode)) return;
            cycle.CodeRedeemed = true;
            cycle.EncryptedCode = null;
            if (!CleanHistory()) SaveHistory();
            Render();
        }

        internal async Task LinkSteam(bool login)
        {
            if (busy || ledger == null || stop.IsCancellationRequested) return;
            busy = true;
            Render();
            try
            {
                if (login) OpenWeb(SteamFeed.Origin + "/login/");
                var result = await new SteamSession(PlayniteApi.WebViews).Check(null, null, false, stop.Token);
                if (stop.IsCancellationRequested) return;
                var account = (string)result["account"];
                if ((string)result["state"] == "ready" && uint.TryParse(account, out var id) && id != 0)
                {
                    var oldAccount = ledger.SteamAccount;
                    ledger.SteamAccount = account;
                    ledger.SteamPaused = false;
                    InvalidateChecks(Store.Steam);
                    if (oldAccount != account)
                    {
                        foreach (var cycle in ledger.Cycles.Where(c => c.Store == Store.Steam))
                        {
                            cycle.OwnedBy = null;
                            cycle.ClaimedAutomatically = false;
                            cycle.RequestedSteamClaim = false;
                            cycle.ConfirmedManually = false;
                            cycle.SyncedLocally = false;
                        }
                    }
                    if (SaveHistory()) message = T("Sesión de Steam vinculada.", "Steam session linked.");
                }
                else message = T("Inicia sesión en Steam y vuelve a vincular.", "Sign in to Steam and link again.");
            }
            catch (Exception)
            {
                message = T("No se pudo comprobar la sesión de Steam.", "Could not verify the Steam session.");
            }
            finally { busy = false; Render(); }
        }

        internal void OpenOffer(Cycle cycle)
        {
            if (!Uri.TryCreate(cycle.Offer.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                !(PrimeFeed.IsLuna(uri.Host) ||
                new[] { "store.epicgames.com", "store.steampowered.com", "www.gog.com", "freebies.indiegala.com" }.Contains(uri.Host))) return;
            try { OpenWeb(uri.AbsoluteUri); }
            catch (Exception)
            {
                try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
                catch (Exception) { message = T("No se pudo abrir la tienda.", "Could not open the store."); Render(); }
            }
        }

        private void SyncSteam()
        {
            if (ledger.SteamAccount == null || ledger.SteamPaused) return;
            var steamIntegration = new Guid("CB91DFC9-B977-43BF-8E70-55F46E410FAB");
            var games = PlayniteApi.Database.Games;
            var pending = ledger.Cycles.Where(c => c.Store == Store.Steam && c.ClaimedAutomatically &&
                c.OwnedBy == ledger.SteamAccount && !c.SyncedLocally &&
                c.Offer.Category == Category.Game && c.Offer.SteamApp > 0).ToList();
            foreach (var cycle in pending)
            {
                var app = cycle.Offer.SteamApp.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var name = Id + "/steam/" + ledger.SteamAccount + "/" + app;
                var entryId = EntryId(name);
                if (games.Get(entryId) == null && !games.Any(g => g.PluginId == steamIntegration && g.GameId == app))
                {
                    games.Add(new Game(cycle.Offer.Title)
                    {
                        Id = entryId,
                        Links = new ObservableCollection<Link> { new Link("Steam", cycle.Offer.Url) }
                    });
                }
                cycle.SyncedLocally = true;
                if (!SaveHistory()) return;
            }
        }

        private void SyncOther(Store store)
        {
            var games = PlayniteApi.Database.Games;
            foreach (var cycle in ledger.Cycles.Where(c => c.Store == store && c.OtherStoreClaimed &&
                !c.SyncedLocally && c.Offer.Category == Category.Game))
            {
                var entryId = EntryId(Id + "/" + store + "/" + cycle.Offer.Id);
                if (games.Get(entryId) == null)
                    games.Add(new Game(cycle.Offer.Title)
                    {
                        Id = entryId,
                        Links = new ObservableCollection<Link> { new Link(Shop(store), cycle.Offer.Url) }
                    });
                cycle.SyncedLocally = true;
                if (!SaveHistory()) return;
            }
        }

        private static Guid EntryId(string name)
        {
            using (var sha = SHA256.Create())
                return new Guid(sha.ComputeHash(Encoding.UTF8.GetBytes(name)).Take(16).ToArray());
        }

        private void OpenWeb(string url)
        {
            using (var web = PlayniteApi.WebViews.CreateView(new WebViewSettings
                { JavaScriptEnabled = true, WindowWidth = 1100, WindowHeight = 760 }))
            {
                web.Navigate(url);
                web.OpenDialog();
            }
        }

        internal void Confirm(Cycle cycle)
        {
            if (busy || ledger == null || cycle == null || !Ledger.Active(cycle, DateTimeOffset.UtcNow)) return;
            cycle.ConfirmedManually = !cycle.ConfirmedManually;
            SaveHistory();
            Render();
        }

        internal void OpenSettings() => PlayniteApi.MainView.OpenPluginSettings(Id);
        internal void Render()
        {
            view?.Show(ledger, settings.Current, busy, checking);
            settings.Refresh(feedStatus, !busy && ledger != null && !stop.IsCancellationRequested, message);
        }
    }
}

