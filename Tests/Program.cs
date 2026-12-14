// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Plugins;
using PlayniteFreeGameClaimer;

internal static class Program
{
    private static readonly DateTimeOffset Day = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.FirstOrDefault() == "--live")
                return Live(args.Skip(1).FirstOrDefault() ?? "ES").GetAwaiter().GetResult();
            if (args.FirstOrDefault() == "--live-epic")
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    var observed = new EpicFeed().Read(http, "ES", CancellationToken.None).GetAwaiter().GetResult();
                    var now = DateTimeOffset.UtcNow;
                    Check(observed.Offers.Any(offer => offer.Title == args[1] && offer.Start <= now && now < offer.End),
                        "Epic ES reports the expected active giveaway " + args[1]);
                }
                return 0;
            }
            if (args.FirstOrDefault() == "--live-prime-destinations")
            {
                CheckDecemberDestinations().GetAwaiter().GetResult();
                return 0;
            }
            var folder = Path.Combine(Path.GetTempPath(), "pfgc-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                if (args.FirstOrDefault() == "--live-update")
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    using (var client = new HttpClient(new HttpClientHandler { UseCookies = false })
                        { MaxResponseContentBufferSize = 8 * 1024 * 1024, Timeout = TimeSpan.FromSeconds(15) })
                    {
                        client.DefaultRequestHeaders.UserAgent.ParseAdd("PlayniteFreeGameClaimer/0.2.20");
                        var release = UpdateCheck.Find(client, CancellationToken.None).GetAwaiter().GetResult();
                        var package = UpdateCheck.Download(client, release, new Version(0, 0, 0),
                            new Guid("7ce56a72-c9d6-4d33-8c76-3d3f751e739e"), folder, CancellationToken.None).GetAwaiter().GetResult();
                        Check(File.Exists(package), "verified GitHub package without installing: " + Path.GetFileName(package));
                    }
                    return 0;
                }
                Cycles(Path.Combine(folder, "ledger.json"));
                HistoryRetention(Path.Combine(folder, "retention.json"));
                Parsers();
                CheckIndieLibrary();
                Prime(Path.Combine(folder, "prime.json"));
                if (args.Length != 0) Package(args[0], folder, args.ElementAtOrDefault(1) ?? "en_US");
            }
            finally
            {
                var testFolder = new DirectoryInfo(folder);
                if (testFolder.Parent.FullName == new DirectoryInfo(Path.GetTempPath()).FullName &&
                    testFolder.Name.StartsWith("pfgc-test-", StringComparison.Ordinal))
                    testFolder.Delete(true);
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void Cycles(string file)
    {
        var ledger = new Ledger();
        ledger.Observe(Store.Epic, new[] { Offer("id", Day, Day.AddDays(1)) }, Day.AddHours(-2), true);
        Check(Notify(ledger, Store.Epic, Day.AddHours(-2)) == 0, "upcoming stays silent");
        Check(Notify(ledger, Store.Epic, Day) == 1, "one notification when it starts");
        ledger.Save(file);
        ledger = Ledger.Load(file);
        ledger.Observe(Store.Epic, new[] { Offer("id", Day, Day.AddDays(1)), Offer("id", Day, Day.AddDays(1)) }, Day.AddHours(1), true);
        Check(Notify(ledger, Store.Epic, Day.AddHours(1)) == 0 && ledger.Cycles.Count == 1, "duplicates and restart");
        ledger.Observe(Store.Epic, new Offer[0], Day.AddHours(2), false);
        Check(!ledger.Cycles.Single().Closed.HasValue, "partial or failed checks are not disappearance");
        ledger.Observe(Store.Epic, new[] { Offer("id", Day.AddMinutes(10), Day.AddDays(1)) }, Day.AddHours(3), true);
        Check(Notify(ledger, Store.Epic, Day.AddHours(3)) == 0 && ledger.Cycles.Count == 1, "edited overlapping dates retain the cycle");
        ledger.Observe(Store.Epic, new[] { Offer("id", Day.AddDays(1), Day.AddDays(2)) }, Day.AddDays(1), true);
        Check(Notify(ledger, Store.Epic, Day.AddDays(1)) == 1 && ledger.Cycles.Count == 2, "same offer in a later cycle");
        ledger.Observe(Store.Steam, new[] { Offer("id") }, Day, true, "ES");
        Check(Notify(ledger, Store.Steam, Day) == 1, "same ID in another store");
        ledger.Observe(Store.Steam, new Offer[0], Day.AddDays(1), true, "US");
        ledger.Observe(Store.Steam, new Offer[0], Day.AddDays(1), false, "ES");
        ledger.Observe(Store.Steam, new[] { Offer("id") }, Day.AddDays(1), true, "ES");
        Check(Notify(ledger, Store.Steam, Day.AddDays(1)) == 0, "undated offer survives partial checks and other markets");
        ledger.Observe(Store.Steam, new Offer[0], Day.AddDays(2), true, "ES");
        ledger.Save(file);
        ledger = Ledger.Load(file);
        ledger.Observe(Store.Steam, new[] { Offer("id") }, Day.AddDays(3), true, "ES");
        Check(Notify(ledger, Store.Steam, Day.AddDays(3)) == 1, "undated recurrence after confirmed absence and restart");
        ledger.Observe(Store.Gog, new[] { Offer("gog", null, Day.AddDays(1)) }, Day, true);
        Check(Notify(ledger, Store.Gog, Day) == 1, "dated GOG close");
        ledger.Observe(Store.Gog, new[] { Offer("gog", null, Day.AddDays(4)) }, Day.AddDays(3), true);
        Check(Notify(ledger, Store.Gog, Day.AddDays(3)) == 1, "end timestamp identifies a later GOG cycle after downtime");
        var same = ledger.Cycles.Last();
        same.ConfirmedManually = true;
        ledger.Save(file);
        Check(Ledger.Load(file).Cycles.Last().ConfirmedManually, "manual confirmation survives restart");

        var checkedCycle = ledger.Cycles.Last();
        Check(checkedCycle.NeedsCheck(Mode.Manual, false), "ordinary check includes an unchecked offer");
        checkedCycle.CheckedMode = Mode.Manual;
        checkedCycle.LastOwnership = Ownership.Owned;
        ledger.Save(file);
        var afterRestart = Ledger.Load(file).Cycles.Last();
        Check(!afterRestart.NeedsCheck(Mode.Manual, false) && afterRestart.LastOwnership == Ownership.Owned,
            "ordinary check skips a reviewed offer and preserves its result after restart");
        Check(afterRestart.NeedsCheck(Mode.Manual, true), "check all revisits an already reviewed offer");
        Check(afterRestart.NeedsCheck(Mode.Automatic, false), "switching to automatic mode permits the first automatic review");
        afterRestart.InvalidateCheck();
        Check(afterRestart.NeedsCheck(Mode.Manual, false) && afterRestart.LastOwnership == Ownership.Unknown,
            "relinking a store invalidates its previous check and ownership result");
    }

    private static void HistoryRetention(string file)
    {
        var ended = new Cycle { Store = Store.Epic, Offer = Offer("ended", Day.AddDays(-7), Day) };
        var pending = new Cycle { Store = Store.Prime, Offer = Offer("code", null, Day), EncryptedCode = "pending" };
        var undated = new Cycle { Store = Store.Steam, Offer = Offer("undated") };
        var ledger = new Ledger();
        ledger.Cycles.AddRange(new[] { ended, pending, undated });
        Check(!ledger.PruneHistory(Day.AddDays(1).AddTicks(-1)), "keeps ended promotions until 24 hours have elapsed");
        ledger.Observe(Store.Steam, Array.Empty<Offer>(), Day.AddHours(1), false);
        Check(ledger.PruneHistory(Day.AddDays(1)) && ledger.Cycles.SequenceEqual(new[] { pending, undated }),
            "purges at 24 hours, preserving unredeemed codes and undated offers after failed checks");
        ledger.Observe(Store.Epic, new[] { Offer("ended", Day.AddDays(-7), Day) }, Day.AddDays(1), true);
        Check(ledger.Cycles.Count == 2, "stale catalog entries do not restore purged games");
        ledger.Observe(Store.Steam, Array.Empty<Offer>(), Day.AddDays(1), true);
        Check(ledger.PruneHistory(Day.AddDays(2)) && ledger.Cycles.Single() == pending,
            "the 24-hour clock starts at confirmed disappearance for undated offers");
        pending.CodeRedeemed = true;
        pending.EncryptedCode = null;
        Check(ledger.PruneHistory(Day.AddDays(2)), "old offers can be purged after their codes are redeemed");
        ledger.Save(file);
        ledger = Ledger.Load(file);
        Check(ledger.Cycles.Count == 0, "purge survives restart");
        ledger.Observe(Store.Epic, new[] { Offer("ended", Day.AddDays(2), Day.AddDays(3)) }, Day.AddDays(2), true);
        Check(Notify(ledger, Store.Epic, Day.AddDays(2)) == 1, "the same game can notify again in a new cycle after purge");
    }

    private static void Parsers()
    {
        var epic = EpicFeed.Parse(JObject.Parse(@"{
          'data':{'Catalog':{'searchStore':{'elements':[{
            'id':'offer','namespace':'game','title':'Example','offerType':'BASE_GAME','productSlug':'example/home',
            'price':{'totalPrice':{'originalPrice':999,'discountPrice':0}},
            'promotions':{'promotionalOffers':[{'promotionalOffers':[
              {'startDate':'2026-12-10T00:00:00Z','endDate':'2026-12-11T00:00:00Z','discountSetting':{'discountPercentage':0}},
              {'startDate':'2026-12-11T00:00:00Z','endDate':'2026-12-12T00:00:00Z','discountSetting':{'discountPercentage':50}}
            ]}],'upcomingPromotionalOffers':[]}
          }]}}}}"));
        Check(epic.Complete && epic.Offers.Single().Url == "https://store.epicgames.com/p/example", "Epic rejects ordinary discount");
        var holiday = JObject.Parse(@"{
          'data':{'Catalog':{'searchStore':{'elements':[{
            'id':'revealed','namespace':'game','title':'Example Deluxe Edition','offerType':'OTHERS',
            'isCodeRedemptionOnly':true,'productSlug':'example--deluxe-edition','urlSlug':'holiday-mysterygame1',
            'categories':[{'path':'freegames/vaulted'},{'path':'freegames'},{'path':'games'},{'path':'applications'}],
            'price':{'totalPrice':{'originalPrice':0,'discountPrice':0}},
            'promotions':{'promotionalOffers':[{'promotionalOffers':[
              {'startDate':'2026-12-10T16:00:00Z','endDate':'2026-12-17T16:00:00Z','discountSetting':{'discountPercentage':0}}
            ]}],'upcomingPromotionalOffers':[]}
          }]}}}}");
        var elements = (JArray)holiday.SelectToken("data.Catalog.searchStore.elements");
        var teaser = (JObject)elements[0].DeepClone();
        teaser["id"] = "teaser";
        teaser["productSlug"] = "[]";
        elements.Add(teaser);
        var genericCode = (JObject)elements[0].DeepClone();
        genericCode["id"] = "generic-code";
        genericCode["categories"] = JArray.Parse(@"[{'path':'games'}]");
        elements.Add(genericCode);
        var paid = (JObject)elements[0].DeepClone();
        paid["id"] = "paid";
        paid.SelectToken("price.totalPrice")["discountPrice"] = 199;
        elements.Add(paid);
        var resolved = EpicFeed.Parse(holiday);
        Check(resolved.Complete && resolved.Offers.Single().Id == "game/revealed" &&
            resolved.Offers.Single().Url == "https://store.epicgames.com/p/example--deluxe-edition",
            "Epic includes a revealed vaulted giveaway and excludes teasers, unrelated code offers and paid products");
        var steam = JObject.Parse(@"{'name':'Example','type':'game','package_groups':[{'subs':[
            {'packageid':11,'is_free_license':true,'price_in_cents_with_discount':0,'option_text':'Regular F2P'},
            {'packageid':12,'is_free_license':true,'price_in_cents_with_discount':0,'option_text':'Limited Free Promotional Package'}
        ]}]}");
        Check(SteamFeed.Parse(100, steam).Single().SteamPackage == 12, "Steam accepts only the confirmed promotional package type");
        var indie = IndieGalaFeed.Parse(@"<div class='products-col-inner'><a class='fit-click' href='/example'>
            <span class='product-title'>Example</span><img data-img-src='/imgs/devs/freebies/products/12345678-4321-4321-4321-123456789012/a.jpg'>
            </a></div>");
        Check(indie.Complete && indie.Offers.Single().Url == "https://freebies.indiegala.com/example", "IndieGala validates UUID and product URL");
    }

    private static void CheckIndieLibrary()
    {
        var id = Guid.NewGuid().ToString();
        var offer = new Offer { Id = id, Title = "Example", Url = "https://freebies.indiegala.com/example" };
        var cycle = new Cycle { Store = Store.IndieGala, Offer = offer, RequestedIndieClaim = true, CheckedMode = Mode.Automatic };
        Check(IndieGalaLibrary.Parse(new JObject()) == null &&
            IndieGalaLibrary.Parse(JObject.Parse("{'products':[null,'invalid']}")) == null,
            "unavailable or malformed IndieGala library is not an empty library");
        var empty = IndieGalaLibrary.Parse(new JObject { ["products"] = new JArray() });
        Check(empty != null && !empty.Confirm(cycle, Mode.Manual) && cycle.LastOwnership == Ownership.Unknown,
            "empty collection does not infer a missing license");
        var library = IndieGalaLibrary.Parse(new JObject { ["products"] = new JArray(id.ToUpperInvariant(), id) });
        Check(!cycle.NeedsCheck(Mode.Automatic, false) && library.Confirm(cycle, Mode.Automatic) &&
            cycle.LastOwnership == Ownership.Owned && cycle.RequestedIndieClaim && !cycle.OtherStoreClaimed,
            "web library confirms an earlier IndieGala attempt without repeating it");
        cycle.Store = Store.Steam;
        Check(!library.Confirm(cycle, Mode.Manual), "IndieGala web ownership does not affect Steam");
        cycle.Store = Store.IndieGala;
        cycle.Offer.Id = Guid.NewGuid().ToString();
        cycle.InvalidateCheck();
        Check(!library.Confirm(cycle, Mode.Manual) && cycle.LastOwnership == Ownership.Unknown,
            "a different product ID with the same title is not marked owned");
    }

    private sealed class ReleaseHandler : HttpMessageHandler
    {
        public string Tag = "v99.0.0";
        public byte[] PackageBytes;
        public int Downloads;
        public bool CatalogTimeout;
        public bool Giveaway;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string catalog = null;
            switch (request.RequestUri.Host)
            {
                case "store-site-backend-static.ak.epicgames.com":
                    catalog = "{'data':{'Catalog':{'searchStore':{'elements':[]}}}}"; break;
                case "store.steampowered.com": catalog = "{'results_html':'','total_count':0}"; break;
                case "sections.gog.com":
                    if (CatalogTimeout) throw new TimeoutException();
                    if (!Giveaway) catalog = "{'sections':[]}";
                    else if (request.RequestUri.AbsolutePath.EndsWith("/sections/example"))
                        catalog = "{'properties':{'product':{'title':'WarBreeds'},'endDate':'2099-12-31T00:00:00Z'}}";
                    else catalog = "{'sections':[{'sectionType':'GIVEAWAY_SECTION','sectionId':'example'}]}";
                    break;
            }
            if (catalog != null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(catalog) });
            if (request.RequestUri.AbsoluteUri == UpdateCheck.Releases + "/download/" + Tag + "/FreeGamesClaimer_" + Tag + ".pext")
            {
                Downloads++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(PackageBytes) });
            }
            if (request.Method != HttpMethod.Get || request.RequestUri.AbsoluteUri !=
                "https://api.github.com/repos/Pirulazul/PlayniteFreeGameClaimer/releases/latest")
                throw new InvalidOperationException("Unexpected release request");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new JObject { ["tag_name"] = Tag }.ToString())
            });
        }
    }

    private static void VerifyDownload(string path, string folder)
    {
        var start = UpdateCheck.Installer(@"C:\Playnite", @"C:\Temp Files\update.pext");
        Check(start.FileName == @"C:\Playnite\Playnite.DesktopApp.exe" &&
            start.Arguments == "--installext \"C:\\Temp Files\\update.pext\"" && !start.UseShellExecute,
            "Playnite installer receives a separate quoted package path");
        string version;
        using (var zip = ZipFile.OpenRead(path))
        using (var reader = new StreamReader(zip.GetEntry("extension.yaml").Open()))
            version = reader.ReadToEnd().Split('\n').Single(line => line.StartsWith("Version: ")).Substring(9).Trim();
        var handler = new ReleaseHandler { Tag = "v" + version, PackageBytes = File.ReadAllBytes(path) };
        var name = "FreeGamesClaimer_" + handler.Tag + ".pext";
        var url = UpdateCheck.Releases + "/download/" + handler.Tag + "/" + name;
        string digest;
        using (var sha = System.Security.Cryptography.SHA256.Create())
            digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(handler.PackageBytes)).Replace("-", "").ToLowerInvariant();
        var asset = new JObject { ["name"] = name, ["browser_download_url"] = url,
            ["size"] = handler.PackageBytes.Length, ["digest"] = digest };
        var release = new JObject { ["tag_name"] = handler.Tag, ["assets"] = new JArray(asset) };
        var id = new Guid("7ce56a72-c9d6-4d33-8c76-3d3f751e739e");
        using (var client = new HttpClient(handler))
        {
            string Download(Guid expected) => UpdateCheck.Download(client, release, new Version(0, 0, 0),
                expected, folder, CancellationToken.None).GetAwaiter().GetResult();
            bool Rejected(Guid expected)
            {
                try { Download(expected); return false; }
                catch (InvalidDataException) { return true; }
            }
            asset["browser_download_url"] = "https://example.org/" + name;
            Check(Rejected(id) && handler.Downloads == 0, "external update URL rejected before download");
            asset["browser_download_url"] = url;
            asset["digest"] = "sha256:" + new string('0', 64);
            Check(Rejected(id), "corrupted update rejected");
            asset["digest"] = digest;
            Check(Rejected(Guid.NewGuid()), "wrong plugin identifier rejected");
            Check(File.ReadAllBytes(Download(id)).SequenceEqual(handler.PackageBytes), "verified update is byte-identical");
        }
    }

    private static void LoadLanguages(ZipArchive archive, string locale)
    {
        var languages = new[] { "en_US", "es_ES", "fr_FR", "de_DE", "it_IT", "pt_BR", "pt_PT" };
        var resources = Application.Current.Resources;
        ResourceDictionary english = null;
        foreach (var language in languages)
        {
            var entry = archive.Entries.Single(e => e.FullName.Replace('\\', '/') == "Localization/" + language + ".xaml");
            ResourceDictionary dictionary;
            using (var stream = entry.Open())
                dictionary = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
            if (language == "en_US") english = dictionary;
            Check(dictionary.Count == english.Count && dictionary.Count > 0 &&
                english.Keys.Cast<string>().All(key => key.StartsWith("LOCFreeGamesClaimer") &&
                    !string.IsNullOrWhiteSpace(dictionary[key] as string)), "complete dictionary " + language);
            if (language == "en_US" || language == locale)
                resources.MergedDictionaries.Add(dictionary);
        }
        var provider = Mock<IResourceProvider>(call =>
        {
            var key = (string)call.Args[0];
            if (call.MethodName == "GetString" && !resources.Contains(key))
                throw new InvalidOperationException("Missing resource " + key);
            return resources[key];
        });
        typeof(ResourceProvider).GetMethod("SetGlobalProvider", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { provider });
        var checks = new[] { "Check", "Comprobar", "Vérifier", "Prüfen", "Verifica", "Verificar", "Verificar" };
        Check(ResourceProvider.GetString("LOCFreeGamesClaimerCheck") == checks[Math.Max(0, Array.IndexOf(languages, locale))],
            "Playnite language or English fallback: " + locale);
    }

    private static void Package(string path, string folder, string locale)
    {
        Check(!UpdateCheck.ValidEntry("../extension.yaml") && !UpdateCheck.ValidEntry("Localization/../en_US.xaml") &&
            !UpdateCheck.ValidEntry("Localization/test.xaml") && !UpdateCheck.ValidEntry("Localization/test.dll") && !UpdateCheck.ValidEntry("Other/en_US.xaml"),
            "unexpected package paths rejected");
        VerifyDownload(path, folder);
        var installed = new Version(0, 2, 9, 0);
        var release = new JObject { ["tag_name"] = "v0.2.10" };
        Check(UpdateCheck.NewerRelease(release, installed) == new Version(0, 2, 10), "numeric release comparison");
        release["prerelease"] = true;
        Check(UpdateCheck.NewerRelease(release, installed) == null, "prerelease ignored");
        release.Remove("prerelease");
        release["draft"] = true;
        Check(UpdateCheck.NewerRelease(release, installed) == null, "draft release ignored");
        release.Remove("draft");
        release["tag_name"] = "0.2.9";
        Check(UpdateCheck.NewerRelease(release, installed) == null, "matching version without revision ignored");
        release["tag_name"] = "v0.2.8";
        Check(UpdateCheck.NewerRelease(release, installed) == null, "older release ignored");
        Check(UpdateCheck.Releases == "https://github.com/Pirulazul/PlayniteFreeGameClaimer/releases",
            "fixed GitHub releases page");
        var application = new Application();
        var dll = Path.Combine(folder, "PlayniteFreeGameClaimer.dll");
        using (var archive = ZipFile.OpenRead(path))
        {
            LoadLanguages(archive, locale);
            foreach (var file in new[] { "extension.yaml", "icon.png", "LICENSE", "NOTICE.md", "README.md", "CHANGELOG.md" })
                Check(archive.GetEntry(file) != null, "package includes " + file);
            using (var manifest = new StreamReader(archive.GetEntry("extension.yaml").Open()))
                Check(manifest.ReadToEnd().Split('\n').Any(line => line.TrimEnd() == "Icon: icon.png"),
                    "manifest references the packaged icon at the extension root");
            archive.GetEntry(Path.GetFileName(dll)).ExtractToFile(dll);
        }


        var themeText = new Style(typeof(System.Windows.Controls.TextBlock));
        themeText.Setters.Add(new Setter(System.Windows.Controls.TextBlock.ForegroundProperty,
            new DynamicResourceExtension("TextBrush")));
        themeText.Setters.Add(new Setter(System.Windows.Controls.TextBlock.FontSizeProperty, 16d));
        application.Resources["BaseTextBlockStyle"] = themeText;
        application.Resources["TextBrush"] = System.Windows.Media.Brushes.WhiteSmoke;
        var themedWindow = new Window();
        var dialogs = Mock<IDialogsFactory>(call =>
        {
            if (call.MethodName == "CreateWindow") return themedWindow;
            if (call.MethodName == "GetCurrentAppWindow") return null;
            throw new NotSupportedException(call.MethodName);
        });
        var paths = Mock<IPlaynitePathsAPI>(_ => folder);
        // The Playnite host normally initializes this service before loading extensions.
        var serializer = Mock<Playnite.SDK.Data.IDataSerializer>(call =>
        {
            if (call.MethodName == "ToJson") return Newtonsoft.Json.JsonConvert.SerializeObject(call.Args[0]);
            if (call.MethodName == "FromJsonFile")
                return Newtonsoft.Json.JsonConvert.DeserializeObject(File.ReadAllText((string)call.Args[0]),
                    call.MethodBase.GetGenericArguments()[0]);
            throw new NotSupportedException(call.MethodName);
        });
        typeof(Playnite.SDK.Data.Serialization).GetMethod("Init", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { serializer });
        var messages = new System.Collections.ObjectModel.ObservableCollection<NotificationMessage>();
        var notifications = Mock<INotificationsAPI>(call =>
        {
            if (call.MethodName == "get_Messages") return messages;
            if (call.MethodName == "Add") { messages.Add((NotificationMessage)call.Args[0]); return null; }
            throw new NotSupportedException(call.MethodName);
        });
        bool openedSettings = false, simulateProblems = true;
        var mainView = Mock<IMainViewAPI>(call =>
        {
            if (call.MethodName == "OpenPluginSettings") { openedSettings = true; return true; }
            return Dispatcher.CurrentDispatcher;
        });
        var visits = new System.Collections.Generic.List<string>();
        int steamDialogs = 0;
        var webViews = Mock<IWebViewFactory>(factory =>
        {
            string address = null;
            return Mock<IWebView>(call =>
            {
                switch (call.MethodName)
                {
                    case "Navigate":
                        address = (string)call.Args[0];
                        visits.Add(address);
                        if (simulateProblems && address.Contains("gog.com")) throw new TimeoutException();
                        return null;
                    case "Dispose": return null;
                    case "OpenDialog":
                        if (address == "https://steamcommunity.com/login/home/") steamDialogs++;
                        return null;
                    case "GetCurrentAddress": return address;
                    case "get_CanExecuteJavascriptInMainFrame": return true;
                    case "EvaluateScriptAsync":
                        var script = (string)call.Args[0];
                        object value = true;
                        if (script == "window.__pfgcRead") value = simulateProblems ? "{'state':'login'}" : "{'state':'ready'}";
                        if (script == "window.__pfgcResult") value = "{'state':'ready','account':'1234'}";
                        return Task.FromResult(new JavaScriptEvaluationResult { Success = true, Result = value });
                    default: throw new NotSupportedException(call.MethodName);
                }
            });
        });
        var api = Mock<IPlayniteAPI>(call =>
        {
            switch (call.MethodName)
            {
                case "get_Paths": return paths;
                case "get_MainView": return mainView;
                case "get_WebViews": return webViews;
                case "get_Dialogs": return dialogs;
                case "get_Notifications": return notifications;
                case "GetType": return typeof(IPlayniteAPI);
                default: throw new NotSupportedException(call.MethodName);
            }
        });
        var type = Assembly.Load(File.ReadAllBytes(dll)).GetType("PlayniteFreeGameClaimer.Claimer", true);
        var plugin = (GenericPlugin)Activator.CreateInstance(type, api);
        var settings = plugin.GetSettings(false);
        settings.BeginEdit();
        var settingsView = plugin.GetSettingsView(false);
        Check(settingsView != null && settings.VerifySettings(out _), "packaged settings instantiate");
        var sidebar = (System.Windows.Controls.UserControl)plugin.GetSidebarItems().Single().Opened();
        Check(sidebar != null, "packaged sidebar instantiates");
        var sidebarPanel = (System.Windows.Controls.DockPanel)sidebar.Content;
        var status = sidebarPanel.Children.OfType<System.Windows.Controls.TextBlock>().Single();
        var settingsPanel = (System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)settingsView.Content).Content;
        var bars = sidebarPanel.Children.OfType<WrapPanel>().ToArray();
        Check(bars.Length == 2 && bars[0].Children.OfType<Button>().Count() == 7 &&
            bars[0].Children.OfType<ComboBox>().Count() == 1 && bars[1].Children.Count == 3 &&
            status.Visibility == Visibility.Collapsed, "two toolbar rows, one filter and no idle status");
        var sections = settingsPanel.Children.OfType<Expander>().ToArray();
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var updateRow = settingsPanel.Children.OfType<WrapPanel>().Single();
        var toggle = updateRow.Children.OfType<ComboBox>().Single();
        var manual = updateRow.Children.OfType<Button>().Single();
        string Label(string key) => ResourceProvider.GetString("LOCFreeGamesClaimer" + key);
        Check((string)bars[0].Children.OfType<Button>().First().Content == Label("Check") &&
            (string)manual.Content == Label("CheckUpdates"), "localized toolbar and settings");
        Check(toggle.Items.Count == 3 && toggle.SelectedIndex == 1 && manual.IsEnabled, "default action is detect only");
        toggle.SelectedIndex = 2;
        var installDraft = settingsView.GetType().GetMethod("Read").Invoke(settingsView, null);
        Check((bool)installDraft.GetType().GetProperty("InstallOnClick").GetValue(installDraft), "install on click is opt-in");
        toggle.SelectedIndex = 0;
        var draft = settingsView.GetType().GetMethod("Read").Invoke(settingsView, null);
        Check(!(bool)draft.GetType().GetProperty("CheckUpdates").GetValue(draft) && manual.IsEnabled,
            "update preference is saved independently from manual search");
        var handler = new ReleaseHandler();
        var http = type.GetField("http", instance);
        ((HttpClient)http.GetValue(plugin)).Dispose();
        http.SetValue(plugin, new HttpClient(handler));
        var update = type.GetMethod("CheckForUpdates", instance);
        Task<string> Search(bool manualSearch) =>
            (Task<string>)update.Invoke(plugin, new object[] { manualSearch });
        var current = settings.GetType().GetProperty("Current").GetValue(settings);
        current.GetType().GetProperty("CheckUpdates").SetValue(current, false);
        var frame = new DispatcherFrame();
        var verifyUpdates = Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Search(false);
                Check(messages.Count == 0, "disabled automatic update notifications stay silent");
                manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; !manual.IsEnabled && i < 100; i++) await Task.Delay(20);
                Check(manual.IsEnabled && messages.Count == 1 && messages[0].Text.Contains("99.0.0") &&
                    messages[0].ActivationAction != null, "manual search produces a clickable update notification");
                await Search(true);
                Check(messages.Count == 1, "repeated search does not duplicate the notification");
                messages.Clear();
                current.GetType().GetProperty("CheckUpdates").SetValue(current, true);
                await Search(false);
                Check(messages.Count == 1 && messages[0].Type == NotificationType.Info && messages[0].Text.Contains("GitHub"),
                    "enabled startup check notifies about a newer release");
                messages.Clear();
                current.GetType().GetProperty("InstallOnClick").SetValue(current, true);
                await Search(false);
                Check(messages.Count == 1 && !messages[0].Text.Contains("GitHub") && messages[0].ActivationAction != null &&
                    handler.Downloads == 0, "install notification waits for a click before downloading");
                messages.Clear();
                handler.Tag = "invalid";
                Check(!string.IsNullOrEmpty(await Search(true)) && messages.Count == 0,
                    "invalid GitHub response gives manual feedback without a false notification");
                handler.Tag = "v" + type.Assembly.GetName().Version.ToString(3);
                await Search(true);
                Check(messages.Count == 0, "installed version generates no update notification");
                var run = type.GetMethod("Run", instance);
                Task Startup() => (Task)run.Invoke(plugin, new object[] { false, true });
                await Startup();
                Check(messages.Count == 1 && messages[0].Type == NotificationType.Error &&
                    messages[0].Text.Contains("Steam") && messages[0].Text.Contains("Epic Games Store") &&
                    messages[0].Text.Contains("GOG") && !messages[0].Text.Contains("IndieGala") &&
                    !messages[0].Text.Contains("Prime Gaming"), "one startup warning only for enabled stores");
                var warning = messages[0].Text;
                Check(warning.Contains(Label("SignIn")) &&
                    warning.Contains(Label("StoreTimeout")),
                    "startup distinguishes a signed-out store from a timeout");
                messages[0].ActivationAction();
                Check(openedSettings, "startup warning opens plugin settings");
                messages.Clear();
                simulateProblems = false;
                var ledger = type.GetField("ledger", instance).GetValue(plugin);
                ledger.GetType().GetProperty("SteamAccount").SetValue(ledger, "1234");
                visits.Clear();
                await Startup();
                Check(messages.Count == 0 && visits.Count == 3, "verified active sessions stay silent without offers");
                handler.CatalogTimeout = true;
                await Startup();
                Check(messages.Count == 1 && messages[0].Text.Contains("GOG") && !messages[0].Text.Contains("Steam"),
                    "catalog timeout warns even with a valid session");
                messages.Clear();
                visits.Clear();
                await (Task)run.Invoke(plugin, new object[] { false, false });
                Check(messages.Count == 0 && visits.Count == 0, "manual checks do not repeat startup warnings");
                handler.CatalogTimeout = false;
                handler.Giveaway = true;
                await (Task)run.Invoke(plugin, new object[] { false, false });
                await (Task)run.Invoke(plugin, new object[] { true, false });
                Check(messages.Count == 1 && messages[0].Text == "It's FREE! - WarBreeds (GOG)" &&
                    messages[0].ActivationAction != null, "free game notification uses the exact format once and remains clickable");
                visits.Clear();
                await (Task)type.GetMethod("LinkSteam", instance).Invoke(plugin, new object[] { true });
                Check(steamDialogs == 1 && visits.SequenceEqual(new[]
                {
                    "https://steamcommunity.com/login/home/", "https://store.steampowered.com/?l=english"
                }), "Steam opens Community sign-in directly and checks the store session after the dialog returns");
            }
            finally { frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        verifyUpdates.Task.Unwrap().GetAwaiter().GetResult();
        var checking = type.GetField("checking", instance);
        var render = type.GetMethod("Render", instance);
        var checks = (System.Collections.IDictionary)type.GetField("feedStatus", instance).GetValue(plugin);
        checks.Clear();
        checks.Add(Enum.Parse(type.Assembly.GetType("PlayniteFreeGameClaimer.Store"), "Steam"), "12/12/2026 18:45");
        checking.SetValue(plugin, true);
        render.Invoke(plugin, null);
        Check(status.Visibility == Visibility.Visible &&
            status.Text == Label("CheckingStores"),
            "only the active check message appears in the sidebar");
        checking.SetValue(plugin, false);
        render.Invoke(plugin, null);
        Check(status.Visibility == Visibility.Collapsed && status.Text == "", "completed checks leave no status row");
        var headings = sections.Select(section => (TextBlock)section.Header).ToArray();
        foreach (var section in sections)
        {
            var body = (StackPanel)section.Content;
            var buttons = body.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToArray();
            var steam = ((TextBlock)section.Header).Text == "Steam";
            Check(body.Children.OfType<TextBlock>().Any(block => block.Text.Contains("18:45")) == steam,
                "last check appears only under the matching store");
            Check(!section.IsExpanded && buttons.Length == (steam ? 2 : 1) &&
                body.Children.OfType<CheckBox>().Count() == 3 && body.Children.OfType<ComboBox>().Count() == 1 &&
                body.Children.OfType<TextBlock>().Count() == 2, "collapsed store with account controls and options");
            if (steam)
            {
                section.IsExpanded = true;
                Check(body.Children.OfType<TextBlock>().All(block => !string.IsNullOrEmpty(block.Text)),
                    "Steam shows link state and last check");
                section.IsExpanded = false;
            }
        }
        Check(settings.VerifySettings(out _), "settings remain valid after collapsing stores");
        var owned = bars[0].Children.OfType<CheckBox>().Single();
        Check(owned.IsChecked == false, "legacy settings show owned games by default");
        owned.IsChecked = true;
        owned.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(owned.IsChecked == true, "hide owned filter saves on click");
        settings.EndEdit();
        var reopened = (GenericPlugin)Activator.CreateInstance(type, api);
        var panel = (DockPanel)((UserControl)reopened.GetSidebarItems().Single().Opened()).Content;
        var restored = panel.Children.OfType<WrapPanel>().First().Children.OfType<CheckBox>().Single();
        Check(restored.IsChecked == true, "hide owned survives saving settings and recreating the plugin");
        restored.IsChecked = false;
        restored.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        reopened.OnApplicationStopped(new OnApplicationStoppedEventArgs());
        var again = (GenericPlugin)Activator.CreateInstance(type, api);
        var againPanel = (DockPanel)((UserControl)again.GetSidebarItems().Single().Opened()).Content;
        Check(againPanel.Children.OfType<WrapPanel>().First().Children.OfType<CheckBox>().Single().IsChecked == false,
            "unchecking hide owned persists without opening settings");
        again.OnApplicationStopped(new OnApplicationStoppedEventArgs());
        var themedText = headings.Concat(new[] { status }).ToArray();
        Check(headings.Length == 5 && themedText.All(block => block.FontSize == 16 &&
            block.Foreground == System.Windows.Media.Brushes.WhiteSmoke), "sidebar status and settings headings use dark theme typography");
        sidebar.Resources["TextBrush"] = System.Windows.Media.Brushes.DarkSlateGray;
        settingsView.Resources["TextBrush"] = System.Windows.Media.Brushes.DarkSlateGray;
        Check(themedText.All(block => block.Foreground == System.Windows.Media.Brushes.DarkSlateGray),
            "text tracks a light theme brush without a hard-coded color");
        var dialog = (Window)type.GetMethod("CreateDialog", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(plugin, new object[] { "Theme test", new System.Windows.Controls.StackPanel() });
        Check(dialog == themedWindow && dialog.Title == "Theme test",
            "both dialog paths share Playnite's themed window factory");
        Check(plugin.GetMainMenuItems(null).Count() == 2, "both manual check commands are registered");
        plugin.OnApplicationStopped(new OnApplicationStoppedEventArgs());
    }

    private static void Prime(string file)
    {
        var json = JObject.Parse(@"{
            'data':{'currentUser':{'isSignedIn':true},'games':{'items':[
                {'id':'item1','assets':{'title':'GOG example','externalClaimLink':'https://gaming.amazon.com/foo-gog/dp/AAA'},
                 'offers':[{'id':'prior','endTime':'2026-12-09T00:00:00Z','offerSelfConnection':{'eligibility':{'offerState':'ENDED','isClaimed':true}}},
                           {'id':'new','endTime':'2026-12-11T00:00:00Z','offerSelfConnection':{'eligibility':{'offerState':'LIVE','isClaimed':true}}}]},
                {'id':'item2','isDirectEntitlement':true,'assets':{'title':'Amazon example','externalClaimLink':'https://example.org/foo/dp/BBB'},
                 'offers':[{'id':'direct','offerSelfConnection':{'eligibility':{'offerState':'LIVE','isClaimed':false,'canClaim':true}}}]}
            ]}}}");
        var snapshot = PrimeFeed.Parse(json, Day);
        Check(!snapshot.Complete && snapshot.Offers.Count == 2, "Prime skips ended cycles and remains non-authoritative for absences");
        var partner = snapshot.Offers.First();
        Check(partner.Id == "item1/new" && partner.Destination == Destination.Gog &&
            partner.DeliveryClaimed && partner.Url == "https://luna.amazon.com/claims/foo-gog/dp/AAA",
            "Prime distinguishes delivery from GOG redemption and normalizes claim link");
        var direct = snapshot.Offers.Last();
        Check(direct.Destination == Destination.AmazonGames && direct.Url == PrimeFeed.Home, "Prime rejects third-party claim links");
        var gog = JObject.Parse(@"{'pages':1,'products':[
            {'id':'10','title':'Example','slug':'example','productType':'game'},
            {'id':'11','title':'Example Deluxe Edition','slug':'example_deluxe','productType':'pack'}]}");
        Check(PrimeTarget.GogId(gog, "Example™", null) == 10, "GOG matches one exact title without borrowing the deluxe edition");
        Check(PrimeTarget.GogId(gog, "Unrelated", "example_deluxe") == 11, "GOG accepts the exact official product slug");
        ((JArray)gog["products"]).Add(JObject.Parse("{'id':'12','title':'Example','slug':'example-other','productType':'game'}"));
        Check(PrimeTarget.GogId(gog, "Example", null) == 0, "ambiguous GOG titles remain unverified");
        Check(PrimeTarget.ProductLink("https://gog.com/en/game/example?promo=test")?.Url ==
            "https://www.gog.com/en/game/example", "partner product links are canonical and omit tracking");
        Check(PrimeTarget.ProductLink("https://www.gog.com.example.net/en/game/example") == null &&
            PrimeTarget.ProductLink("https://www.gog.com/en/redeem") == null, "spoofed stores and generic redemption links are rejected");
        Check(PrimeTarget.UniqueProduct(JArray.Parse(@"['https://www.gog.com/en/game/a','https://www.gog.com/en/game/b']"),
            Destination.Gog) == null, "multiple partner links require disambiguation");
        Check(PrimeTarget.NormalizeTitle("King’s Quest: Chapter 2!") == PrimeTarget.NormalizeTitle("KINGS QUEST—chapter 2"),
            "case, apostrophes, punctuation and compact dashes are normalized");
        Check(PrimeTarget.NormalizeTitle("Warhammer 40,000: Space Marine™") == PrimeTarget.NormalizeTitle("Warhammer 40000 - Space Marine"),
            "thousands separators preserve the number");
        Check(!PrimeTarget.MatchesTitle("!!!", new JArray("-")) &&
            !PrimeTarget.MatchesTitle("Example", new JArray("Example: Deluxe Edition", "Example 2")),
            "empty keys, editions and sequels do not match");
        var cards = JArray.Parse(@"[
            {'titles':['ABRISS - build to destroy'], 'url':'https://store.epicgames.com/en-US/p/abriss-build-to-destroy-a12a7a'},
            {'titles':['Abriss: Build to Destroy Demo'], 'url':'https://store.epicgames.com/p/demo'},
            {'titles':['Abriss: Build to Destroy'], 'url':'https://store.epicgames.com.example.org/p/other'}]");
        var abriss = new Cycle
        {
            Store = Store.Prime, CheckedMode = Mode.Manual,
            Offer = new Offer { Title = "Abriss: Build to Destroy", Destination = Destination.Epic, DeliveryClaimed = true }
        };
        Check(abriss.NeedsCheck(Mode.Manual, false), "previously checked Prime delivery without a link gets a new search");
        abriss.EpicSearchAttempted = true;
        Check(!abriss.NeedsCheck(Mode.Manual, false) && abriss.NeedsCheck(Mode.Manual, true),
            "only Check all repeats an inconclusive search in the same mode");
        Check(PrimeTarget.UniqueEpicPage(abriss.Offer.Title, cards) == "https://store.epicgames.com/p/abriss-build-to-destroy-a12a7a" &&
            abriss.LastOwnership == Ownership.Unknown, "ABRISS resolves by title without inferring ownership");
        cards.Add(JObject.Parse("{'titles':['ABRISS Build to Destroy'], 'url':'https://store.epicgames.com/p/second'}"));
        Check(PrimeTarget.UniqueEpicPage(abriss.Offer.Title, cards) == null, "ambiguous Epic results are rejected");
        Check(PrimeTarget.UniqueEpicPage("New: Game", JArray.Parse(
            "[{'titles':['NEW - game'], 'url':'https://store.epicgames.com/p/unknown-123456'}]")) ==
            "https://store.epicgames.com/p/unknown-123456", "unknown games need no predefined slug");
        json.SelectToken("data.games.items[0].assets")["externalClaimLink"] =
            "https://luna.amazon.com/claims/bloodshed-epic/dp/amzn1.pg.item.8082fced-7c83-4d27-a959-3e9cea09feed/details?ingress=amzn";
        var dotted = PrimeFeed.Parse(json, Day).Offers.First();
        Check(dotted.Destination == Destination.Epic && dotted.Url.EndsWith("/amzn1.pg.item.8082fced-7c83-4d27-a959-3e9cea09feed"),
            "Luna product identifiers with dots preserve the claim page and destination");
        var known = PrimeAnnouncements.Parse("<ul><li>Clem (November 19, Epic Games Store)</li>" +
            "<li>WarBreeds (October 8, GOG Code)</li></ul>");
        var missing = new[]
        {
            new Cycle { Store = Store.Prime, Offer = Offer("CLeM") },
            new Cycle { Store = Store.Prime, Offer = Offer("WarBreeds") }
        };
        Check(PrimeAnnouncements.Apply(missing, known) && missing[0].Offer.Destination == Destination.Epic &&
            missing[1].Offer.Destination == Destination.Gog, "official announcements restore missing destinations in saved offers");
        ((JObject)json.SelectToken("data.currentUser"))["isSignedIn"] = false;
        var rejected = false;
        try { PrimeFeed.Parse(json, Day); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "Prime rejects signed-out response as catalog");

        var ledger = new Ledger();
        ledger.Observe(Store.Prime, snapshot.Offers, Day, false);
        const string sample = "ABCDE-12345-FGHIJ";
        var cycle = ledger.Cycles.First();
        cycle.EncryptedCode = Redemption.Protect(sample);
        ledger.Save(file);
        Check(!File.ReadAllText(file).Contains(sample), "pending code is absent from plaintext history");
        var saved = Ledger.Load(file);
        var restored = saved.Cycles.First();
        Check(Redemption.Open(restored.EncryptedCode) == sample && !restored.CodeRedeemed, "pending code survives restart");
        restored.EncryptedCode = null;
        restored.CodeRedeemed = true;
        saved.Save(file);
        var redeemed = Ledger.Load(file).Cycles.First();
        Check(redeemed.CodeRedeemed && redeemed.EncryptedCode == null, "confirmation retains status and discards the code");

        File.WriteAllText(file, @"{""Cycles"":[{""Id"":""7ce56a72-c9d6-4d33-8c76-3d3f751e739e"",""Store"":0,
            ""Offer"":{""Id"":""old"",""Title"":""Existing promotion""},""Notified"":true}]}");
        var legacy = Ledger.Load(file);
        legacy.Observe(Store.Epic, new[] { Offer("old") }, Day, true, "ES");
        Check(legacy.Cycles.Count == 1 && Notify(legacy, Store.Epic, Day) == 0 &&
            legacy.PausedWebStores.Count == 0, "0.1.0 ledger migrates without sending another notification");
    }

    private static async Task<int> Live(string market)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var http = new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.Deflate | DecompressionMethods.GZip
        }) { Timeout = TimeSpan.FromSeconds(15) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PlayniteFreeGameClaimer/0.2.0");
            IStoreFeed[] feeds = { new EpicFeed(), new SteamFeed(), new GogFeed(), new IndieGalaFeed() };
            var results = await Task.WhenAll(feeds.Select(async feed =>
            {
                using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
                try
                {
                    var snapshot = await feed.Read(http, market, deadline.Token);
                    Console.WriteLine(feed.Store + ": " + snapshot.Offers.Count + " offers, complete=" + snapshot.Complete);
                    return snapshot.Complete;
                }
                catch (Exception exception)
                {
                    Console.WriteLine(feed.Store + ": " + exception.GetType().Name + " " + exception.Message);
                    return false;
                }
            }));
            return results.All(x => x) ? 0 : 1;
        }
    }

    private static async Task CheckDecemberDestinations()
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var http = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.Deflate | DecompressionMethods.GZip,
            UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(10) })
        {
            var titles = new[]
            {
                "Bloodshed", "Radiolight", "WarBreeds", "Warhammer 40,000: Space Marine - Master Crafted Edition",
                "Werewolf: The Apocalypse - Earthblood", "CLeM", "Jurassic World Evolution 2"
            };
            var cycles = titles.Select(title => new Cycle { Store = Store.Prime,
                Offer = Offer(title, null, Day.AddDays(40)) }).ToList();
            await PrimeAnnouncements.FillMissing(http, cycles, Day, CancellationToken.None);
            foreach (var cycle in cycles)
            {
                var expected = cycle.Offer.Title == "WarBreeds" ? Destination.Gog : Destination.Epic;
                Check(cycle.Offer.Destination == expected, cycle.Offer.Title + " → " + cycle.Offer.Destination);
            }
        }
    }

    private static Offer Offer(string id, DateTimeOffset? start = null, DateTimeOffset? end = null) =>
        new Offer { Id = id, Title = id, Start = start, End = end };
    private static int Notify(Ledger ledger, Store store, DateTimeOffset now) =>
        ledger.MarkNotifications(store, now, _ => true).Count;

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }

    private static T Mock<T>(Func<IMethodCallMessage, object> handler) =>
        (T)new Proxy(typeof(T), handler).GetTransparentProxy();

    private sealed class Proxy : RealProxy
    {
        private readonly Func<IMethodCallMessage, object> handler;
        public Proxy(Type type, Func<IMethodCallMessage, object> handler) : base(type) { this.handler = handler; }

        public override IMessage Invoke(IMessage message)
        {
            var call = (IMethodCallMessage)message;
            try { return new ReturnMessage(handler(call), null, 0, call.LogicalCallContext, call); }
            catch (Exception exception) { return new ReturnMessage(exception, call); }
        }
    }
}
