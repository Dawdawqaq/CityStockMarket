using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Entities;

namespace CityStockMarket
{
    internal sealed class MarketHeadline
    {
        internal int Id;
        internal int Published;
        internal int Kind;
        internal string ListingId;
        internal string SenderName;
        internal Entity SenderEntity;
        internal string Text;
    }

    internal sealed class MarketNews
    {
        internal const int KindFinance = 0;
        internal const int KindResident = 1;
        internal const int KindAlert = 2;

        internal const int HeadlinesPerSample = 2;
        internal const int HeadlineLimit = 12;
        internal const int HistorySamples = 6;
        private const int CompanyCooldown = 3;
        private const int SectorCooldown = 4;
        private const int ChatterCooldown = 3;
        private const int ChirperCooldown = 5;

        private struct Sample
        {
            internal Sector Sector;
            internal int Price;
            internal int FairPrice;
            internal int Locations;
            internal int Workers;
            internal int Capacity;
            internal double? Margin;
        }

        private struct Candidate
        {
            internal string Key;
            internal int Kind;
            internal string ListingId;
            internal string SenderName;
            internal Entity SenderEntity;
            internal string Text;
            internal double Priority;
            internal bool ChirperEligible;
            internal bool Urgent;
        }

        private static readonly string[] sectorNames = { "制造", "商业", "办公", "原料开采", "渔业" };
        private static readonly string[] sectorNamesEnglish = { "Manufacturing", "Commerce", "Office", "Extraction", "Fishing" };
        private readonly Dictionary<string, Sample> previous = new Dictionary<string, Sample>();
        private readonly Dictionary<string, int> lastPublished = new Dictionary<string, int>();
        private readonly List<Candidate> candidates = new List<Candidate>(MarketBook.ListingLimit + 1);
        private readonly List<Candidate> events = new List<Candidate>(12);
        private readonly List<MarketHeadline> headlines = new List<MarketHeadline>(HeadlineLimit);
        private readonly int[] sectorCounts = new int[sectorNames.Length];
        private readonly double[] sectorMoves = new double[sectorNames.Length];
        private Candidate? pendingChatter;
        private int sampleNumber;
        private int headlineId;
        private int lastChatterSample = -ChatterCooldown;
        private int lastChirperSample = -ChirperCooldown;
        private MarketHeadline currentTop;

        internal IReadOnlyList<MarketHeadline> Headlines => headlines;
        internal int OpenStocks { get; private set; }
        internal int SampleAge(MarketHeadline headline) => headline == null ? 0 : Math.Max(0, sampleNumber - headline.Published);

        internal void Reset()
        {
            previous.Clear();
            lastPublished.Clear();
            candidates.Clear();
            events.Clear();
            headlines.Clear();
            pendingChatter = null;
            sampleNumber = OpenStocks = 0;
            lastChatterSample = -ChatterCooldown;
            lastChirperSample = -ChirperCooldown;
            currentTop = null;
        }

        internal void ClearHeadlineText()
        {
            candidates.Clear();
            events.Clear();
            headlines.Clear();
            pendingChatter = null;
            currentTop = null;
        }

        internal void Collect(IReadOnlyList<Listing> listings, bool enabled, ValuationHint hint)
        {
            sampleNumber++;
            currentTop = null;
            OpenStocks = 0;
            candidates.Clear();
            Array.Clear(sectorMoves, 0, sectorMoves.Length);
            Array.Clear(sectorCounts, 0, sectorCounts.Length);
            int expired = 0;
            while (expired < headlines.Count && sampleNumber - headlines[expired].Published >= HistorySamples)
                expired++;
            if (expired > 0) headlines.RemoveRange(0, expired);

            foreach (Listing listing in listings)
            {
                if (!listing.Active)
                {
                    previous.Remove(listing.Id);
                    continue;
                }

                OpenStocks++;
                var current = new Sample
                {
                    Sector = listing.Sector,
                    Price = listing.Price,
                    FairPrice = listing.FairPrice,
                    Locations = listing.Locations,
                    Workers = listing.Workers,
                    Capacity = listing.Capacity,
                    Margin = listing.Valuation?.Margin
                };
                if (enabled && previous.TryGetValue(listing.Id, out Sample before))
                {
                    double move = Change(before.Price, current.Price);
                    if (before.Sector == current.Sector)
                    {
                        sectorMoves[(int)current.Sector] += move;
                        sectorCounts[(int)current.Sector]++;
                    }
                    if (CanPublish(listing.Id, CompanyCooldown))
                    {
                        Candidate best = ForCompany(listing, before, current, move, hint);
                        if (best.Text != null) candidates.Add(best);
                    }
                }
                previous[listing.Id] = current;
            }

            if (!enabled)
            {
                events.Clear();
                headlines.Clear();
                pendingChatter = null;
                return;
            }
            AddSectorNews();
            candidates.AddRange(events);
            events.Clear();
            candidates.Sort((first, second) =>
            {
                int rank = second.Priority.CompareTo(first.Priority);
                return rank != 0 ? rank : string.CompareOrdinal(first.Key, second.Key);
            });

            double topPriority = double.MinValue;
            for (int i = 0; i < Math.Min(HeadlinesPerSample, candidates.Count); i++)
            {
                Candidate item = candidates[i];
                MarketHeadline headline = Enqueue(item.ListingId, item.Text, item.Kind, item.SenderName, item.SenderEntity);
                if (currentTop == null && item.ChirperEligible)
                {
                    currentTop = headline;
                    topPriority = item.Priority;
                }
                lastPublished[item.Key] = sampleNumber;
            }

            if (pendingChatter.HasValue)
            {
                Candidate chatter = pendingChatter.Value;
                pendingChatter = null;
                if (chatter.Urgent || sampleNumber - lastChatterSample >= ChatterCooldown)
                {
                    MarketHeadline residentHeadline = Enqueue(chatter.ListingId, chatter.Text, KindResident, chatter.SenderName, chatter.SenderEntity);
                    lastChatterSample = sampleNumber;
                    if (chatter.ChirperEligible && (currentTop == null || chatter.Priority > topPriority))
                        currentTop = residentHeadline;
                }
            }
        }

        internal void PublishPolicy(string id, string text) => Enqueue(id, text, KindFinance, null, Entity.Null);

        // 自动事件先进入候选池，与经营异动共用每轮头条预算和微谈冷却。
        internal void PublishEvent(string key, string listingId, string text, int priority, bool chirperEligible, int kind = KindFinance) =>
            events.Add(new Candidate { Key = "event/" + key, Kind = kind, ListingId = listingId, Text = text, Priority = priority, ChirperEligible = chirperEligible });

        internal void PublishResidentChatter(
            string key,
            string listingId,
            string senderName,
            Entity senderEntity,
            string text,
            int priority,
            bool urgent = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var candidate = new Candidate
            {
                Key = "chatter/" + key,
                Kind = KindResident,
                ListingId = listingId,
                SenderName = senderName,
                SenderEntity = senderEntity,
                Text = text,
                Priority = priority,
                ChirperEligible = true,
                Urgent = urgent
            };
            if (!pendingChatter.HasValue || priority > pendingChatter.Value.Priority)
                pendingChatter = candidate;
        }

        private MarketHeadline Enqueue(string id, string text, int kind, string senderName, Entity senderEntity)
        {
            var headline = new MarketHeadline
            {
                Id = ++headlineId,
                Published = sampleNumber,
                Kind = kind,
                ListingId = id,
                SenderName = senderName,
                SenderEntity = senderEntity,
                Text = text
            };
            if (headlines.Count >= HeadlineLimit) headlines.RemoveAt(0);
            headlines.Add(headline);
            return headline;
        }

        internal MarketHeadline TakeChirperHeadline()
        {
            if (currentTop == null || sampleNumber - lastChirperSample < ChirperCooldown)
                return null;

            // 只同步本轮最强头条。跳过的快讯不积压，也不在设置切回时补发。
            lastChirperSample = sampleNumber;
            return currentTop;
        }

        private bool CanPublish(string key, int cooldown) =>
            !lastPublished.TryGetValue(key, out int last) || sampleNumber - last >= cooldown;

        private static Candidate ForCompany(Listing listing, Sample before, Sample current, double priceMove, ValuationHint hint)
        {
            string name = listing.DisplayName;
            var best = new Candidate { Key = listing.Id, Kind = KindFinance, ListingId = listing.Id, ChirperEligible = true };
            void Offer(string text, double priority)
            {
                if (priority <= best.Priority) return;
                best.Text = text;
                best.Priority = priority;
            }

            if (before.Margin.HasValue && current.Margin.HasValue)
            {
                double gap = current.Margin.Value - before.Margin.Value;
                if (Math.Abs(gap) >= .08)
                    Offer(MarketText.Get($"业绩动向　{name} 统计利润率录得 {Rate(current.Margin.Value)}（前值 {Rate(before.Margin.Value)}）", $"Earnings · {name} reported a {Rate(current.Margin.Value)} margin (previously {Rate(before.Margin.Value)})."), 58 + Math.Min(30, Math.Abs(gap) * 100));
                double valuationMove = Change(before.FairPrice, current.FairPrice);
                if (hint != ValuationHint.None && Math.Abs(valuationMove) >= .05)
                {
                    string direction = valuationMove > 0 ? "上调" : "下调";
                    if (hint == ValuationHint.Band)
                        Offer(MarketText.Get($"研报关注　{name} 机构展望偏{(valuationMove > 0 ? "正面" : "谨慎")}", $"Research · Analysts are {(valuationMove > 0 ? "positive" : "cautious")} on {name}."), 56 + Math.Min(30, Math.Abs(valuationMove) * 175));
                    else
                        Offer(MarketText.Get($"估值{direction}　{name} 最新参考估值{direction} {Rate(Math.Abs(valuationMove))}", $"Valuation · {name} fair value {(valuationMove > 0 ? "rose" : "fell")} {Rate(Math.Abs(valuationMove))}."), 56 + Math.Min(30, Math.Abs(valuationMove) * 175));
                }
            }

            int locations = current.Locations - before.Locations;
            if (locations != 0 && (Math.Abs(locations) >= 2 || Math.Abs(locations) >= .10 * before.Locations))
            {
                string headline = locations > 0 ? MarketText.Get($"规模扩张　{name} 扩大布局，营业点由 {before.Locations} 增至 {current.Locations} 处", $"Expansion · {name} grew from {before.Locations} to {current.Locations} locations.")
                    : MarketText.Get($"规模收缩　{name} 收缩布局，营业点由 {before.Locations} 减至 {current.Locations} 处", $"Contraction · {name} shrank from {before.Locations} to {current.Locations} locations.");
                Offer(headline, 53 + Math.Min(28, Math.Abs(locations) * 8));
            }

            if (before.Capacity > 0 && current.Capacity >= 20)
            {
                double previousFill = (double)before.Workers / before.Capacity;
                double currentFill = (double)current.Workers / current.Capacity;
                double drop = previousFill - currentFill;
                if (drop >= .08 && currentFill <= .80)
                    Offer(MarketText.Get($"用工警报　{name} 用工偏紧，在岗率回落至 {Rate(currentFill)}（{current.Workers}/{current.Capacity}）", $"Staffing alert · {name} fell to a {Rate(currentFill)} fill rate ({current.Workers}/{current.Capacity})."), 62 + Math.Min(24, drop * 145));
            }

            if (Math.Abs(priceMove) >= .05)
                Offer(MarketText.Get($"股价异动　{name} 股价{(priceMove > 0 ? "走强，本轮上涨" : "承压，本轮下跌")} {Rate(Math.Abs(priceMove))}", $"Price move · {name} {(priceMove > 0 ? "rose" : "fell")} {Rate(Math.Abs(priceMove))}."), 54 + Math.Min(32, Math.Abs(priceMove) * 180));
            return best;
        }

        private void AddSectorNews()
        {
            int strongest = -1;
            double high = double.MinValue;
            double low = double.MaxValue;
            for (int sector = 0; sector < sectorNames.Length; sector++)
            {
                if (sectorCounts[sector] < 2) continue;
                double move = sectorMoves[sector] / sectorCounts[sector];
                if (move > high) { high = move; strongest = sector; }
                low = Math.Min(low, move);
            }

            const string key = "sector/rotation";
            if (strongest >= 0 && high >= .02 && high - low >= .035 && CanPublish(key, SectorCooldown))
                candidates.Add(new Candidate { Key = key, Kind = KindFinance, Text = MarketText.Get($"板块轮动　{sectorNames[strongest]}板块领涨，上市股平均上涨 {Rate(high)}", $"Sector rotation · {sectorNamesEnglish[strongest]} led with a mean gain of {Rate(high)} among listings."),
                    Priority = 57 + Math.Min(24, (high - low) * 185), ChirperEligible = true });
        }

        private static double Change(int before, int after) => before > 0 ? (after - before) / (double)before : 0;
        private static string Rate(double value) => value.ToString("0.0%", CultureInfo.InvariantCulture);
    }
}
