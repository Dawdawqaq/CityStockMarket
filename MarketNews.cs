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
                        Candidate best = ForCompany(listing, before, current, move, hint, sampleNumber);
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

        private static Candidate ForCompany(Listing listing, Sample before, Sample current, double priceMove, ValuationHint hint, int sampleNumber)
        {
            string name = listing.DisplayName;
            int v = (sampleNumber + listing.Ticker) % 3;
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
                {
                    string earningsText = gap > 0
                        ? v switch
                        {
                            0 => MarketText.Get($"【盈利走阔】{name} 经营利润率升至 {Rate(current.Margin.Value)}，盈利能力较前期（{Rate(before.Margin.Value)}）明显改善",
                                $"Margin expansion · {name} lifted operating margin to {Rate(current.Margin.Value)} (from {Rate(before.Margin.Value)})."),
                            1 => MarketText.Get($"【业绩向好】{name} 利润率跃升至 {Rate(current.Margin.Value)}，基本面动能持续释放",
                                $"Earnings strength · {name} posted a {Rate(current.Margin.Value)} margin as profitability accelerated."),
                            _ => MarketText.Get($"【财讯速递】{name} 单期利润率攀升至 {Rate(current.Margin.Value)}，机构关注度升温",
                                $"Margins up · {name} reached a {Rate(current.Margin.Value)} margin, drawing analyst attention.")
                        }
                        : v switch
                        {
                            0 => MarketText.Get($"【利润承压】{name} 经营利润率回落至 {Rate(current.Margin.Value)}（前期 {Rate(before.Margin.Value)}），成本压力显现",
                                $"Margin squeeze · {name} slipped to a {Rate(current.Margin.Value)} margin (was {Rate(before.Margin.Value)})."),
                            1 => MarketText.Get($"【盈利收缩】{name} 利润率下滑至 {Rate(current.Margin.Value)}，短期基本面面临考验",
                                $"Earnings pressure · {name}'s margin fell to {Rate(current.Margin.Value)}, testing near-term guidance."),
                            _ => MarketText.Get($"【经营警示】{name} 利润率降至 {Rate(current.Margin.Value)}，资金关注其盈利修复节奏",
                                $"Margin watch · {name} dropped to a {Rate(current.Margin.Value)} margin; market eyes recovery pace.")
                        };
                    Offer(earningsText, 58 + Math.Min(30, Math.Abs(gap) * 100));
                }
                double valuationMove = Change(before.FairPrice, current.FairPrice);
                if (hint != ValuationHint.None && Math.Abs(valuationMove) >= .05)
                {
                    string direction = valuationMove > 0 ? "上调" : "下调";
                    if (hint == ValuationHint.Band)
                    {
                        Offer(valuationMove > 0
                            ? MarketText.Get($"【研报评级】券商研报看好 {name} 经营韧性，机构展望转为偏正面", $"Analyst note · Street desks turn positive on {name}'s operating outlook.")
                            : MarketText.Get($"【研报提示】机构对 {name} 估值持谨慎态度，提示留意经营波动风险", $"Analyst note · Street desks take a cautious stance on {name}."),
                            56 + Math.Min(30, Math.Abs(valuationMove) * 175));
                    }
                    else
                    {
                        Offer(MarketText.Get($"【估值重估】{name} 内在参考估值{direction} {Rate(Math.Abs(valuationMove))}，二级市场定价同步校准",
                            $"Fair value · {name}'s intrinsic estimate {(valuationMove > 0 ? "rose" : "fell")} {Rate(Math.Abs(valuationMove))}."),
                            56 + Math.Min(30, Math.Abs(valuationMove) * 175));
                    }
                }
            }

            int locations = current.Locations - before.Locations;
            if (locations != 0 && (Math.Abs(locations) >= 2 || Math.Abs(locations) >= .10 * before.Locations))
            {
                string headline = locations > 0
                    ? (v == 0
                        ? MarketText.Get($"【加速扩店】{name} 线下版图扩至 {current.Locations} 处（新增 {locations} 处），门店扩张势头强劲",
                            $"Expansion · {name} opened {locations} new site(s), reaching {current.Locations} locations citywide.")
                        : MarketText.Get($"【版图扩容】{name} 营业点由 {before.Locations} 增至 {current.Locations} 处，市占率有望抬升",
                            $"Footprint growth · {name} scaled from {before.Locations} to {current.Locations} operating sites."))
                    : (v == 0
                        ? MarketText.Get($"【网点收缩】{name} 关停部分网点，营业点缩减至 {current.Locations} 处（原 {before.Locations} 处）",
                            $"Store closures · {name} trimmed its footprint from {before.Locations} to {current.Locations} sites.")
                        : MarketText.Get($"【缩表瘦身】{name} 缩减经营规模，在营网点净减少 {-locations} 处",
                            $"Downsizing · {name} scaled back operations by {-locations} site(s)."));
                Offer(headline, 53 + Math.Min(28, Math.Abs(locations) * 8));
            }

            if (before.Capacity > 0 && current.Capacity >= 20)
            {
                double previousFill = (double)before.Workers / before.Capacity;
                double currentFill = (double)current.Workers / current.Capacity;
                double drop = previousFill - currentFill;
                if (drop >= .08 && currentFill <= .80)
                {
                    Offer(v == 0
                        ? MarketText.Get($"【招工吃紧】{name} 多处网点出现用工缺口，满员率回落至 {Rate(currentFill)}（{current.Workers}/{current.Capacity}）",
                            $"Labor crunch · {name}'s staffing fill rate dropped to {Rate(currentFill)} ({current.Workers}/{current.Capacity}).")
                        : MarketText.Get($"【用工警报】{name} 在岗人手偏紧（{current.Workers}/{current.Capacity}），短期产能释放或受掣肘",
                            $"Staffing alert · {name} faces worker shortages ({current.Workers}/{current.Capacity}), capping output."),
                        62 + Math.Min(24, drop * 145));
                }
            }

            if (Math.Abs(priceMove) >= .05)
            {
                string priceText = priceMove > 0
                    ? v switch
                    {
                        0 => MarketText.Get($"【盘中异动】{name} 放量拉升 +{Rate(priceMove)}，买盘承接踊跃",
                            $"Tape mover · {name} rallied +{Rate(priceMove)} on active buying."),
                        1 => MarketText.Get($"【资金抢筹】{name} 短线冲高 +{Rate(priceMove)}，场内做多情绪升温",
                            $"Momentum · Buyers chased {name} up +{Rate(priceMove)} this cycle."),
                        _ => MarketText.Get($"【走强领跑】{name} 股价攀升 {Rate(priceMove)}，交投活跃度明显抬升",
                            $"Breakout · {name} climbed {Rate(priceMove)} as turnover picked up.")
                    }
                    : v switch
                    {
                        0 => MarketText.Get($"【盘面承压】{name} 短线下挫 −{Rate(Math.Abs(priceMove))}，场内抛压集中释放",
                            $"Sell-off · {name} slid −{Rate(Math.Abs(priceMove))} under heavy supply."),
                        1 => MarketText.Get($"【股价回吐】{name} 本轮走低 {Rate(Math.Abs(priceMove))}，资金避险减持",
                            $"Pullback · {name} dropped {Rate(Math.Abs(priceMove))} as funds trimmed exposure."),
                        _ => MarketText.Get($"【走势偏弱】{name} 震荡下行 {Rate(Math.Abs(priceMove))}，多空分歧加剧",
                            $"Weak tape · {name} fell {Rate(Math.Abs(priceMove))} amid choppy trading.")
                    };
                Offer(priceText, 54 + Math.Min(32, Math.Abs(priceMove) * 180));
            }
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
            {
                string text = (sampleNumber % 2) == 0
                    ? MarketText.Get($"【板块轮动】{sectorNames[strongest]}板块全线领涨，成分股平均走高 {Rate(high)}",
                        $"Sector rotation · {sectorNamesEnglish[strongest]} led the board, averaging +{Rate(high)}.")
                    : MarketText.Get($"【主线切换】资金集中流向{sectorNames[strongest]}板块，板块均涨 {Rate(high)}",
                        $"Capital flow · Funds rotated into {sectorNamesEnglish[strongest]}, lifting constituents +{Rate(high)} on average.");
                candidates.Add(new Candidate { Key = key, Kind = KindFinance, Text = text,
                    Priority = 57 + Math.Min(24, (high - low) * 185), ChirperEligible = true });
            }
        }

        private static double Change(int before, int after) => before > 0 ? (after - before) / (double)before : 0;
        private static string Rate(double value) => value.ToString("0.0%", CultureInfo.InvariantCulture);
    }
}
