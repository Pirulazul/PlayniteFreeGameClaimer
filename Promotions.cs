// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace PlayniteFreeGameClaimer
{
    internal enum Store { Epic, Steam, Gog, Prime, IndieGala }
    internal enum Category { Game, Dlc }
    internal enum Mode { Disabled, Manual, Automatic }

    internal sealed class Offer
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }
        public Category Category { get; set; }
        public DateTimeOffset? Start { get; set; }
        public DateTimeOffset? End { get; set; }
        public int SteamApp { get; set; }
        public int SteamPackage { get; set; }
        public long GogProduct { get; set; }
        public Destination Destination { get; set; }
        public bool DeliveryClaimed { get; set; }
        public bool DeliveryCanClaim { get; set; }
    }

    internal sealed class Cycle
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Store Store { get; set; }
        public Offer Offer { get; set; }
        public DateTimeOffset? Closed { get; set; }
        public bool Notified { get; set; }
        public bool ConfirmedManually { get; set; }
        public string OwnedBy { get; set; }
        public bool ClaimedAutomatically { get; set; }
        public bool RequestedSteamClaim { get; set; }
        public bool SyncedLocally { get; set; }
        public string Market { get; set; }
        public string EncryptedCode { get; set; }
        public bool CodeRedeemed { get; set; }
        public bool RequestedPrimeClaim { get; set; }
        public bool RequestedIndieClaim { get; set; }
        public bool RequestedGogClaim { get; set; }
        public bool OtherStoreClaimed { get; set; }
    }

    internal sealed class Ledger
    {
        public List<Cycle> Cycles { get; set; } = new List<Cycle>();
        public string SteamAccount { get; set; }
        public bool SteamPaused { get; set; }
        public bool PrimeNeedsLogin { get; set; }
        public HashSet<Store> PausedWebStores { get; set; } = new HashSet<Store>();

        public void Observe(Store store, IEnumerable<Offer> offers, DateTimeOffset now, bool complete, string market = null)
        {
            var seen = new HashSet<Guid>();
            foreach (var offer in offers.OrderBy(o => o.Start))
            {
                var history = Cycles.Where(c => c.Store == store && c.Offer.Id == offer.Id);
                var cycle = history.LastOrDefault(c => offer.Start.HasValue && c.Offer.Start == offer.Start)
                    ?? history.LastOrDefault(c => !c.Closed.HasValue &&
                        !(c.Offer.End <= now && !offer.Start.HasValue && offer.End > now) &&
                        Overlaps(c.Offer, offer));
                if (cycle == null)
                {
                    cycle = new Cycle { Store = store };
                    Cycles.Add(cycle);
                }

                // Preserve announced boundaries if a later payload omits them.
                offer.Start = offer.Start ?? cycle.Offer?.Start;
                offer.End = offer.End ?? cycle.Offer?.End;
                if (offer.Start.HasValue && offer.End > now) cycle.Closed = null;
                cycle.Offer = offer;
                cycle.Market = market;
                seen.Add(cycle.Id);
            }

            foreach (var cycle in Cycles.Where(c => c.Store == store && !c.Closed.HasValue))
            {
                if (cycle.Offer.End <= now)
                    cycle.Closed = cycle.Offer.End;
                else if (complete && cycle.Market == market && !seen.Contains(cycle.Id))
                    cycle.Closed = now;
            }
        }

        private static bool Overlaps(Offer a, Offer b)
        {
            if (a.Start == b.Start) return true;
            if (a.End <= b.Start || b.End <= a.Start) return false;
            return !a.Start.HasValue || !b.Start.HasValue || (a.End.HasValue && b.End.HasValue);
        }

        public static bool Active(Cycle cycle, DateTimeOffset now) =>
            !cycle.Closed.HasValue && !(cycle.Offer.Start > now) && !(cycle.Offer.End <= now);

        public List<Cycle> MarkNotifications(Store store, DateTimeOffset now, Func<Cycle, bool> enabled)
        {
            var pending = Cycles.Where(c => c.Store == store && !c.Notified &&
                !c.ConfirmedManually && Active(c, now) && enabled(c)).ToList();
            foreach (var cycle in pending) cycle.Notified = true;
            return pending;
        }

        public static Ledger Load(string path)
        {
            if (!File.Exists(path)) return new Ledger();
            var ledger = JsonConvert.DeserializeObject<Ledger>(File.ReadAllText(path));
            if (ledger?.Cycles == null || ledger.Cycles.Any(c => c?.Offer == null))
                throw new InvalidDataException("Invalid promotion history.");
            return ledger;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(this, Formatting.Indented));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}
