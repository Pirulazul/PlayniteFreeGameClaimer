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
            var folder = Path.Combine(Path.GetTempPath(), "pfgc-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Cycles(Path.Combine(folder, "ledger.json"));
                Parsers();
                Prime(Path.Combine(folder, "prime.json"));
                if (args.Length != 0) Package(args[0], folder);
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

    private static void Package(string path, string folder)
    {
        var dll = Path.Combine(folder, "PlayniteFreeGameClaimer.dll");
        using (var archive = ZipFile.OpenRead(path))
        {
            foreach (var file in new[] { "extension.yaml", "LICENSE", "NOTICE.md", "README.md" })
                Check(archive.GetEntry(file) != null, "package includes " + file);
            archive.GetEntry(Path.GetFileName(dll)).ExtractToFile(dll);
        }

        new Application();
        var paths = Mock<IPlaynitePathsAPI>(_ => folder);
        var mainView = Mock<IMainViewAPI>(_ => Dispatcher.CurrentDispatcher);
        var api = Mock<IPlayniteAPI>(call =>
        {
            switch (call.MethodName)
            {
                case "get_Paths": return paths;
                case "get_MainView": return mainView;
                case "GetType": return typeof(IPlayniteAPI);
                default: throw new NotSupportedException(call.MethodName);
            }
        });
        var type = Assembly.Load(File.ReadAllBytes(dll)).GetType("PlayniteFreeGameClaimer.Claimer", true);
        var plugin = (GenericPlugin)Activator.CreateInstance(type, api);
        var settings = plugin.GetSettings(false);
        settings.BeginEdit();
        Check(plugin.GetSettingsView(false) != null && settings.VerifySettings(out _), "packaged settings instantiate");
        settings.CancelEdit();
        Check(plugin.GetSidebarItems().Single().Opened() is System.Windows.Controls.UserControl, "packaged sidebar instantiates");
        Check(plugin.GetMainMenuItems(null).Count() == 1, "manual check is registered");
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
