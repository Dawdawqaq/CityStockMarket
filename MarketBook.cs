using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;

namespace CityStockMarket
{
    internal readonly struct DividendSettlement
    {
        internal readonly int Month;
        internal readonly int PaidStocks;
        internal readonly int EligibleStocks;
        internal readonly long PaidCents;
        internal readonly bool CashLimited;

        internal DividendSettlement(int month, int paidStocks, int eligibleStocks, long paidCents, bool cashLimited)
        {
            Month = month;
            PaidStocks = paidStocks;
            EligibleStocks = eligibleStocks;
            PaidCents = paidCents;
            CashLimited = cashLimited;
        }
    }

    internal enum Sector
    {
        Manufacturing, Retail, Office, Extraction, Fishing, Storage
    }

    internal enum ListingStatus
    {
        AwaitingSnapshot, WarmingUp, ProfitUnavailable, Trading, Halted
    }

    internal enum HaltReview { AwaitingSample, MissingBrand, LocalCompany, ConfirmingAbsence }

    internal struct IndustryActivity
    {
        internal int Locations;
        internal int Workers;

        internal void Add(IndustryActivity other)
        {
            Locations += other.Locations;
            Workers += other.Workers;
        }

        internal int CompareWeight(IndustryActivity other)
        {
            int workers = Workers.CompareTo(other.Workers);
            return workers != 0 ? workers : Locations.CompareTo(other.Locations);
        }
    }

    internal struct PriceBar
    {
        internal int Open;
        internal int High;
        internal int Low;
        internal int Close;

        internal PriceBar(int open, int close)
        {
            Open = open;
            High = Math.Max(open, close);
            Low = Math.Min(open, close);
            Close = close;
        }

        internal void Record(int price)
        {
            High = Math.Max(High, price);
            Low = Math.Min(Low, price);
            Close = price;
        }
    }

    internal sealed class Listing
    {
        private const int ProfitSampleAttempts = 3;
        private int missingProfitSamples;

        internal string Id;
        internal string Name;
        internal string Alias = string.Empty;
        internal int Ticker;
        internal string DisplayName => Alias.Length != 0 ? Alias : Name;
        internal Sector Sector;
        internal string Product = string.Empty;
        internal readonly IndustryActivity[] Business = new IndustryActivity[(int)Sector.Storage + 1];
        internal readonly Dictionary<(Sector Sector, string Product), IndustryActivity> BusinessProducts =
            new Dictionary<(Sector, string), IndustryActivity>();
        internal int Locations;
        internal int Workers;
        internal int Capacity;
        internal long Profit;
        internal long Income;
        internal int ReportingLocations;
        internal ListingStatus Status { get; private set; }
        internal bool Active => Status == ListingStatus.Trading;
        internal uint OpeningFrame;
        internal int Price = 10000;
        internal int FairPrice = 10000;
        internal ValuationEstimate? Valuation { get; private set; }
        internal int QuoteNumber;
        internal double QuoteVelocity;
        internal int Shares;
        internal long Cost;
        internal int HaltedSamples { get; private set; }
        internal HaltReview Review { get; private set; }
        private bool zeroLocationsConfirmed;
        internal double EffectiveTaxRate;
        internal bool TaxRateInitialized;
        internal double ActiveShock;
        internal double PendingJump;
        internal int ShockKind;
        internal double LastEarningsSurprise;
        internal int EarningsReportCount;
        internal double ExpectedMargin;
        internal double ExpectedWorkers;
        internal bool ExpectationsInitialized;
        internal int LastBurningLocations;
        internal int LastPowerOutLocations;
        internal int LastWaterOutLocations;
        internal int CurrentBurningLocations;
        internal int CurrentPowerOutLocations;
        internal int CurrentWaterOutLocations;
        internal int LastHighEdShortageLocations;
        internal int LastMaterialShortageLocations;
        internal int LastLowCustomerLocations;
        internal int LastTelecomIssueLocations;
        internal int LastGarbageIssueLocations;
        internal int LastMailIssueLocations;
        internal int LastSickStaffLocations;
        internal int LastLowMoraleLocations;
        internal int CurrentHighEdShortageLocations;
        internal int CurrentMaterialShortageLocations;
        internal int CurrentLowCustomerLocations;
        internal int CurrentTelecomIssueLocations;
        internal int CurrentGarbageIssueLocations;
        internal int CurrentMailIssueLocations;
        internal int CurrentSickStaffLocations;
        internal int CurrentLowMoraleLocations;
        internal int LastOpsNewsSample;
        internal double LastObservedTaxRate;
        internal double CurrentObservedTaxRate;
        internal bool HasObservedTaxSample;
        internal int LastDisruptionEventSample;
        internal double ShortCrowding;
        internal int SqueezeTicks;
        internal int LastSamplePrice;
        internal int RiseStreak;
        internal int LastFireSample = -100;
        internal long RecentOrderPressure;
        internal bool HasDelistingWarning => Status == ListingStatus.Halted && HaltedSamples >= MarketBook.WarningSamples;
        internal bool ExemptFromActiveSlots => HasDelistingWarning && HaltedSamples >= MarketBook.DelistSamples && Shares > 0;
        internal readonly List<PriceBar> History = new List<PriceBar>(MarketBook.HistoryLimit);

        internal void ResetTradingSession()
        {
            Array.Clear(Business, 0, Business.Length);
            BusinessProducts.Clear();
            Status = ListingStatus.AwaitingSnapshot;
            ObserveHalt(HaltReview.AwaitingSample);
            missingProfitSamples = 0;
            Valuation = null;
            EffectiveTaxRate = 0;
            TaxRateInitialized = false;
            ActiveShock = 0;
            PendingJump = 0;
            ShockKind = 0;
            LastEarningsSurprise = 0;
            EarningsReportCount = 0;
            ExpectedMargin = 0;
            ExpectedWorkers = 0;
            ExpectationsInitialized = false;
            LastBurningLocations = 0;
            LastPowerOutLocations = 0;
            LastWaterOutLocations = 0;
            CurrentBurningLocations = 0;
            CurrentPowerOutLocations = 0;
            CurrentWaterOutLocations = 0;
            LastHighEdShortageLocations = 0;
            LastMaterialShortageLocations = 0;
            LastLowCustomerLocations = 0;
            LastTelecomIssueLocations = 0;
            LastGarbageIssueLocations = 0;
            LastMailIssueLocations = 0;
            LastSickStaffLocations = 0;
            LastLowMoraleLocations = 0;
            CurrentHighEdShortageLocations = 0;
            CurrentMaterialShortageLocations = 0;
            CurrentLowCustomerLocations = 0;
            CurrentTelecomIssueLocations = 0;
            CurrentGarbageIssueLocations = 0;
            CurrentMailIssueLocations = 0;
            CurrentSickStaffLocations = 0;
            CurrentLowMoraleLocations = 0;
            LastOpsNewsSample = 0;
            LastObservedTaxRate = 0;
            CurrentObservedTaxRate = 0;
            HasObservedTaxSample = false;
            LastDisruptionEventSample = 0;
            ShortCrowding = 0;
            SqueezeTicks = 0;
            LastSamplePrice = 0;
            RiseStreak = 0;
            LastFireSample = -100;
            RecentOrderPressure = 0;
        }

        internal void ObserveHalt(HaltReview review)
        {
            Review = review;
            bool confirmed = review == HaltReview.ConfirmingAbsence;
            HaltedSamples = confirmed && zeroLocationsConfirmed ? Math.Min(HaltedSamples + 1, MarketBook.DelistSamples) : 0;
            zeroLocationsConfirmed = confirmed;
        }

        internal void Halt()
        {
            Status = ListingStatus.Halted;
            missingProfitSamples = 0;
            QuoteVelocity = 0;
            Valuation = null;
        }

        internal void ApplyValuation(ValuationEstimate? estimate, int? issuePrice = null)
        {
            Valuation = estimate;
            if (!estimate.HasValue)
            {
                // 盘中暂缺数据时继续使用最近一次有效估值。
                if (Active)
                    return;

                missingProfitSamples = Math.Min(missingProfitSamples + 1, ProfitSampleAttempts);
                Status = missingProfitSamples < ProfitSampleAttempts ? ListingStatus.WarmingUp : ListingStatus.ProfitUnavailable;
                return;
            }

            FairPrice = estimate.Value.FairPrice;
            if (History.Count == 0)
                MarkPrice(issuePrice ?? FairPrice);
            else if (!Active && missingProfitSamples > 0)
                OpenAtFairPrice();

            missingProfitSamples = 0;
            Status = ListingStatus.Trading;
        }

        private void OpenAtFairPrice()
        {
            // 有过预热等待的旧股票按有效估值重开，保留原 K 线。
            int partialQuotes = QuoteNumber % MarketBook.QuotesPerBar;
            if (partialQuotes != 0)
                QuoteNumber += MarketBook.QuotesPerBar - partialQuotes;
            AppendBar(new PriceBar(FairPrice, FairPrice));
            Price = FairPrice;
            QuoteVelocity = 0;
            QuoteNumber++;
        }

        internal void MarkPrice(int price)
        {
            if (History.Count == 0 || QuoteNumber % MarketBook.QuotesPerBar == 0)
            {
                AppendBar(new PriceBar(History.Count == 0 ? price : Price, price));
            }
            else
            {
                int last = History.Count - 1;
                PriceBar bar = History[last];
                bar.Record(price);
                History[last] = bar;
            }
            Price = price;
            QuoteNumber++;
        }

        private void AppendBar(PriceBar bar)
        {
            if (History.Count == MarketBook.HistoryLimit)
                History.RemoveAt(0);
            History.Add(bar);
        }
    }

    internal sealed class MarketBook
    {
        internal const int ListingLimit = 60;
        internal const int WarningSamples = 32;
        internal const int DelistSamples = 64;
        internal const int HistoryLimit = 48;
        internal const int QuotesPerBar = 4;
        internal const int MinPrice = ChaosDynamics.MinPrice;
        internal const int MaxPrice = ChaosDynamics.MaxPrice;
        internal const int OrderLimit = 10000;
        internal const int PositionLimit = 1000000;
        internal const int MaxCommissionBasisPoints = 50;
        internal const int DefaultSandboxPool = 100_000;
        internal const int MaxSandboxPool = 10_000_000;
        internal const long CashLimit = 200_000_000_000L;
        private const long LegacyPrincipal = 10_000_000;
        internal const int AliasLimit = 24;
        private const int FormatVersion = 8;

        internal readonly List<Listing> Listings = new List<Listing>(ListingLimit);
        internal long Cash { get; private set; }
        internal bool FundsInitialized { get; private set; }
        private long protectedPrincipal;

        internal void InitializeFunds(bool unlimited, int sandboxPool)
        {
            if (FundsInitialized) return;
            FundsInitialized = true;
            Cash = protectedPrincipal = unlimited
                ? 100L * Math.Min(MaxSandboxPool, Math.Max(0, sandboxPool))
                : 0;
        }

        internal long WithdrawableCash
        {
            get
            {
                // 只按持仓成本抵扣受保护本金，浮盈必须卖出后才能提现。
                long cashReserve = protectedPrincipal;
                foreach (Listing listing in Listings)
                {
                    if (cashReserve == 0) break;
                    cashReserve = Math.Max(0, cashReserve - listing.Cost);
                }
                return Math.Max(0, Cash - cashReserve);
            }
        }

        internal void Reset()
        {
            Cash = protectedPrincipal = 0;
            FundsInitialized = false;
            Listings.Clear();
        }

        internal string PlanTransfer(int amount, bool deposit, int cityCash, int cityLimit, out int nextCityCash, out long nextCash)
        {
            nextCityCash = cityCash;
            nextCash = Cash;
            if (amount <= 0 || amount > cityLimit) return MarketText.Get("请输入有效的整数划转金额。", "Enter a valid whole transfer amount.");
            long cents = 100L * amount;
            if (deposit)
            {
                if (cityCash < amount) return MarketText.Get("市财政余额不足。", "Insufficient city treasury funds.");
                if (Cash > CashLimit - cents) return MarketText.Get("划入金额会超过投资账户现金上限。", "Transfer would exceed the investment account cash cap.");
                nextCityCash -= amount;
                nextCash += cents;
            }
            else
            {
                if (cents > WithdrawableCash) return MarketText.Get("投资账户可划回余额不足。", "Insufficient returnable investment cash.");
                if ((long)cityCash + amount > cityLimit) return MarketText.Get("划回金额会超过市财政余额上限。", "Transfer would exceed the city treasury cash cap.");
                nextCityCash += amount;
                nextCash -= cents;
            }
            return null;
        }

        internal void CommitTransfer(long cash) => Cash = cash;

        internal static decimal MonthlyDividendRate(Listing listing, decimal multiplier, bool highDividendScale = false) =>
            highDividendScale
                ? ChaosDynamics.MonthlyDividendRate(listing.Active, listing.ReportingLocations, listing.Profit, listing.Income, multiplier)
                : ChaosDynamics.StandardMonthlyDividendRate(listing.Active, listing.ReportingLocations, listing.Profit, listing.Income, multiplier);

        internal DividendSettlement PayMonthlyDividends(int month, decimal multiplier, bool highDividendScale = false)
        {
            long room = Math.Max(0, CashLimit - Cash);
            long paid = 0;
            int paidStocks = 0;
            int eligibleStocks = 0;
            bool cashLimited = false;
            foreach (Listing listing in Listings)
            {
                if (listing.Shares <= 0) continue;
                decimal rate = MonthlyDividendRate(listing, multiplier, highDividendScale);
                if (rate <= 0) continue;
                eligibleStocks++;
                long payout = (long)decimal.Floor(listing.Price * rate) * listing.Shares;
                long actual = Math.Min(payout, room - paid);
                if (actual < payout) cashLimited = true;
                if (actual <= 0) continue;
                paid += actual;
                paidStocks++;
            }
            Cash += paid;
            return new DividendSettlement(month, paidStocks, eligibleStocks, paid, cashLimited);
        }

        internal void AssignTicker(Listing listing)
        {
            if (listing.Ticker != 0) return;
            // 号段取首次分配时的主营，之后保留原代码。
            int ticker = ((int)listing.Sector + 1) * 1000 + 1;
            while (Listings.Exists(item => item.Ticker == ticker))
                ticker++;
            listing.Ticker = ticker;
        }

        internal bool TrySetAlias(string id, string value)
        {
            Listing listing = Listings.Find(item => item.Id == id);
            if (listing == null || !TryNormalizeAlias(value, out string alias)) return false;
            listing.Alias = alias;
            return true;
        }

        internal static bool TryNormalizeAlias(string value, out string alias)
        {
            alias = string.Empty;
            if (value == null || value.Length > AliasLimit) return false;
            foreach (char character in value)
            {
                if (char.IsControl(character)) return false;
            }
            alias = value.Trim();
            return true;
        }

        internal string Trade(string id, int quantity, int quotedPrice, bool buy, int commissionBps, int orderLimit = OrderLimit, int? executionPriceOverride = null)
        {
            Listing listing = Listings.Find(item => item.Id == id);
            if (listing == null || !listing.Active)
                return listing?.Status switch
                {
                    ListingStatus.AwaitingSnapshot => MarketText.Get("等待读取企业数据，暂不可交易。", "Waiting for business data. Trading is unavailable."),
                    ListingStatus.WarmingUp => MarketText.Get("利润样本预热中，暂不可交易。", "Profit data is warming up. Trading is unavailable."),
                    ListingStatus.ProfitUnavailable => MarketText.Get("暂无有效利润样本，暂不可交易。", "No valid profit data. Trading is unavailable."),
                    _ => MarketText.Get("这只股票当前暂停交易。", "This stock is halted.")
                };
            if (listing.Price != quotedPrice)
                return MarketText.Get("报价已更新，请核对价格后重新下单。", "The quote changed. Review the new price and try again.");
            if (quantity < 1 || quantity > orderLimit)
                return MarketText.Get($"请输入 1 至 {orderLimit:N0} 股。", $"Enter 1 to {orderLimit:N0} shares.");

            int fillPrice = executionPriceOverride.HasValue
                ? Math.Max(MinPrice, Math.Min(MaxPrice, executionPriceOverride.Value))
                : listing.Price;
            long value = (long)quantity * fillPrice;
            long commission = CommissionFor(value, commissionBps);
            if (buy)
            {
                long debit = value + commission;
                if (debit > Cash || listing.Shares > PositionLimit - quantity)
                    return debit > Cash ? MarketText.Get("含佣金后的可用资金不足。", "Insufficient cash after fees.") : MarketText.Get("超过单只股票的持仓上限。", "Position limit reached for this stock.");
                Cash -= debit;
                listing.Shares += quantity;
                listing.Cost += debit;
            }
            else
            {
                if (quantity > listing.Shares)
                    return MarketText.Get("可卖出的股数不足。", "You do not have enough shares to sell.");
                long proceeds = value - commission;
                if (Cash > CashLimit - proceeds)
                    return MarketText.Get("超过账户余额上限。", "The transaction would exceed the account cash cap.");

                // 按平均成本扣除卖出部分，清仓时同时清掉舍入余数。
                listing.Cost = quantity == listing.Shares ? 0 : listing.Cost - listing.Cost * quantity / listing.Shares;
                listing.Shares -= quantity;
                Cash += proceeds;
                TrimProtectedPrincipal();
            }

            string fillSuffix = fillPrice != listing.Price
                ? MarketText.Get($" · 含滑点均价 ₡{fillPrice / 100m:N2}", $" · Fill ₡{fillPrice / 100m:N2}")
                : string.Empty;
            return MarketText.Get(
                $"{(buy ? "已买入" : "已卖出")} {listing.DisplayName} {quantity:N0} 股{fillSuffix} · 佣金 ₡{commission / 100m:N2}",
                $"{(buy ? "Bought" : "Sold")} {quantity:N0} shares of {listing.DisplayName}{fillSuffix} · Fee ₡{commission / 100m:N2}");
        }

        internal string LiquidateHalted(string id, int shares, int quotedPrice, int recoveryPercent, int commissionBps, out Listing closed)
        {
            closed = null;
            Listing listing = Listings.Find(item => item.Id == id);
            if (listing == null || !listing.HasDelistingWarning || listing.Shares <= 0)
                return MarketText.Get("这笔停牌持仓当前无法清算。", "This halted position cannot be liquidated right now.");
            if (listing.Price <= 0 || listing.Price != quotedPrice || listing.Shares != shares)
                return MarketText.Get("清算报价已变化，请核对后重试。", "The liquidation quote changed. Review it and try again.");

            int liquidationPrice = Math.Max(1, (listing.Price * recoveryPercent + 50) / 100);
            long value = (long)listing.Shares * liquidationPrice;
            long fee = CommissionFor(value, commissionBps);
            long proceeds = value - fee;
            if (proceeds <= 0 || Cash > CashLimit - proceeds)
                return MarketText.Get("清算会超过账户余额上限，未扣减持仓。", "Liquidation would exceed the account cash cap. Your position was kept.");

            Cash += proceeds;
            listing.Shares = 0;
            listing.Cost = 0;
            TrimProtectedPrincipal();
            closed = listing;
            return MarketText.Get($"已清算 {listing.DisplayName} {shares:N0} 股 · 到账 ₡{proceeds / 100m:N2} · 佣金 ₡{fee / 100m:N2}",
                $"Liquidated {shares:N0} shares of {listing.DisplayName} · Credited ₡{proceeds / 100m:N2} · Fee ₡{fee / 100m:N2}");
        }

        // 以整比分金额计算，每次成交独立四舍五入到分。
        internal static long CommissionFor(long value, int commissionBps) =>
            ChaosDynamics.CommissionFor(value, commissionBps);

        private void TrimProtectedPrincipal()
        {
            if (Cash >= protectedPrincipal) return;
            // 已损失的赠送本金不再锁定以后从市财政拨入的资金。
            long gap = protectedPrincipal - Cash;
            foreach (Listing listing in Listings)
            {
                gap -= listing.Cost;
                if (gap <= 0) return;
            }
            protectedPrincipal -= gap;
        }

        internal void Write<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(FormatVersion);
            writer.Write(Cash);
            writer.Write(protectedPrincipal);
            writer.Write(Listings.Count);
            foreach (Listing listing in Listings)
            {
                writer.Write(listing.Id);
                writer.Write(listing.Name);
                writer.Write((int)listing.Sector);
                writer.Write(listing.Price);
                writer.Write(listing.Shares);
                writer.Write(listing.Cost);
                writer.Write(listing.History.Count);
                writer.Write(listing.FairPrice);
                writer.Write(listing.QuoteNumber);
                writer.Write(listing.Locations);
                writer.Write(listing.Workers);
                writer.Write(listing.QuoteVelocity);
                writer.Write(listing.Product);
                AssignTicker(listing);
                writer.Write(listing.Ticker);
                writer.Write(listing.Alias);
                foreach (PriceBar bar in listing.History)
                {
                    writer.Write(bar.Open);
                    writer.Write(bar.High);
                    writer.Write(bar.Low);
                    writer.Write(bar.Close);
                }
            }
        }

        internal void Read<TReader>(TReader reader) where TReader : IReader
        {
            Reset();
            reader.Read(out int version);
            if (version < 1 || version > FormatVersion)
                throw new InvalidOperationException($"不支持的股市存档版本 {version}。");

            reader.Read(out long cash);
            if (version >= 7)
                reader.Read(out protectedPrincipal);
            else
                protectedPrincipal = LegacyPrincipal;
            reader.Read(out int count);
            if (cash < 0 || protectedPrincipal < 0 || protectedPrincipal > 100L * MaxSandboxPool || count < 0 || count > ListingLimit)
                throw new InvalidOperationException("股市存档中的账户数据无效。");

            Cash = cash;
            long maxCostPerShare = MaxPrice + (version >= 8 ? CommissionFor(MaxPrice, MaxCommissionBasisPoints) : 0);
            for (int index = 0; index < count; index++)
            {
                reader.Read(out string id);
                reader.Read(out string name);
                reader.Read(out int sector);
                reader.Read(out int price);
                reader.Read(out int shares);
                reader.Read(out long cost);
                reader.Read(out int historyCount);
                if (string.IsNullOrEmpty(id) || Listings.Exists(item => item.Id == id) ||
                    sector < (int)Sector.Manufacturing || sector > (int)Sector.Fishing || !ValidPrice(price) ||
                    shares < 0 || shares > PositionLimit || cost < 0 || cost > shares * maxCostPerShare ||
                    historyCount < 0 || historyCount > HistoryLimit)
                    throw new InvalidOperationException("股市存档中的股票数据无效。");

                var listing = new Listing { Id = id, Name = name, Sector = (Sector)sector, Price = price, Shares = shares, Cost = cost };
                if (version == 1)
                {
                    // 旧存档只有收盘点，保留原价并以相邻报价作为蜡烛的开收盘。
                    listing.FairPrice = price;
                    listing.QuoteNumber = historyCount * QuotesPerBar;
                }
                else
                {
                    reader.Read(out listing.FairPrice);
                    reader.Read(out listing.QuoteNumber);
                    if (!ValidPrice(listing.FairPrice) || listing.QuoteNumber < historyCount)
                        throw new InvalidOperationException("股市存档中的报价计数无效。");

                    if (version >= 3)
                    {
                        // 保存最近一次企业规模，重载后可延续环比计算。
                        reader.Read(out listing.Locations);
                        reader.Read(out listing.Workers);
                        if (listing.Locations < 0 || listing.Workers < 0)
                            throw new InvalidOperationException("股市存档中的企业规模无效。");
                    }

                    if (version >= 4)
                    {
                        reader.Read(out listing.QuoteVelocity);
                        if (double.IsNaN(listing.QuoteVelocity) || Math.Abs(listing.QuoteVelocity) > QuotePricing.JumpMaxMove)
                            throw new InvalidOperationException("股市存档中的报价速度无效。");
                    }
                    if (version >= 5)
                    {
                        reader.Read(out string product);
                        if (product == null || product.Length > 64)
                            throw new InvalidOperationException("股市存档中的产品分类无效。");
                        listing.Product = product;
                    }
                    if (version >= 6)
                    {
                        reader.Read(out listing.Ticker);
                        reader.Read(out listing.Alias);
                        if (listing.Ticker < 1001 || listing.Ticker > 5099 || listing.Ticker % 1000 < 1 || listing.Ticker % 1000 > 99 ||
                            Listings.Exists(item => item.Ticker == listing.Ticker) || listing.Alias == null || listing.Alias.Length > AliasLimit)
                            throw new InvalidOperationException("股市存档中的股票代码或别名无效。");
                    }
                }

                for (int point = 0; point < historyCount; point++)
                {
                    PriceBar bar;
                    if (version == 1)
                    {
                        reader.Read(out int close);
                        bar = new PriceBar(point == 0 ? close : listing.History[point - 1].Close, close);
                    }
                    else
                    {
                        reader.Read(out int open);
                        reader.Read(out int high);
                        reader.Read(out int low);
                        reader.Read(out int close);
                        bar = new PriceBar { Open = open, High = high, Low = low, Close = close };
                    }

                    if (!ValidPrice(bar.Low) || !ValidPrice(bar.High) || bar.Low > Math.Min(bar.Open, bar.Close) ||
                        bar.High < Math.Max(bar.Open, bar.Close))
                        throw new InvalidOperationException("股市存档中的历史价格无效。");
                    listing.History.Add(bar);
                }
                AssignTicker(listing);
                Listings.Add(listing);
            }
            FundsInitialized = true;
            TrimProtectedPrincipal();
        }

        private static bool ValidPrice(int price) => price >= MinPrice && price <= MaxPrice;
    }
}
