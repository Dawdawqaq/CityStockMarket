using System;
using System.Collections.Generic;
using System.Globalization;
using Colossal.Entities;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Economy;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace CityStockMarket
{
    public sealed partial class StockMarketSystem
    {
        private const int ResidentSampleBudget = 96;
        private ChaosSaveSystem chaosSave;
        private readonly List<Entity> closedResidentAccounts = new List<Entity>();
        private readonly HashSet<Entity> residentContributedThisMonth = new HashSet<Entity>();
        private readonly int[] sectorLastTaxSample = new int[5];
        private readonly int[] sectorLastTaxDir = new int[5];
        private readonly long[] sectorRecentBullNotional = new long[5];
        private readonly long[] sectorRecentBearNotional = new long[5];
        private readonly int[] sectorLastBullSample = new int[5];
        private readonly int[] sectorLastBearSample = new int[5];
        private EntityQuery residentQuery;
        private bool chaosConflict;
        private int residentContributedMonth;
        private int residentChunk;
        private int residentOffset;
        private int residentChatterCursor;
        private int sampleCounter;
        private int forcedLiquidationsThisSample;
        private long residentPoolLostThisSample;
        private double policyBoostThisSample;
        private int lastObservedResidentForfeitures;
        private int lastObservedResidentRedemptions;
        private long lastObservedResidentRedeemedCents;
        private string riskNotice = string.Empty;
        private string turnaroundChatterBrand = string.Empty;
        private int stabilizationCooldownSamples;
        private object residentSettlement;

        private Dictionary<int, RiskPosition> riskPositions => chaosSave.RiskPositions;
        private ResidentFund residentFund => chaosSave.ResidentFund;
        private Dictionary<Entity, long> residentAccounts => chaosSave.ResidentAccounts;
        private HashSet<int> issuedTickers => chaosSave.IssuedTickers;
        private MarketSentimentState sentiment => chaosSave.Sentiment;
        private RegulatoryState regulatory => chaosSave.Regulatory;
        private long pendingPlayerCredit
        {
            get => chaosSave.PendingPlayerCredit;
            set => chaosSave.PendingPlayerCredit = value;
        }
        private bool residentsInvesting
        {
            get => chaosSave.ResidentsInvesting;
            set => chaosSave.ResidentsInvesting = value;
        }
        private int issueMonth
        {
            get => chaosSave.IssueMonth;
            set => chaosSave.IssueMonth = value;
        }

        internal bool ChaosAvailable => cityReady && !chaosConflict;
        internal bool IsFiniteCityMoney => TryReadCityMoney(out var money) && !money.m_Unlimited;
        internal bool IsRegulationActive => Settings.Rules.MarketRegulation && IsFiniteCityMoney;
        private bool HasRiskPosition(Listing listing) => riskPositions.ContainsKey(listing.Ticker);

        private void CreateChaosQueries()
        {
            residentQuery = GetEntityQuery(ComponentType.ReadOnly<Household>(), ComponentType.ReadOnly<HouseholdCitizen>(),
                ComponentType.ReadOnly<PropertyRenter>(), ComponentType.ReadOnly<Resources>(),
                ComponentType.Exclude<MovingAway>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
        }

        private void ResetChaosRuntime()
        {
            residentContributedThisMonth.Clear();
            Array.Clear(sectorLastTaxSample, 0, sectorLastTaxSample.Length);
            Array.Clear(sectorLastTaxDir, 0, sectorLastTaxDir.Length);
            Array.Clear(sectorRecentBullNotional, 0, sectorRecentBullNotional.Length);
            Array.Clear(sectorRecentBearNotional, 0, sectorRecentBearNotional.Length);
            Array.Clear(sectorLastBullSample, 0, sectorLastBullSample.Length);
            Array.Clear(sectorLastBearSample, 0, sectorLastBearSample.Length);
            residentContributedMonth = 0;
            residentChunk = residentOffset = 0;
            residentChatterCursor = 0;
            sampleCounter = 0;
            forcedLiquidationsThisSample = 0;
            residentPoolLostThisSample = 0;
            policyBoostThisSample = 0.0;
            lastObservedResidentForfeitures = 0;
            lastObservedResidentRedemptions = 0;
            lastObservedResidentRedeemedCents = 0;
            riskNotice = string.Empty;
            turnaroundChatterBrand = string.Empty;
            stabilizationCooldownSamples = 0;
            residentSettlement = null;
        }

        private void ValidateChaosLedgerAgainstBook()
        {
            if (chaosSave.LoadFailed)
                return;
            if (riskPositions.Count > Book.Listings.Count)
            {
                chaosSave.MarkLoadFailed();
                Mod.Log.Error("金融账本中的风险仓位数量与上市账本不匹配，已停止金融结算。");
                return;
            }
            foreach (int ticker in riskPositions.Keys)
            {
                if (!Book.Listings.Exists(listing => listing.Ticker == ticker))
                {
                    chaosSave.MarkLoadFailed();
                    Mod.Log.Error($"金融账本引用了不存在的股票代码 {ticker}，已停止金融结算。");
                    return;
                }
            }
        }

        internal int SamplesUntilEarnings(int ticker) => ChaosDynamics.SamplesUntilEarnings(ticker, sampleCounter);

        internal object ReadRegulatory() => new
        {
            enabled = IsRegulationActive,
            scrutiny = Math.Round(regulatory.Scrutiny, 1),
            inquiryActive = regulatory.InquiryActive,
            pendingFine = regulatory.PendingFineCents,
            defyFine = (regulatory.PendingFineCents + 1L) / 2L,
            sector = regulatory.TriggerSector
        };

        internal string ExecuteSpotTrade(string id, int quantity, int quotedPrice, bool buy, int commissionBps)
        {
            if (buy && regulatory.InquiryActive)
            {
                return MarketText.Get(
                    "监管问询尚未处理，暂不能新开买单（卖出不受限制）。请先处理顶部通告。",
                    "A regulatory inquiry is active. Resolve the top notice before opening new buys (selling remains open).");
            }

            bool applyRegulation = IsRegulationActive;
            long cashBefore = Book.Cash;
            double slippage = 0.0;
            int? fillPrice = null;
            long rawNotional = 0L;
            if (listedById.TryGetValue(id, out Listing listing) && listing.Active &&
                listing.Price == quotedPrice && quantity >= 1 && quantity <= CurrentStageRules.SpotOrderLimit)
            {
                rawNotional = (long)quantity * quotedPrice;
                if (applyRegulation)
                {
                    long sameDirPressure = (buy && listing.RecentOrderPressure > 0)
                        ? listing.RecentOrderPressure
                        : (!buy && listing.RecentOrderPressure < 0) ? -listing.RecentOrderPressure : 0L;
                    slippage = ChaosDynamics.ComputeOrderSlippageRate(
                        rawNotional, listing.Workers, CurrentStageRules.IssueCap, sameDirPressure);
                    if (slippage > 0.0)
                        fillPrice = ChaosDynamics.ApplyOrderSlippagePrice(quotedPrice, buy, slippage);
                }
            }

            string receipt = Book.Trade(id, quantity, quotedPrice, buy, commissionBps, CurrentStageRules.SpotOrderLimit, fillPrice);
            bool executed = buy ? Book.Cash < cashBefore : Book.Cash > cashBefore;
            if (executed && listing != null && applyRegulation)
            {
                if (buy)
                    RecordMayorSectorTrade(listing.Sector, true, rawNotional);

                long deltaPressure = buy ? rawNotional : -rawNotional;
                listing.RecentOrderPressure = (long)ChaosDynamics.Clamp(
                    listing.RecentOrderPressure + deltaPressure, -50_000_000_000.0, 50_000_000_000.0);
                if (slippage > 0.0)
                {
                    double impact = ChaosDynamics.WhalePriceImpactRate(slippage);
                    int nextPrice = (int)ChaosDynamics.Clamp(
                        Math.Round(listing.Price * (buy ? 1.0 + impact : 1.0 - impact)),
                        MarketBook.MinPrice, MarketBook.MaxPrice);
                    if (nextPrice != listing.Price)
                        listing.MarkPrice(nextPrice);
                    listing.ActiveShock = ChaosDynamics.Clamp(
                        listing.ActiveShock + (buy ? impact * 0.5 : -impact * 0.5), -0.22, 0.24);
                    if (slippage >= 0.015)
                    {
                        string amountText = (rawNotional / 100m).ToString("N0", CultureInfo.InvariantCulture);
                        News.PublishPolicy(listing.Id, buy
                            ? MarketText.Get($"【巨鲸扫货】一笔 ₡{amountText} 大单扫穿 {listing.DisplayName} 卖盘，股价盘中急拉",
                                $"Whale sweep · A ₡{amountText} block order swept {listing.DisplayName}'s ask, lifting the quote.")
                            : MarketText.Get($"【大单砸盘】{listing.DisplayName} 遭一笔 ₡{amountText} 抛单砸盘，盘口承压走低",
                                $"Block dump · A ₡{amountText} sell order hit {listing.DisplayName}'s bid, weighing on shares."));
                    }
                }
            }
            return receipt;
        }

        private long AccountEquityCents()
        {
            long equity = Book.Cash;
            foreach (Listing listing in Book.Listings)
            {
                if (listing.Shares > 0)
                    equity += (long)listing.Shares * listing.Price;
                if (riskPositions.TryGetValue(listing.Ticker, out var rp))
                    equity += rp.Close(RiskClosingPrice(listing, rp), Settings.Rules.CommissionBps).PlayerCredit;
            }
            return equity;
        }

        private void RecordMayorSectorTrade(Sector sector, bool bullish, long notionalCents)
        {
            if (!IsRegulationActive)
                return;
            int idx = (int)sector;
            if (idx < 0 || idx >= sectorLastTaxSample.Length || notionalCents <= 0)
                return;

            if (bullish)
            {
                if (sampleCounter - sectorLastBullSample[idx] > 4) sectorRecentBullNotional[idx] = 0L;
                sectorRecentBullNotional[idx] += notionalCents;
                sectorLastBullSample[idx] = sampleCounter;
            }
            else
            {
                if (sampleCounter - sectorLastBearSample[idx] > 4) sectorRecentBearNotional[idx] = 0L;
                sectorRecentBearNotional[idx] += notionalCents;
                sectorLastBearSample[idx] = sampleCounter;
            }

            if (sectorLastTaxSample[idx] <= 0 || sampleCounter - sectorLastTaxSample[idx] > 4)
                return;

            long threshold = ChaosDynamics.HeavyTradeThresholdCents(CurrentStageRules.IssueCap);
            if (bullish && sectorLastTaxDir[idx] < 0 && sectorRecentBullNotional[idx] >= threshold)
            {
                sectorRecentBullNotional[idx] = 0L;
                TriggerInquiryIfNeeded(32.0, idx);
            }
            else if (!bullish && sectorLastTaxDir[idx] > 0 && sectorRecentBearNotional[idx] >= threshold)
            {
                sectorRecentBearNotional[idx] = 0L;
                TriggerInquiryIfNeeded(32.0, idx);
            }
        }

        private bool TriggerInquiryIfNeeded(double delta, int sectorIndex)
        {
            if (!regulatory.AddScrutiny(delta, sectorIndex, MarketStage, AccountEquityCents()))
                return false;

            News.PublishEvent("regulatory/inquiry", null,
                MarketText.Get("【监管问询】交易所监管函直指市政厅：调税前后大额同向成交涉嫌内幕交易，已暂停新开买仓！",
                    "Regulatory alert · Watchdogs hit City Hall with an inquiry over heavy trades around tax changes—new buys paused!"),
                98, true, MarketNews.KindAlert);
            Revision++;
            return true;
        }

        private string ResolveRegulatoryInquiry(bool defy)
        {
            if (!regulatory.InquiryActive)
                return MarketText.Get("当前没有待处理的监管问询。", "There is no active regulatory inquiry.");

            regulatory.Resolve(defy, out long fineDue);
            long paidAccount = Math.Min(Book.Cash, fineDue);
            if (paidAccount > 0)
                Book.CommitTransfer(Book.Cash - paidAccount);

            long remainingCents = fineDue - paidAccount;
            long paidCityCents = 0L;
            if (remainingCents > 0 && TryReadCityMoney(out var money) && !money.m_Unlimited && money.money > 0)
            {
                int dueWhole = (int)Math.Min(int.MaxValue, (remainingCents + 99L) / 100L);
                int takenWhole = Math.Min(money.money, dueWhole);
                if (takenWhole > 0)
                {
                    money.Subtract(takenWhole);
                    EntityManager.SetComponentData(citySystem.City, money);
                    paidCityCents = 100L * takenWhole;
                }
            }

            long totalPaid = paidAccount + paidCityCents;
            if (defy)
            {
                sentiment.ApplyImmediateImpulse(-9.0, -3.5, SentimentDriver.Scrutiny);
                News.PublishPolicy("regulatory/defy",
                    MarketText.Get($"【舆论风暴】市长召开记者会坚称重仓调税“纯属巧合”，缴交减半罚款 ₡{totalPaid / 100m:N2}，全城热议不断",
                        $"Press storm · Mayor insists pre-tax trades were 'pure coincidence'; paid ₡{totalPaid / 100m:N2} half-fine amid public uproar."));
                if (TryPickResidentSpeaker(out Entity speaker, out string speakerName))
                {
                    News.PublishResidentChatter("regulatory-defy", string.Empty, speakerName, speaker,
                        MarketText.Get("市长在镜头前一本正经说重仓赶上调税「纯属巧合」，我笑得早饭差点喷手机屏幕上！",
                            "The mayor kept a straight face calling pre-tax trades a 'pure coincidence' on live TV—even the diner broke out laughing!"),
                        95, true);
                }
            }
            else
            {
                sentiment.ApplyImmediateImpulse(-3.0, -1.0, SentimentDriver.Scrutiny);
                News.PublishPolicy("regulatory/settle",
                    MarketText.Get($"【合规结案】市政厅低调缴纳监管罚款 ₡{totalPaid / 100m:N2}，交易所买盘限制随即解除",
                        $"Inquiry settled · City Hall quietly paid the ₡{totalPaid / 100m:N2} fine; buying restrictions lifted."));
            }

            Revision++;
            return MarketText.Get(
                $"{(defy ? "发布会硬刚完成" : "已低调认罚结案")} · 实缴 ₡{totalPaid / 100m:N2}，交易权限已恢复。",
                $"{(defy ? "Press statement issued" : "Inquiry settled")} · Paid ₡{totalPaid / 100m:N2}; trading unlocked.");
        }

        internal void RecordPolicySentimentBoost(double sampleDrive, double immediateScoreDelta = 0.0)
        {
            policyBoostThisSample = Math.Min(4.5, policyBoostThisSample + Math.Max(0.0, sampleDrive));
            if (immediateScoreDelta > 0.0)
                sentiment.ApplyImmediateImpulse(immediateScoreDelta, immediateScoreDelta * 0.4, SentimentDriver.PolicyBoost);
        }

        internal object ReadSentiment()
        {
            int stage = MarketStage;
            var next = ChaosDynamics.NextStageTarget(stage);
            bool finite = TryReadCityMoney(out var cityMoney) && !cityMoney.m_Unlimited;
            long stabilizeCost = ChaosDynamics.StabilizationCostCents(stage);
            double effectiveFairMultiplier = sentiment.EffectiveFairValueMultiplier(Settings.Rules.MarketRegulation);
            return new
            {
                score = Math.Round(sentiment.Score, 1),
                band = sentiment.Band,
                driver = (int)sentiment.PrimaryDriver,
                drivers = sentiment.ReadActiveDrivers(),
                momentum = Math.Round(sentiment.Momentum, 2),
                fairMultiplier = Math.Round(effectiveFairMultiplier, 3),
                stage,
                stagePop = CityPopulation,
                nextPop = next.Population,
                nextWorkers = next.Workers,
                nextListed = next.Listed,
                finite,
                stabilizeCost,
                stabilizeCooldown = stabilizationCooldownSamples,
                canStabilize = finite && stage >= 1 && sentiment.Score < 65.0 &&
                    stabilizationCooldownSamples == 0 && (long)cityMoney.money * 100L >= stabilizeCost
            };
        }

        private string StabilizeMarketWithTreasury()
        {
            if (!TryReadCityMoney(out var cityMoney) || cityMoney.m_Unlimited)
                return MarketText.Get("平准托市需要普通资金档。", "Market stabilization requires a finite-money save.");
            int stage = MarketStage;
            if (stage < 1)
                return MarketText.Get("建基期尚未开启股市，暂无法托市。", "Wait for the emerging market baseline before intervening.");
            if (stabilizationCooldownSamples > 0)
                return MarketText.Get($"平准托市冷却中，剩余 {stabilizationCooldownSamples} 轮。", $"Stabilization is on cooldown ({stabilizationCooldownSamples} samples left).");
            if (sentiment.Score >= 65.0)
                return MarketText.Get("当前市场情绪已处于 65 以上，无需政府托市。", "Market sentiment is already 65 or higher; no intervention needed.");

            long costCents = ChaosDynamics.StabilizationCostCents(stage);
            int costWhole = (int)Math.Min(int.MaxValue, costCents / 100L);
            if (cityMoney.money < costWhole)
                return MarketText.Get($"市财政余额不足（需要 ₡{costWhole:N0}）。", $"Insufficient city treasury funds (requires ₡{costWhole:N0}).");

            cityMoney.Subtract(costWhole);
            EntityManager.SetComponentData(citySystem.City, cityMoney);

            double nextScore = ChaosDynamics.StabilizedSentimentScore(sentiment.Score);
            sentiment.ApplyImmediateImpulse(Math.Max(0.0, nextScore - sentiment.Score), 3.0, SentimentDriver.PolicyBoost);
            foreach (Listing listing in Book.Listings)
            {
                if (!listing.Active) continue;
                if (listing.ActiveShock < 0.03)
                    listing.ActiveShock = Math.Min(0.03, listing.ActiveShock + 0.04);
            }
            stabilizationCooldownSamples = 16;

            News.PublishEvent("policy/stabilize", null,
                MarketText.Get($"【平准入场】市财政豪掷 ₡{costWhole:N0} 护盘维稳，大盘恐慌情绪迅速降温",
                    $"Stabilization · City Hall deployed ₡{costWhole:N0} to backstop the exchange, calming market panic."),
                96, true, MarketNews.KindAlert);
            if (TryPickResidentSpeaker(out Entity speaker, out string speakerName))
            {
                News.PublishResidentChatter("policy-stabilize", string.Empty, speakerName, speaker,
                    MarketText.Get($"市政厅真掏 ₡{costWhole:N0} 出来兜底护盘了！散户群里全在喊“国家队进场”，我也跟着抄一笔！",
                        $"City Hall actually dropped ₡{costWhole:N0} to backstop the tape! Everyone on the desk is piling in on the dip!"),
                    94, true);
            }
            Revision++;
            return MarketText.Get($"已动用市财政 ₡{costWhole:N0} 完成托市，市场情绪回升至 {Math.Round(sentiment.Score)}。",
                $"Deployed ₡{costWhole:N0} from city treasury; market sentiment lifted to {Math.Round(sentiment.Score)}.");
        }

        internal object ReadChaos()
        {
            var stageRules = CurrentStageRules;
            var positions = new List<object>(riskPositions.Count);
            long loans = 0;
            foreach (Listing listing in Book.Listings)
            {
                if (!riskPositions.TryGetValue(listing.Ticker, out var position)) continue;
                var settlement = position.Close(RiskClosingPrice(listing, position), Settings.Rules.CommissionBps);
                loans += position.Loan;
                positions.Add(new
                {
                    ticker = listing.Ticker, shares = position.Shares, isShort = position.Short,
                    entry = position.EntryPrice, debt = position.Loan, escrow = position.Escrow,
                    openingDebit = position.OpeningDebit,
                    equity = settlement.PlayerCredit, pnl = settlement.PlayerCredit - position.OpeningDebit,
                    canClose = listing.Active || listing.HaltedSamples >= MarketBook.DelistSamples
                });
            }

            return new
            {
                ready = ChaosAvailable && reportedSnapshot,
                finite = TryReadCityMoney(out var money) && !money.m_Unlimited,
                available = Book.WithdrawableCash, pendingCredit = pendingPlayerCredit,
                cash = residentFund.Cash, loans, accounts = residentAccounts.Count,
                forfeited = residentFund.Redemption(residentFund.ForfeitedUnits) * 100L,
                investing = residentsInvesting, notice = riskNotice, positions, residentSettlement,
                stage = stageRules.Stage,
                shareLimit = stageRules.RiskShareLimit, issueCap = stageRules.IssueCap,
                capitalLimit = stageRules.ResidentCapitalLimit,
                reserve = stageRules.ResidentReserve,
                maxContribution = stageRules.ResidentMaxContribution,
                contributionPercent = stageRules.ResidentPercent,
                insolvent = residentFund.TotalUnits > 0 && residentFund.Cash + loans == 0,
                issuedTickers = issueMonth == sampleMonth && issuedTickers.Count > 0 ? new List<int>(issuedTickers) : (object)Array.Empty<int>()
            };
        }

        internal string ChaosOrder(FinanceAction action, string id, int quantity, int quote, List<(ReliefRecipient Recipient, int Amount)> issuePlan)
        {
            if (!ChaosAvailable || !reportedSnapshot)
                return MarketText.Get("市场尚未就绪。", "The exchange is not ready.");
            if (action == FinanceAction.SettleInquiry || action == FinanceAction.DefyInquiry)
                return ResolveRegulatoryInquiry(action == FinanceAction.DefyInquiry);
            if (action == FinanceAction.StabilizeMarket)
                return StabilizeMarketWithTreasury();
            if (!TryReadCityMoney(out var money) || money.m_Unlimited)
                return MarketText.Get("杠杆交易、企业增发与居民资金池需要普通资金档。", "Margin trading, share issues, and the resident fund require a finite-money save.");

            if (action == FinanceAction.EnableResidents)
            {
                residentsInvesting = true;
                Revision++;
                return MarketText.Get("居民资金池已开放。将在后续经营采样中募集。", "Resident fund enabled. Contributions begin with subsequent samples.");
            }
            if (action == FinanceAction.RedeemResidents)
            {
                residentsInvesting = false;
                Revision++;
                return MarketText.Get("已停止募集。融资归还后，符合条件的本地家庭将分批赎回。", "Contributions stopped. Eligible local households redeem in batches once loans are settled.");
            }

            if (string.IsNullOrEmpty(id) || !listedById.TryGetValue(id, out Listing listing))
                return MarketText.Get("找不到该股票。", "The stock could not be found.");
            if (quote != listing.Price || !IsChaosQuote(quote))
                return MarketText.Get("报价已变化或不可用，请核对后重试。", "The quote changed or is unavailable. Review it before retrying.");

            if (action == FinanceAction.Close)
            {
                if (!riskPositions.TryGetValue(listing.Ticker, out var position))
                    return MarketText.Get("这里没有融资或空头仓位。", "There is no margin or short position for this stock.");
                if (!listing.Active && listing.HaltedSamples < MarketBook.DelistSamples)
                    return MarketText.Get("停牌仓位暂冻结，等复牌或停牌清算。", "The position is frozen until trading resumes or it qualifies for liquidation.");
                return CloseRiskPosition(listing, position, false);
            }
            if (!listing.Active)
                return MarketText.Get("该股票当前无法交易。", "This stock is unavailable for trading.");
            if (action == FinanceAction.Subscribe)
                return SubscribeToIssue(listing, quantity, issuePlan);
            if (action != FinanceAction.Margin && action != FinanceAction.Short)
                return MarketText.Get("无效交易。", "Invalid market order.");
            if (regulatory.InquiryActive)
            {
                return MarketText.Get(
                    "监管问询尚未处理，暂不能新开杠杆或做空仓位（平仓不受限制）。请先处理顶部通告。",
                    "A regulatory inquiry is active. Resolve the top notice before opening new margin or short positions (closing remains open).");
            }

            int shareLimit = CurrentStageRules.RiskShareLimit;
            if (quantity < 1 || quantity > shareLimit)
                return MarketText.Get($"请输入 1 至 {shareLimit:N0} 股。", $"Enter 1 to {shareLimit:N0} shares.");
            if (pendingPlayerCredit > 0)
                return MarketText.Get("请先为待到账的平仓款腾出余额。", "Clear some account headroom for pending settlements first.");
            if (HasRiskPosition(listing))
                return MarketText.Get("请先结清这只股票已有的融资或做空仓位。", "Close the existing margin or short position for this stock first.");

            long notional = (long)quantity * quote;
            var opened = new RiskPosition(quantity, quote, MarketBook.CommissionFor(notional, Settings.Rules.CommissionBps),
                action == FinanceAction.Short);
            if (opened.OpeningDebit > Book.WithdrawableCash)
                return MarketText.Get("可用保证金不足以支付自付款和佣金。", "Eligible cash is insufficient for the margin and commission.");
            if (opened.Loan > residentFund.Cash || (opened.Loan > 0 && !residentsInvesting))
                return MarketText.Get("居民资金池未开放，或池内可贷现金不足。", "The resident fund is closed to new loans or has insufficient liquidity.");

            riskPositions.Add(listing.Ticker, opened);
            residentFund.Lend(opened.Loan);
            Book.CommitTransfer(Book.Cash - opened.OpeningDebit);
            if (IsRegulationActive)
                RecordMayorSectorTrade(listing.Sector, !opened.Short, notional);
            Revision++;
            return opened.Short
                ? MarketText.Get($"已做空 {listing.DisplayName} {quantity:N0} 股，锁定保证金及佣金 ₡{opened.OpeningDebit / 100m:N2}。",
                    $"Opened short {quantity:N0} shares of {listing.DisplayName}; ₡{opened.OpeningDebit / 100m:N2} locked.")
                : MarketText.Get($"已融资买入 {listing.DisplayName} {quantity:N0} 股，自付 ₡{opened.OpeningDebit / 100m:N2}，借入 ₡{opened.Loan / 100m:N2}。",
                    $"Bought {quantity:N0} shares of {listing.DisplayName} on margin; ₡{opened.OpeningDebit / 100m:N2} paid, ₡{opened.Loan / 100m:N2} borrowed.");
        }

        private static bool IsChaosQuote(int price) => price >= MarketBook.MinPrice && price <= MarketBook.MaxPrice;

        private int RiskClosingPrice(Listing listing, RiskPosition position) => listing.Active || position.Short ? listing.Price :
            Math.Max(1, (listing.Price * Settings.Rules.RecoveryPercent + 50) / 100);

        private string CloseRiskPosition(Listing listing, RiskPosition position, bool forced)
        {
            var settlement = position.Close(RiskClosingPrice(listing, position), Settings.Rules.CommissionBps);
            long credited = Math.Min(settlement.PlayerCredit, MarketBook.CashLimit - Book.Cash);
            long deferred = settlement.PlayerCredit - credited;
            riskPositions.Remove(listing.Ticker);
            long otherLoans = 0;
            foreach (var remaining in riskPositions.Values) otherLoans += remaining.Loan;
            residentFund.Collect(Math.Min(settlement.Repayment, ResidentFund.CapitalLimit - residentFund.Cash - otherLoans));
            Book.CommitTransfer(Book.Cash + credited);
            pendingPlayerCredit += deferred;

            if (forced)
            {
                forcedLiquidationsThisSample++;
                sentiment.ApplyImmediateImpulse(-3.5, -2.0, SentimentDriver.Liquidation);
            }
            if (settlement.Loss > 0 && !position.Short)
                residentPoolLostThisSample += settlement.Loss;

            string text = forced
                ? MarketText.Get($"强制结算 {listing.DisplayName} · 到账 ₡{credited / 100m:N2}。",
                    $"Forced settlement for {listing.DisplayName} · ₡{credited / 100m:N2} credited.")
                : MarketText.Get($"已结清 {listing.DisplayName} · 到账 ₡{credited / 100m:N2}。",
                    $"Closed {listing.DisplayName} · ₡{credited / 100m:N2} credited.");
            if (deferred > 0)
                text += MarketText.Get($" 余额触顶，另有 ₡{deferred / 100m:N2} 待到账。", $" Cash cap reached; ₡{deferred / 100m:N2} remains pending.");
            if (settlement.Loss > 0)
                text += position.Short
                    ? MarketText.Get($" 模拟券商承担差额 ₡{settlement.Loss / 100m:N2}。", $" The simulated broker absorbed ₡{settlement.Loss / 100m:N2}.")
                    : MarketText.Get($" 居民资金池损失本金 ₡{settlement.Loss / 100m:N2}。", $" The resident fund lost ₡{settlement.Loss / 100m:N2} in principal.");
            riskNotice = text;
            Revision++;
            return text;
        }

        private void CheckRiskPositions()
        {
            if (pendingPlayerCredit > 0 && Book.Cash < MarketBook.CashLimit)
            {
                long credited = Math.Min(pendingPlayerCredit, MarketBook.CashLimit - Book.Cash);
                pendingPlayerCredit -= credited;
                Book.CommitTransfer(Book.Cash + credited);
                Revision++;
            }
            if (riskPositions.Count == 0) return;
            foreach (Listing listing in Book.Listings)
            {
                if (!riskPositions.TryGetValue(listing.Ticker, out RiskPosition position) || !IsChaosQuote(listing.Price))
                    continue;
                if (listing.Active ? position.NeedsLiquidation(listing.Price, Settings.Rules.CommissionBps)
                    : listing.HaltedSamples >= MarketBook.DelistSamples)
                    CloseRiskPosition(listing, position, true);
            }
        }

        private int CurrentIssueLimit => CurrentStageRules.IssueCap;

        private int IssueBranchCapacity(ReliefRecipient recipient, out int cash)
        {
            cash = 0;
            if (!IsOperating(recipient) || !TryReadWalletCash(recipient.Company, true, out _, out _, out cash))
                return 0;
            var workforce = ReadReliefWorkforce(recipient.Company);
            int jobs = CashRelief.EffectiveJobs(workforce.Capacity, workforce.Workers);
            int branchCap = CashRelief.BranchLimit(jobs, CurrentStageRules.ReliefPerSeat, CurrentIssueLimit);
            return CashRelief.ReceiptCapacity(cash, branchCap);
        }

        private string ReadSubscriptionAmount(Listing listing, int quantity, out int amount)
        {
            amount = 0;
            int shareLimit = CurrentStageRules.RiskShareLimit;
            if (quantity < 1 || quantity > shareLimit || listing.Shares > MarketBook.PositionLimit - quantity)
                return MarketText.Get("增发股数超出本次认购或持仓上限。", "The subscription exceeds the order or position limit.");
            if (sampleMonth <= 0 || issueMonth > sampleMonth || (issueMonth == sampleMonth && issuedTickers.Contains(listing.Ticker)))
                return MarketText.Get("每只股票每个游戏月仅开放一次增发认购。", "Each stock allows one issue subscription per game month.");

            // 原版钱包只收整元。持仓成本和企业现金使用同一个成交额。
            amount = quantity * ((listing.Price + 50) / 100);
            int limit = CurrentIssueLimit;
            return amount > limit || 100L * amount > Book.WithdrawableCash
                ? MarketText.Get($"认购超过可划回现金或单次额度 ₡{limit:N0}。", $"The subscription exceeds returnable funds or the ₡{limit:N0} order limit.")
                : string.Empty;
        }

        internal string QuoteIssue(string id, int quantity, int quote, out List<(ReliefRecipient Recipient, int Amount)> plan, out string target)
        {
            plan = null;
            target = string.Empty;
            if (!ChaosAvailable || !reportedSnapshot || !TryReadCityMoney(out var money) || money.m_Unlimited ||
                string.IsNullOrEmpty(id) || !listedById.TryGetValue(id, out Listing listing) ||
                !listing.Active || quote != listing.Price || !IsChaosQuote(quote))
                return MarketText.Get("股票或报价不可用，请重新核对。", "The stock or quote is unavailable. Check it and try again.");

            string problem = ReadSubscriptionAmount(listing, quantity, out int amount);
            if (problem.Length != 0) return problem;
            if (branchSites.TryGetValue(listing.Id, out var sites) &&
                prefabs.TryGetPrefab(new PrefabID(nameof(BrandPrefab), id), out PrefabBase prefab) &&
                prefab is BrandPrefab && prefabs.TryGetEntity(prefab, out Entity brand))
            {
                var eligible = new List<(ReliefRecipient Recipient, int Capacity, string Name)>();
                foreach (var site in sites)
                {
                    if (!CanPayAt(site.Building) || !EntityManager.TryGetBuffer(site.Building, true, out DynamicBuffer<Renter> tenants))
                        continue;
                    foreach (Renter tenant in tenants)
                    {
                        var candidate = new ReliefRecipient(tenant.m_Renter, site.Building, brand, reliefSession);
                        int cap = IssueBranchCapacity(candidate, out _);
                        if (cap <= 0)
                            continue;
                        string branchName = names.GetRenderedLabelName(candidate.Property);
                        if (string.IsNullOrWhiteSpace(branchName)) branchName = listing.DisplayName;
                        eligible.Add((candidate, cap, branchName));
                    }
                }

                if (eligible.Count > 0)
                {
                    eligible.Sort((a, b) =>
                    {
                        int cmp = b.Capacity.CompareTo(a.Capacity);
                        return cmp != 0 ? cmp : a.Recipient.Property.Index.CompareTo(b.Recipient.Property.Index);
                    });
                    var caps = new int[eligible.Count];
                    var allocs = new int[eligible.Count];
                    for (int i = 0; i < eligible.Count; i++)
                        caps[i] = eligible[i].Capacity;
                    if (ChaosDynamics.AllocateIssueAcrossBranches(amount, caps, allocs))
                    {
                        plan = new List<(ReliefRecipient, int)>(eligible.Count);
                        string firstName = string.Empty;
                        for (int i = 0; i < eligible.Count; i++)
                        {
                            if (allocs[i] <= 0) continue;
                            if (firstName.Length == 0) firstName = eligible[i].Name;
                            plan.Add((eligible[i].Recipient, allocs[i]));
                        }
                        target = plan.Count == 1
                            ? firstName
                            : MarketText.Get($"{plan.Count} 处营业点联合注资（{firstName} 等）", $"{plan.Count} branches jointly funded ({firstName}, etc.)");
                        return string.Empty;
                    }
                }
            }
            return MarketText.Get("品牌各营业点合计可接收额度不足以承接这笔认购款。", "Combined capacity across the brand's operating branches is insufficient for this subscription.");
        }

        private string SubscribeToIssue(Listing listing, int quantity, List<(ReliefRecipient Recipient, int Amount)> plan)
        {
            string problem = ReadSubscriptionAmount(listing, quantity, out int amount);
            if (problem.Length != 0) return problem;
            if (plan == null || plan.Count == 0)
                return MarketText.Get("请先核对受资营业点再确认认购。", "Check recipient branches before confirming the subscription.");

            int plannedTotal = 0;
            foreach (var entry in plan)
            {
                if (entry.Recipient.Company == Entity.Null || entry.Amount <= 0 ||
                    !CanPayAt(entry.Recipient.Property) || IssueBranchCapacity(entry.Recipient, out _) < entry.Amount)
                {
                    return MarketText.Get("部分营业点状态已变化或余额空间不足。请重新核对认购，未扣款。",
                        "Branch status or headroom changed. Re-check recipients before subscribing; no funds were debited.");
                }
                plannedTotal += entry.Amount;
            }
            if (plannedTotal != amount)
                return MarketText.Get("认购分配金额已过期，请重新核对，未扣款。", "Subscription allocation is stale. Re-check recipients; no funds were debited.");

            int lastBefore = 0, lastAfter = 0;
            string firstName = string.Empty;
            foreach (var entry in plan)
            {
                if (!TryReadWalletCash(entry.Recipient.Company, false, out var wallet, out int index, out int cash) ||
                    CashRelief.CashHeadroom(cash) < entry.Amount)
                    return MarketText.Get("营业点账户写入前校验失败，请重新核对认购。", "Branch wallet check changed during settlement. Re-check before retrying.");
                if (firstName.Length == 0)
                {
                    firstName = names.GetRenderedLabelName(entry.Recipient.Property);
                    if (string.IsNullOrWhiteSpace(firstName)) firstName = listing.DisplayName;
                }
                lastBefore = cash;
                lastAfter = checked(cash + entry.Amount);
                WriteWallet(wallet, index, lastAfter);
            }

            Book.CommitTransfer(Book.Cash - 100L * amount);
            listing.Shares += quantity;
            listing.Cost += 100L * amount;
            if (issueMonth != sampleMonth)
            {
                issuedTickers.Clear();
                issueMonth = sampleMonth;
            }
            issuedTickers.Add(listing.Ticker);
            string receipt = plan.Count == 1
                ? MarketText.Get($"{listing.DisplayName} 增发 {quantity:N0} 股 · {firstName} 实际到账 ₡{amount:N0}，现金 ₡{lastBefore:N0} → ₡{lastAfter:N0}。",
                    $"{listing.DisplayName} issued {quantity:N0} shares · {firstName} received ₡{amount:N0}; cash ₡{lastBefore:N0} → ₡{lastAfter:N0}.")
                : MarketText.Get($"{listing.DisplayName} 增发 {quantity:N0} 股 · {plan.Count} 处营业点合计到账 ₡{amount:N0}。",
                    $"{listing.DisplayName} issued {quantity:N0} shares · {plan.Count} branches received ₡{amount:N0} total.");
            riskNotice = receipt;
            RecordPolicySentimentBoost(2.5, 2.0);
            Revision++;
            return receipt;
        }

        private static void WriteWallet(DynamicBuffer<Resources> wallet, int index, int total)
        {
            var money = new Resources { m_Resource = Resource.Money, m_Amount = total };
            if (index < 0) wallet.Add(money);
            else wallet[index] = money;
        }

        private bool ResidentDeparted(Entity entity) => entity == Entity.Null || !EntityManager.Exists(entity) ||
            !EntityManager.HasComponent<Household>(entity) ||
            EntityManager.HasComponent<Deleted>(entity);

        private bool TryReadResident(Entity entity, out Household household)
        {
            household = default;
            return !ResidentDeparted(entity) && !EntityManager.HasComponent<MovingAway>(entity) && !EntityManager.HasComponent<Temp>(entity) &&
                EntityManager.TryGetComponent(entity, out household) &&
                (household.m_Flags & (HouseholdFlags.MovedIn | HouseholdFlags.Tourist | HouseholdFlags.Commuter)) == HouseholdFlags.MovedIn &&
                EntityManager.TryGetComponent(entity, out PropertyRenter renter) && renter.m_Property != Entity.Null &&
                EntityManager.Exists(renter.m_Property) && !EntityManager.HasComponent<Deleted>(renter.m_Property) &&
                EntityManager.TryGetBuffer(entity, true, out DynamicBuffer<HouseholdCitizen> members) && members.Length > 0;
        }

        private void ObserveResidentFund()
        {
            bool loanOpen = false;
            foreach (var position in riskPositions.Values)
                loanOpen |= position.Loan > 0;

            if (residentContributedMonth != sampleMonth)
            {
                residentContributedThisMonth.Clear();
                residentContributedMonth = sampleMonth;
            }

            closedResidentAccounts.Clear();
            int redemptions = 0, forfeitures = 0;
            long redeemedCents = 0;
            foreach (var account in residentAccounts)
            {
                if (ResidentDeparted(account.Key))
                {
                    residentFund.Forfeit(account.Value);
                    forfeitures++;
                    closedResidentAccounts.Add(account.Key);
                }
                else if (!residentsInvesting && !loanOpen && redemptions < ResidentSampleBudget &&
                    TryReadResident(account.Key, out _) &&
                    TryReadWalletCash(account.Key, false, out var wallet, out int index, out int cash) && cash >= 0)
                {
                    int payout = residentFund.Redemption(account.Value);
                    if ((long)cash + payout > int.MaxValue) continue;
                    if (payout != 0) WriteWallet(wallet, index, cash + payout);
                    residentFund.Redeem(payout, account.Value);
                    closedResidentAccounts.Add(account.Key);
                    redemptions++;
                    redeemedCents += 100L * payout;
                }
            }
            foreach (Entity entity in closedResidentAccounts)
            {
                residentAccounts.Remove(entity);
                residentContributedThisMonth.Remove(entity);
            }
            if (!loanOpen && residentAccounts.Count == 0 && residentFund.Cash == 0)
                residentFund.Load(0, 0, 0);
            if (redemptions + forfeitures > 0)
            {
                residentSettlement = new { contributed = 0L, redeemed = redeemedCents, redemptions, forfeitures };
                lastObservedResidentForfeitures += forfeitures;
                lastObservedResidentRedemptions += redemptions;
                lastObservedResidentRedeemedCents += redeemedCents;
            }

            var stageRules = CurrentStageRules;
            if (!residentsInvesting || stageRules.ResidentPercent == 0 || loanOpen || residentFund.Cash >= stageRules.ResidentCapitalLimit)
                return;

            // 每轮从上次位置继续，只访问有限数目的家庭，避免扫描整座城市的个人账户。
            using var chunks = residentQuery.ToArchetypeChunkArray(Allocator.Temp);
            if (chunks.Length == 0) return;
            if (residentChunk >= chunks.Length)
            {
                residentChunk = 0;
                residentOffset = 0;
            }
            var entityType = GetEntityTypeHandle();
            int visited = 0;
            long contributed = 0;
            while (residentChunk < chunks.Length && visited < ResidentSampleBudget && residentFund.Cash < stageRules.ResidentCapitalLimit)
            {
                var entities = chunks[residentChunk].GetNativeArray(entityType);
                while (residentOffset < entities.Length && visited < ResidentSampleBudget && residentFund.Cash < stageRules.ResidentCapitalLimit)
                {
                    Entity entity = entities[residentOffset++];
                    visited++;
                    bool existing = residentAccounts.ContainsKey(entity);
                    if (residentContributedThisMonth.Contains(entity) || (!existing && residentAccounts.Count >= ResidentFund.AccountLimit) ||
                        !TryReadResident(entity, out var household) ||
                        !TryReadWalletCash(entity, false, out var wallet, out int index, out int cash) || index < 0)
                        continue;

                    long stageRoom = Math.Max(0L, stageRules.ResidentCapitalLimit - residentFund.Cash);
                    int amount = ResidentFund.Contribution(cash, household.m_ShoppedValueLastDay, stageRoom,
                        stageRules.ResidentReserve, stageRules.ResidentPercent, stageRules.ResidentMaxContribution);
                    long units = residentFund.QuoteUnits(amount, stageRules.ResidentMaxContribution, stageRules.ResidentCapitalLimit);
                    if (units <= 0) continue;
                    WriteWallet(wallet, index, cash - amount);
                    residentFund.Deposit(amount, units);
                    contributed += amount * 100L;
                    residentAccounts[entity] = existing ? residentAccounts[entity] + units : units;
                    residentContributedThisMonth.Add(entity);
                }
                if (residentOffset >= entities.Length)
                {
                    residentChunk++;
                    residentOffset = 0;
                }
            }
            if (contributed > 0)
                residentSettlement = new { contributed, redeemed = redeemedCents, redemptions, forfeitures };
        }

        private void ObserveChaosEventsAndSentiment()
        {
            sampleCounter++;
            if (stabilizationCooldownSamples > 0)
                stabilizationCooldownSamples--;
            regulatory.DecayStep();
            var fireHits = new List<(Listing Listing, int Affected)>();
            var powerHits = new List<(Listing Listing, int Affected)>();
            var waterHits = new List<(Listing Listing, int Affected)>();
            var taxMoves = new List<(Listing Listing, double Delta)>();
            Listing bestEarningsListing = null;
            double bestEarningsSurprise = 0.0;
            Listing squeezedListing = null;
            double bestSqueezeCrowding = 0.0;
            Listing whisperListing = null;
            double bestWhisperSurprise = 0.0;
            Listing fireReboundListing = null;
            Listing hotStreakListing = null;
            int bestHotStreak = 0;
            Listing opsListing = null;
            int opsKind = 0;
            int opsAffected = 0;
            bool inquiryTriggeredThisSample = false;

            int profitableStocks = 0, reportingStocks = 0;
            double eventDrive = policyBoostThisSample;
            int eventDriverMask = policyBoostThisSample > 0.0 ? (1 << (int)SentimentDriver.PolicyBoost) : 0;
            SentimentDriver eventHint = policyBoostThisSample > 0.0 ? SentimentDriver.PolicyBoost : SentimentDriver.None;

            foreach (Listing listing in Book.Listings)
            {
                if (!listing.Active)
                    continue;

                if (listing.ReportingLocations > 0)
                {
                    reportingStocks++;
                    if (listing.Profit > 0)
                        profitableStocks++;
                }

                double sampleReturn = listing.LastSamplePrice > 0
                    ? (listing.Price - listing.LastSamplePrice) / (double)listing.LastSamplePrice
                    : 0.0;
                listing.RiseStreak = sampleReturn >= 0.01 ? listing.RiseStreak + 1 : 0;

                listing.ActiveShock = ChaosDynamics.DecayShock(listing.ActiveShock);
                listing.RecentOrderPressure = (long)(listing.RecentOrderPressure * 0.45);
                if (Math.Abs(listing.RecentOrderPressure) < 100_000L)
                    listing.RecentOrderPressure = 0L;
                bool wasSqueezing = listing.SqueezeTicks > 0;
                if (wasSqueezing)
                {
                    listing.SqueezeTicks--;
                    listing.ActiveShock = ChaosDynamics.Clamp(listing.ActiveShock + 0.025, -0.22, 0.24);
                    if (listing.SqueezeTicks == 0 && listing.ShockKind == 7)
                        listing.ShockKind = 0;
                }
                if (listing.ActiveShock == 0.0 && listing.ShockKind is >= 1 and <= 6)
                    listing.ShockKind = 0;

                bool canEmitDisruption = sampleCounter - listing.LastDisruptionEventSample >= 4;
                if (listing.CurrentBurningLocations > listing.LastBurningLocations && canEmitDisruption)
                {
                    double shock = ChaosDynamics.ComputeDisruptionShock(listing.CurrentBurningLocations, listing.Locations, 0.05, 0.11);
                    listing.ActiveShock = ChaosDynamics.Clamp(listing.ActiveShock + shock, -0.20, 0.20);
                    listing.PendingJump += shock * 0.50;
                    listing.ShockKind = 1;
                    listing.LastDisruptionEventSample = sampleCounter;
                    listing.LastFireSample = sampleCounter;
                    fireHits.Add((listing, listing.CurrentBurningLocations));
                    eventDrive -= 1.8;
                }
                else if (listing.CurrentPowerOutLocations > listing.LastPowerOutLocations &&
                    listing.CurrentPowerOutLocations >= Math.Max(1, listing.Locations / 3) && canEmitDisruption)
                {
                    double shock = ChaosDynamics.ComputeDisruptionShock(listing.CurrentPowerOutLocations, listing.Locations, 0.04, 0.09);
                    listing.ActiveShock = ChaosDynamics.Clamp(listing.ActiveShock + shock, -0.20, 0.20);
                    listing.PendingJump += shock * 0.50;
                    listing.ShockKind = 2;
                    listing.LastDisruptionEventSample = sampleCounter;
                    powerHits.Add((listing, listing.CurrentPowerOutLocations));
                    eventDrive -= 1.2;
                }
                else if (listing.CurrentWaterOutLocations > listing.LastWaterOutLocations &&
                    listing.CurrentWaterOutLocations >= Math.Max(1, listing.Locations / 3) && canEmitDisruption)
                {
                    double shock = ChaosDynamics.ComputeDisruptionShock(listing.CurrentWaterOutLocations, listing.Locations, 0.035, 0.08);
                    listing.ActiveShock = ChaosDynamics.Clamp(listing.ActiveShock + shock, -0.20, 0.20);
                    listing.PendingJump += shock * 0.50;
                    listing.ShockKind = 3;
                    listing.LastDisruptionEventSample = sampleCounter;
                    waterHits.Add((listing, listing.CurrentWaterOutLocations));
                    eventDrive -= 1.0;
                }

                listing.LastBurningLocations = listing.CurrentBurningLocations;
                listing.LastPowerOutLocations = listing.CurrentPowerOutLocations;
                listing.LastWaterOutLocations = listing.CurrentWaterOutLocations;

                if (sampleCounter - listing.LastOpsNewsSample >= 6)
                {
                    int opsMin = Math.Max(1, listing.Locations / 3);
                    int detectedKind = 0;
                    int detectedCount = 0;
                    if (listing.CurrentMaterialShortageLocations > listing.LastMaterialShortageLocations && listing.CurrentMaterialShortageLocations >= 1)
                    {
                        detectedKind = 2;
                        detectedCount = listing.CurrentMaterialShortageLocations;
                    }
                    else if (listing.CurrentLowCustomerLocations > listing.LastLowCustomerLocations && listing.CurrentLowCustomerLocations >= 1)
                    {
                        detectedKind = 3;
                        detectedCount = listing.CurrentLowCustomerLocations;
                    }
                    else if (listing.CurrentHighEdShortageLocations > listing.LastHighEdShortageLocations && listing.CurrentHighEdShortageLocations >= 1)
                    {
                        detectedKind = 1;
                        detectedCount = listing.CurrentHighEdShortageLocations;
                    }
                    else if (listing.CurrentTelecomIssueLocations > listing.LastTelecomIssueLocations && listing.CurrentTelecomIssueLocations >= opsMin)
                    {
                        detectedKind = 4;
                        detectedCount = listing.CurrentTelecomIssueLocations;
                    }
                    else if (listing.CurrentGarbageIssueLocations > listing.LastGarbageIssueLocations && listing.CurrentGarbageIssueLocations >= opsMin)
                    {
                        detectedKind = 5;
                        detectedCount = listing.CurrentGarbageIssueLocations;
                    }
                    else if (listing.CurrentMailIssueLocations > listing.LastMailIssueLocations && listing.CurrentMailIssueLocations >= opsMin)
                    {
                        detectedKind = 6;
                        detectedCount = listing.CurrentMailIssueLocations;
                    }
                    else if (listing.CurrentSickStaffLocations > listing.LastSickStaffLocations && listing.CurrentSickStaffLocations >= opsMin)
                    {
                        detectedKind = 7;
                        detectedCount = listing.CurrentSickStaffLocations;
                    }
                    else if (listing.CurrentLowMoraleLocations > listing.LastLowMoraleLocations && listing.CurrentLowMoraleLocations >= opsMin)
                    {
                        detectedKind = 8;
                        detectedCount = listing.CurrentLowMoraleLocations;
                    }

                    if (detectedKind > 0)
                    {
                        listing.LastOpsNewsSample = sampleCounter;
                        if (detectedCount > opsAffected || (detectedCount == opsAffected && detectedKind < opsKind))
                        {
                            opsListing = listing;
                            opsKind = detectedKind;
                            opsAffected = detectedCount;
                        }
                    }
                }
                listing.LastHighEdShortageLocations = listing.CurrentHighEdShortageLocations;
                listing.LastMaterialShortageLocations = listing.CurrentMaterialShortageLocations;
                listing.LastLowCustomerLocations = listing.CurrentLowCustomerLocations;
                listing.LastTelecomIssueLocations = listing.CurrentTelecomIssueLocations;
                listing.LastGarbageIssueLocations = listing.CurrentGarbageIssueLocations;
                listing.LastMailIssueLocations = listing.CurrentMailIssueLocations;
                listing.LastSickStaffLocations = listing.CurrentSickStaffLocations;
                listing.LastLowMoraleLocations = listing.CurrentLowMoraleLocations;

                if (listing.HasObservedTaxSample && Math.Abs(listing.CurrentObservedTaxRate - listing.LastObservedTaxRate) >= 1.0)
                {
                    taxMoves.Add((listing, listing.CurrentObservedTaxRate - listing.LastObservedTaxRate));
                    if (listing.ShockKind == 0) listing.ShockKind = 6;
                }
                listing.LastObservedTaxRate = listing.CurrentObservedTaxRate;
                listing.HasObservedTaxSample = true;

                double earningsSurpriseThisSample = 0.0;
                double currentMargin = 0.08;
                if (listing.ReportingLocations > 0 && listing.Income > 0)
                {
                    double margin = StockValuation.ProfitMargin(listing.Profit, listing.Income);
                    currentMargin = margin;
                    if (!listing.ExpectationsInitialized)
                    {
                        listing.ExpectedMargin = margin;
                        listing.ExpectedWorkers = listing.Workers;
                        listing.ExpectationsInitialized = true;
                    }
                    else if (ChaosDynamics.IsEarningsSample(listing.Ticker, sampleCounter))
                    {
                        double surprise = ChaosDynamics.EvaluateEarningsSurprise(
                            margin, listing.Workers, ref listing.ExpectedMargin, ref listing.ExpectedWorkers, out double shock);
                        listing.LastEarningsSurprise = surprise;
                        listing.EarningsReportCount++;
                        earningsSurpriseThisSample = surprise;
                        if (Math.Abs(shock) > 1e-6)
                        {
                            listing.ActiveShock = ChaosDynamics.Clamp(listing.ActiveShock + shock, -0.22, 0.24);
                            listing.PendingJump += shock * 0.55;
                            listing.ShockKind = surprise > 0 ? 4 : 5;
                            eventDrive += shock * 18.0;
                            if (bestEarningsListing == null || Math.Abs(surprise) > Math.Abs(bestEarningsSurprise))
                            {
                                bestEarningsListing = listing;
                                bestEarningsSurprise = surprise;
                            }
                        }
                    }
                    else
                    {
                        if (SamplesUntilEarnings(listing.Ticker) <= 2)
                        {
                            double scaleProj = ChaosDynamics.Clamp((listing.Workers - listing.ExpectedWorkers) / Math.Max(20.0, listing.ExpectedWorkers), -0.5, 0.5);
                            double projSurprise = 0.65 * (margin - listing.ExpectedMargin) + 0.35 * scaleProj;
                            if (Math.Abs(projSurprise) >= 0.05 && (whisperListing == null || Math.Abs(projSurprise) > Math.Abs(bestWhisperSurprise)))
                            {
                                whisperListing = listing;
                                bestWhisperSurprise = projSurprise;
                            }
                        }
                        listing.ExpectedMargin = listing.ExpectedMargin * 0.95 + margin * 0.05;
                        listing.ExpectedWorkers = listing.ExpectedWorkers * 0.95 + listing.Workers * 0.05;
                    }
                }

                double playerShortRatio = riskPositions.TryGetValue(listing.Ticker, out var rp) && rp.Short
                    ? (double)rp.Shares / Math.Max(1, CurrentStageRules.RiskShareLimit)
                    : 0.0;
                listing.ShortCrowding = ChaosDynamics.StepShortCrowding(
                    listing.ShortCrowding, currentMargin, sampleReturn, playerShortRatio, wasSqueezing);
                if (ChaosDynamics.ShouldTriggerShortSqueeze(listing.ShortCrowding, sampleReturn, earningsSurpriseThisSample, wasSqueezing))
                {
                    listing.SqueezeTicks = 3;
                    listing.ShockKind = 7;
                    double boost = 0.07 + 0.07 * ChaosDynamics.Clamp(listing.ShortCrowding - 0.50, 0.0, 0.50);
                    listing.ActiveShock = ChaosDynamics.Clamp(listing.ActiveShock + boost, -0.22, 0.24);
                    listing.PendingJump += 0.055;
                    eventDrive += 1.4;
                    eventDriverMask |= 1 << (int)SentimentDriver.ShortSqueeze;
                    if (eventHint == SentimentDriver.None)
                        eventHint = SentimentDriver.ShortSqueeze;
                    if (listing.ShortCrowding > bestSqueezeCrowding)
                    {
                        bestSqueezeCrowding = listing.ShortCrowding;
                        squeezedListing = listing;
                    }
                }

                if (fireReboundListing == null && sampleCounter - listing.LastFireSample <= 3 && sampleReturn >= 0.02)
                    fireReboundListing = listing;
                if (listing.RiseStreak >= 4 && sampleReturn >= 0.015 && listing.RiseStreak > bestHotStreak)
                {
                    bestHotStreak = listing.RiseStreak;
                    hotStreakListing = listing;
                }

                listing.LastSamplePrice = listing.Price;
            }

            PublishDisruptionBatch(fireHits, "fire",
                (name, count) => MarketText.Get($"【突发火情】{name} {count} 处营业点遭遇火险，避险抛压迅速涌现", $"Fire alert · {name} hit by fire at {count} site(s); shares slide on safety risk."),
                count => MarketText.Get($"【全城火警】火情波及 {count} 家上市企业，资金短线转入避险", $"City fire alert · Outbreaks hit {count} listed firms; risk-off selling builds."),
                93);
            PublishDisruptionBatch(powerHits, "power",
                (name, count) => MarketText.Get($"【供电告警】{name} {count} 处网点供电不稳，开工率与单季预期承压", $"Power crunch · {name} faces outages across {count} site(s), pressuring output."),
                count => MarketText.Get($"【电网吃紧】全城 {count} 家上市公司面临电力缺口，工业及商业产出受限", $"Grid strain · {count} listed companies report power shortfalls."),
                86);
            PublishDisruptionBatch(waterHits, "water",
                (name, count) => MarketText.Get($"【水务承压】{name} {count} 处营业点供排异常，产能释放受阻", $"Water alert · Utility shortfalls at {count} {name} site(s) weigh on capacity."),
                count => MarketText.Get($"【水务警报】{count} 家上市企业受供水排污瓶颈掣肘，盘面普遍走软", $"Water alert · {count} listed firms face water or sewage bottlenecks."),
                84);
            if (opsListing != null && opsKind > 0)
            {
                string opsHeadline = FormatOpsHeadline(opsListing, opsKind, opsAffected);
                if (!string.IsNullOrEmpty(opsHeadline))
                    News.PublishEvent($"ops/{opsKind}/{opsListing.Id}", opsListing.Id, opsHeadline, 80, true);
            }
            PublishTaxBatch(taxMoves);
            if (taxMoves.Count > 0)
            {
                double taxDeltaSum = 0.0;
                var sectorSum = new double[5];
                var sectorCount = new int[5];
                foreach (var move in taxMoves)
                {
                    taxDeltaSum += move.Delta;
                    int s = (int)move.Listing.Sector;
                    if (s >= 0 && s < 5)
                    {
                        sectorSum[s] += move.Delta;
                        sectorCount[s]++;
                    }
                }
                double avgTaxDelta = taxDeltaSum / taxMoves.Count;
                if (avgTaxDelta <= -1.0)
                {
                    eventDrive += 2.8;
                    eventDriverMask |= 1 << (int)SentimentDriver.PolicyBoost;
                    eventHint = SentimentDriver.PolicyBoost;
                }
                else if (avgTaxDelta >= 1.0)
                {
                    eventDrive -= 3.0;
                    eventDriverMask |= 1 << (int)SentimentDriver.TaxHike;
                    eventHint = SentimentDriver.TaxHike;
                }

                if (IsRegulationActive)
                {
                    long heavyThreshold = ChaosDynamics.HeavyTradeThresholdCents(CurrentStageRules.IssueCap);
                    for (int s = 0; s < 5; s++)
                    {
                        if (sectorCount[s] == 0) continue;
                        double sectorAvg = sectorSum[s] / sectorCount[s];
                        if (Math.Abs(sectorAvg) < 1.0) continue;
                        sectorLastTaxSample[s] = sampleCounter;
                        sectorLastTaxDir[s] = sectorAvg > 0 ? 1 : -1;
                        bool triggered = false;
                        if (sectorAvg <= -1.0 && sampleCounter - sectorLastBullSample[s] <= 4 && sectorRecentBullNotional[s] >= heavyThreshold)
                        {
                            sectorRecentBullNotional[s] = 0L;
                            triggered = TriggerInquiryIfNeeded(42.0, s);
                        }
                        else if (sectorAvg >= 1.0 && sampleCounter - sectorLastBearSample[s] <= 4 && sectorRecentBearNotional[s] >= heavyThreshold)
                        {
                            sectorRecentBearNotional[s] = 0L;
                            triggered = TriggerInquiryIfNeeded(42.0, s);
                        }
                        if (triggered)
                        {
                            inquiryTriggeredThisSample = true;
                            eventDrive -= 2.5;
                            eventDriverMask |= 1 << (int)SentimentDriver.Scrutiny;
                            eventHint = SentimentDriver.Scrutiny;
                        }
                    }
                }
            }
            if (fireHits.Count > 0 || powerHits.Count > 0 || waterHits.Count > 0)
            {
                eventDriverMask |= 1 << (int)SentimentDriver.Disruption;
                if (eventHint == SentimentDriver.None)
                    eventHint = SentimentDriver.Disruption;
            }

            if (squeezedListing != null)
            {
                int v = (sampleCounter + squeezedListing.Ticker) % 2;
                string squeezeText = v == 0
                    ? MarketText.Get($"【逼空急涨】{squeezedListing.DisplayName} 空头仓位高度拥挤，买盘拉升引爆轧空踩踏",
                        $"Short squeeze · Crowded short interest in {squeezedListing.DisplayName} triggers a sharp squeeze rally.")
                    : MarketText.Get($"【空头回补】{squeezedListing.DisplayName} 盘面强势突破，空头集中平仓助推股价蹿升",
                        $"Short covering · Bears rush to cover {squeezedListing.DisplayName} as momentum breaks higher.");
                News.PublishEvent("squeeze/" + squeezedListing.Id, squeezedListing.Id,
                    squeezeText, 92, true, MarketNews.KindAlert);
            }

            if (bestEarningsListing != null)
            {
                var earningsDriver = bestEarningsSurprise > 0 ? SentimentDriver.EarningsBeat : SentimentDriver.EarningsMiss;
                eventDriverMask |= 1 << (int)earningsDriver;
                if (eventHint == SentimentDriver.None)
                    eventHint = earningsDriver;
                string pct = (Math.Abs(bestEarningsSurprise) * 100.0).ToString("0.0", CultureInfo.InvariantCulture);
                int v = (sampleCounter + bestEarningsListing.Ticker) % 2;
                string text = bestEarningsSurprise > 0
                    ? v == 0
                        ? MarketText.Get($"【业绩预喜】{bestEarningsListing.DisplayName} 季度快报大超市场预期（+{pct}%），资金踊跃抢筹",
                            $"Earnings beat · {bestEarningsListing.DisplayName} topped consensus by +{pct}%; buyers crowd in.")
                        : MarketText.Get($"【业绩亮眼】{bestEarningsListing.DisplayName} 盈利表现超出预期 {pct}%，买盘动能显著增强",
                            $"Strong quarter · {bestEarningsListing.DisplayName} delivered a +{pct}% earnings surprise, lifting bids.")
                    : v == 0
                        ? MarketText.Get($"【业绩爆雷】{bestEarningsListing.DisplayName} 季报大幅低于预期（−{pct}%），抛压集中涌现",
                            $"Earnings miss · {bestEarningsListing.DisplayName} fell −{pct}% short of estimates; heavy selling hits the tape.")
                        : MarketText.Get($"【盈利承压】{bestEarningsListing.DisplayName} 本期成绩单不及预期 {pct}%，机构资金顺势减仓",
                            $"Guidance miss · {bestEarningsListing.DisplayName} missed expectations by −{pct}%, sparking an institutional sell-off.");
                News.PublishEvent("earnings/" + bestEarningsListing.Id, bestEarningsListing.Id, text, 88, true);
            }

            long totalLoans = 0;
            foreach (var position in riskPositions.Values) totalLoans += position.Loan;
            double indexChangePct = History.CurrentChange ?? 0.0;
            var trigger = sentiment.Step(
                indexChangePct, profitableStocks, reportingStocks,
                forcedLiquidationsThisSample, eventDrive,
                residentFund.NavRatio(totalLoans), residentFund.TotalUnits > 0, eventHint, eventDriverMask);

            if (trigger == SentimentTrigger.BubbleBurst)
            {
                News.PublishEvent("sentiment/burst", null,
                    MarketText.Get("【风险警示】全城杠杆情绪触顶回落，高估值板块踩踏跳水，注意仓位风控",
                        "Market alert · Speculative fever snaps! Margin liquidations trigger a broad risk-off sell-off."),
                    99, true, MarketNews.KindAlert);
            }
            else if (trigger == SentimentTrigger.PanicRebound)
            {
                News.PublishEvent("sentiment/rebound", null,
                    MarketText.Get("【情绪回暖】极度恐慌抛压出清，抄底买盘逢低回流带动大盘企稳",
                        "Market rebound · Capitulation clears panic as bargain hunters step back into the tape."),
                    95, true, MarketNews.KindAlert);
            }

            Listing featuredListing = fireHits.Count > 0 ? fireHits[0].Listing
                : bestEarningsListing ?? (powerHits.Count > 0 ? powerHits[0].Listing : waterHits.Count > 0 ? waterHits[0].Listing : null);
            int featuredKind = fireHits.Count > 0 ? 1 : bestEarningsListing != null ? (bestEarningsSurprise > 0 ? 4 : 5) : powerHits.Count > 0 ? 2 : waterHits.Count > 0 ? 3 : 0;
            PublishResidentChatter(
                trigger, featuredListing, featuredKind, inquiryTriggeredThisSample, squeezedListing,
                whisperListing, bestWhisperSurprise > 0, fireReboundListing, hotStreakListing,
                opsListing, opsKind);

            forcedLiquidationsThisSample = 0;
            residentPoolLostThisSample = 0;
            policyBoostThisSample = 0.0;
            lastObservedResidentForfeitures = 0;
            lastObservedResidentRedemptions = 0;
            lastObservedResidentRedeemedCents = 0;
        }

        private void PublishDisruptionBatch(
            List<(Listing Listing, int Affected)> hits,
            string kindKey,
            Func<string, int, string> singleMessage,
            Func<int, string> cityMessage,
            int priority)
        {
            if (hits.Count == 0) return;
            if (hits.Count >= 3)
            {
                News.PublishEvent("disruption/" + kindKey, null, cityMessage(hits.Count), priority, true, MarketNews.KindAlert);
                return;
            }
            var top = hits[0];
            for (int i = 1; i < hits.Count; i++)
                if (hits[i].Affected > top.Affected) top = hits[i];
            News.PublishEvent($"{kindKey}/{top.Listing.Id}", top.Listing.Id, singleMessage(top.Listing.DisplayName, top.Affected), priority, true);
        }

        private void PublishTaxBatch(List<(Listing Listing, double Delta)> taxMoves)
        {
            if (taxMoves.Count == 0) return;
            var bySector = new Dictionary<Sector, (int Count, double Sum, Listing Sample)>();
            foreach (var move in taxMoves)
            {
                bySector.TryGetValue(move.Listing.Sector, out var item);
                bySector[move.Listing.Sector] = (item.Count + 1, item.Sum + move.Delta, item.Sample ?? move.Listing);
            }
            Sector bestSector = default;
            int bestCount = 0;
            double bestAvg = 0;
            Listing bestSample = null;
            foreach (var kv in bySector)
            {
                if (kv.Value.Count > bestCount || (kv.Value.Count == bestCount && Math.Abs(kv.Value.Sum / kv.Value.Count) > Math.Abs(bestAvg)))
                {
                    bestSector = kv.Key;
                    bestCount = kv.Value.Count;
                    bestAvg = kv.Value.Sum / kv.Value.Count;
                    bestSample = kv.Value.Sample;
                }
            }
            if (bestSample == null) return;
            string sectorZh = bestSector switch
            {
                Sector.Manufacturing => "制造",
                Sector.Retail => "商业",
                Sector.Office => "办公",
                Sector.Extraction => "原料开采",
                _ => "渔业"
            };
            string sectorEn = bestSector switch
            {
                Sector.Manufacturing => "Manufacturing",
                Sector.Retail => "Commerce",
                Sector.Office => "Office",
                Sector.Extraction => "Extraction",
                _ => "Fishing"
            };
            string dirZh = bestAvg > 0 ? "上调" : "下调";
            string dirEn = bestAvg > 0 ? "raised" : "cut";
            string text = bestCount >= 2
                ? MarketText.Get($"【税政风向】市政当局{dirZh}{sectorZh}税率，板块估值中枢将逐步重估", $"Tax policy · City Hall {dirEn} {sectorEn} tax rates; sector valuations are repricing.")
                : MarketText.Get($"【税率变动】{bestSample.DisplayName} 所在行业税率{dirZh}，基本面预期逐步消化政策调整", $"Tax shift · {bestSample.DisplayName}'s sector tax was {dirEn}; shares are digesting the policy move.");
            News.PublishEvent("tax/" + (int)bestSector, bestCount >= 2 ? null : bestSample.Id, text, 83, true);
        }

        private string FormatOpsHeadline(Listing listing, int kind, int affected)
        {
            string name = listing.DisplayName;
            int v = (sampleCounter + listing.Ticker) % 2;
            return kind switch
            {
                1 => v == 0
                    ? MarketText.Get($"【人才瓶颈】{name} {affected} 处营业点高技能岗位持续空缺，扩产节奏受阻",
                        $"Talent crunch · {name} lacks educated staff at {affected} site(s), slowing expansion.")
                    : MarketText.Get($"【招才承压】{name} 高学历员工招募难，核心业务升级与产能释放遇阻",
                        $"Hiring bottleneck · {name} is struggling to fill skilled roles, capping output growth."),
                2 => v == 0
                    ? MarketText.Get($"【供应链告警】{name} {affected} 处厂区/门店原料进货受阻，产线被迫降负",
                        $"Supply chain · {name} faces input shortages at {affected} site(s), forcing output cuts.")
                    : MarketText.Get($"【原料吃紧】{name} 上游供货衔接不畅，交付周期与毛利率承压",
                        $"Input squeeze · Upstream supply delays at {name} are weighing on margins and throughput."),
                3 => v == 0
                    ? MarketText.Get($"【消费承压】{name} {affected} 家门店客流低迷，单店坪效面临考验",
                        $"Soft footfall · Weak customer traffic at {affected} {name} store(s) pressures store sales.")
                    : MarketText.Get($"【客流偏弱】{name} 线下终端门庭冷落，季度营收增长或受拖累",
                        $"Retail slump · Quiet storefronts at {name} signal softer near-term revenue."),
                4 => v == 0
                    ? MarketText.Get($"【通信拖累】区域网络带宽吃紧，{name} {affected} 处办公与网点协同效率下滑",
                        $"Telecom drag · Spotty network coverage slows operations at {affected} {name} site(s).")
                    : MarketText.Get($"【信号掉线】{name} 多处业务系统受电信拥堵影响，接单与结算节奏放缓",
                        $"Network lag · Telecom bottlenecks are throttling order processing at {name}."),
                5 => v == 0
                    ? MarketText.Get($"【环卫积压】{name} 周边垃圾清运滞后（波及 {affected} 处），门店客流与开工受阻",
                        $"Waste backlog · Delayed garbage pickup around {affected} {name} site(s) weighs on business.")
                    : MarketText.Get($"【运营受阻】{name} 多处厂店垃圾清理不及时，环境与现场经营效率走弱",
                        $"Sanitation drag · Uncollected waste near {name} sites is hurting footfall and efficiency."),
                6 => v == 0
                    ? MarketText.Get($"【通邮滞后】市政邮政投递积压，{name} 商务函件与订单结算放缓",
                        $"Mail delay · Local postal backlogs are slowing contracts and billing at {name}.")
                    : MarketText.Get($"【函件积压】{name} 多处网点遭遇邮政效率瓶颈，供应链对账与文书流转延误",
                        $"Postal bottleneck · Mail delays across {affected} {name} site(s) slow business paperwork."),
                7 => v == 0
                    ? MarketText.Get($"【人手吃紧】{name} {affected} 处营业点员工病假率走高，短期产能释放承压",
                        $"Sick leave · Elevated illness at {affected} {name} site(s) trims short-term capacity.")
                    : MarketText.Get($"【出勤下滑】{name} 多个班组出现缺勤潮，生产线与门店排班捉襟见肘",
                        $"Staffing dip · Rising sick days across {name} are stretching shift schedules thin."),
                8 => v == 0
                    ? MarketText.Get($"【内部动向】{name} 员工满意度走低（波及 {affected} 处），生产与服务效率承压",
                        $"Morale dip · Lower employee satisfaction at {affected} {name} site(s) drags productivity.")
                    : MarketText.Get($"【劳资承压】{name} 团队士气偏弱，市场关注其内部管理对利润率的侵蚀",
                        $"Workplace strain · Weak staff morale at {name} raises margin-erosion concerns."),
                _ => string.Empty
            };
        }

        private void PublishResidentChatter(
            SentimentTrigger trigger,
            Listing featuredListing,
            int featuredKind,
            bool inquiryTriggered,
            Listing squeezedListing,
            Listing whisperListing,
            bool whisperBullish,
            Listing fireReboundListing,
            Listing hotStreakListing,
            Listing opsListing,
            int opsKind)
        {
            if (!TryPickResidentSpeaker(out Entity household, out string senderName))
                return;

            int variant = sampleCounter % 3;
            string listingId = string.Empty;
            string key = "mood";
            int priority = 60;
            bool urgent = false;
            string text = string.Empty;

            if (residentPoolLostThisSample > 0)
            {
                urgent = true;
                priority = 97;
                key = "pool-loss";
                string lost = (residentPoolLostThisSample / 100m).ToString("N0", CultureInfo.InvariantCulture);
                text = variant switch
                {
                    0 => MarketText.Get($"刚刷到居民池亏了 ₡{lost}！我还想着靠它攒装修钱呢，这风险谁扛得住？", $"Just saw the resident fund lost ₡{lost}! That was my remodel cushion—who's checking this risk?!"),
                    1 => MarketText.Get($"听说有融资户爆仓连累资金池亏了 ₡{lost}，小区业主群今天全在退群退池！", $"A margin blowup hit the resident pool for ₡{lost}—our whole apartment chat is freaking out!"),
                    _ => MarketText.Get($"这周居民池本金又少 ₡{lost}，市政厅再不管管杠杆风控，谁还敢往里存钱？", $"The resident fund ate another ₡{lost} hit. City Hall needs tighter margin rules before people pull out!")
                };
            }
            else if (inquiryTriggered)
            {
                urgent = true;
                priority = 96;
                key = "inquiry";
                text = MarketText.Get(
                    "刚动完税率就有大资金同向重仓，茶水间里都在传交易所要查内幕了！",
                    "Huge trades landed right around that tax shift—everyone at the watercooler is talking insider audit!");
            }
            else if (trigger == SentimentTrigger.BubbleBurst)
            {
                urgent = true;
                priority = 96;
                key = "burst";
                text = variant switch
                {
                    0 => MarketText.Get("昨天早高峰还在晒翻倍截图，今天全盘跳水！天台风好大，我先删软件了。", "Yesterday commuters were flexing double-ups, today the whole board is diving. Deleting the app for a week!"),
                    1 => MarketText.Get("电梯里大家都不聊天气了，连楼下煎饼摊大妈都在问这波暴跌要不要割肉。", "Nobody in the elevator talks weather anymore—even the corner street vendor is asking whether to cut losses."),
                    _ => MarketText.Get("狂热到头就是连环爆仓踩踏，早叫别满仓加杠杆了，听人劝吃饱饭啊……", "Euphoria snapped into margin calls in one heartbeat. Told everyone not to max out leverage!")
                };
            }
            else if (squeezedListing != null)
            {
                listingId = squeezedListing.Id;
                priority = 90;
                key = "squeeze/" + squeezedListing.Id;
                text = (sampleCounter + squeezedListing.Ticker) % 2 == 0
                    ? MarketText.Get($"空军燃料管够！{squeezedListing.DisplayName} 这波轧空直接把做空的按在涨停板上摩擦！",
                        $"Short fuel is stacked! That squeeze in {squeezedListing.DisplayName} just blew bears right out of the water!")
                    : MarketText.Get($"谁敢在这个点位空 {squeezedListing.DisplayName}？空头踩踏回补，直接一根大阳线拉飞了！",
                        $"Who dared short {squeezedListing.DisplayName} here? Bears tripping over each other to cover just launched the price!");
            }
            else if (featuredListing != null && featuredKind > 0)
            {
                listingId = featuredListing.Id;
                string name = featuredListing.DisplayName;
                int v = (sampleCounter + featuredListing.Ticker) % 2;
                priority = 78;
                key = "company/" + featuredListing.Id;
                text = featuredKind switch
                {
                    1 => v == 0
                        ? MarketText.Get($"刚才消防车呼啸着往 {name} 那边去了，手里还有仓位的兄弟赶紧看盘！", $"Fire trucks just raced toward {name}—if you're holding shares, check the tape right now!")
                        : MarketText.Get($"路过 {name} 看到门口拉起警戒线在灭火，今天这股价怕是要吃一记重锤。", $"Saw fire crews outside {name} just now. Brace for a rough session on the ticker."),
                    2 => v == 0
                        ? MarketText.Get($"{name} 那一片刚才闪断电了，产线一停这期利润悬了……", $"Lights flickered out over at {name}. Hard to hit margins with machines sitting dark.")
                        : MarketText.Get($"朋友在 {name} 上班刚发消息说又停电了，大家都在猜今天会不会跳水。", $"Buddy at {name} texted that power just dropped again—market's already getting nervous."),
                    3 => v == 0
                        ? MarketText.Get($"听说 {name} 厂区水压都不够用？生产跟不上，怪不得盘面阴跌不止。", $"Hearing {name} can't even keep water pressure steady—no wonder the stock's been bleeding.")
                        : MarketText.Get($"{name} 营业点水务出岔子了，草根调研第一手消息：今天先避坑！", $"Street check on {name}: water issues are slowing their sites down. Staying sidelined today."),
                    4 => v == 0
                        ? MarketText.Get($"{name} 这次快报真猛！街头巷尾都在夸这家店生意火爆，早买早享受！", $"{name} crushed earnings! Every block in town is buzzing about how packed they are.")
                        : MarketText.Get($"早看出来 {name} 生意旺了，连加班灯都亮到半夜，这波超预期稳稳吃肉！", $"Called the {name} beat last week—their lights have been on till midnight all month!"),
                    _ => v == 0
                        ? MarketText.Get($"{name} 业绩怎么滑成这样？看分时图大户跑得比散户还快！", $"How did {name} miss by so much? Big money was heading for the exits before retail blinked.")
                        : MarketText.Get($"真服了 {name}，上回画大饼这次直接爆雷，说好的成长股呢？", $"Classic {name}—big promises last month, ugly earnings miss today. Tough bag to hold.")
                };
            }
            else if (opsListing != null && opsKind > 0)
            {
                listingId = opsListing.Id;
                priority = 75;
                key = $"ops/{opsKind}/{opsListing.Id}";
                text = FormatOpsChatter(opsListing, opsKind);
            }
            else if (!string.IsNullOrEmpty(turnaroundChatterBrand))
            {
                priority = 74;
                key = "turnaround";
                string rescued = turnaroundChatterBrand;
                turnaroundChatterBrand = string.Empty;
                text = variant == 0
                    ? MarketText.Get($"市长给 {rescued} 定向注资居然真救活了！早知道跟着政策抄底，又少赚一笔……",
                        $"City Hall's bailout actually got {rescued} back in the black—should've followed the policy dip!")
                    : MarketText.Get($"前阵子都以为 {rescued} 要凉，结果拿完补贴直接扭亏，这波困境反转太教科书了！",
                        $"Everyone wrote {rescued} off last month, and now they're profitable again. Textbook turnaround play!");
            }
            else if (lastObservedResidentForfeitures > 0 || lastObservedResidentRedemptions > 0)
            {
                priority = 72;
                key = "pool-flow";
                text = lastObservedResidentForfeitures > 0
                    ? MarketText.Get("隔壁搬走那户急着打包忘了赎回居民池，份额直接留池子里给我们分摊增厚了，谢谢老铁！",
                        "Former neighbor moved out in a rush and forfeited their fund units—more yield cushion left for us!")
                    : MarketText.Get("居民池赎回到账啦！今天下班去商业街搓一顿，顺便给城市消费做点贡献。",
                        "Resident fund redemption just hit my wallet! Treating the family to dinner downtown tonight.");
            }
            else if (fireReboundListing != null)
            {
                listingId = fireReboundListing.Id;
                priority = 70;
                key = "fire-rebound/" + fireReboundListing.Id;
                text = MarketText.Get(
                    $"刚着完火 {fireReboundListing.DisplayName} 股价反而倒涨？越烧越旺这行情我是真看不懂了！",
                    $"{fireReboundListing.DisplayName} just caught fire and the stock is UP?! This market has lost its mind!");
            }
            else if (whisperListing != null)
            {
                listingId = whisperListing.Id;
                priority = 68;
                key = "whisper/" + whisperListing.Id;
                text = whisperBullish
                    ? MarketText.Get($"这周路过 {whisperListing.DisplayName} 门口天天排长队，下期快报怕是要大超预期，先潜伏一手？",
                        $"Queues out the door at {whisperListing.DisplayName} all week—feels like an earnings beat is cooking.")
                    : MarketText.Get($"路过 {whisperListing.DisplayName} 发现门庭冷清了不少，快报出来前大伙儿留个心眼别接飞刀……",
                        $"Walked past {whisperListing.DisplayName} and it looked dead quiet—careful holding into earnings.");
            }
            else if (hotStreakListing != null)
            {
                listingId = hotStreakListing.Id;
                priority = 66;
                key = "streak/" + hotStreakListing.Id;
                text = (sampleCounter + hotStreakListing.Ticker) % 2 == 0
                    ? MarketText.Get($"{hotStreakListing.DisplayName} 连着拉好几波了，菜市场大妈都在问代码，我是不是该分批止盈了？",
                        $"{hotStreakListing.DisplayName} has ripped straight up—even the grocer is asking for the ticker. Time to trim?")
                    : MarketText.Get($"{hotStreakListing.DisplayName} 走成全城总龙头了，全网都在喊「印钞机」，不过追高还是手抖啊。",
                        $"Everyone is calling {hotStreakListing.DisplayName} a money printer right now, though chasing at highs makes me nervous.");
            }
            else if (sentiment.Score >= 78.0)
            {
                priority = 65;
                key = "euphoria";
                text = variant switch
                {
                    0 => MarketText.Get("最近闭着眼买哪只都赚钱，连街角咖啡馆服务员都在给我推荐翻倍股！", "Feels like throwing darts works lately—even the corner barista is pitching stock tips!"),
                    1 => MarketText.Get("通勤地铁里十个人有八个在看K线，全城情绪这么亢奋，别又是见顶信号吧？", "Eight out of ten people on the subway are watching charts. Isn't peak euphoria usually a warning sign?"),
                    _ => MarketText.Get("牛市氛围彻底拉满！趁现在大家都在抢筹，我就怕泡沫破得太突然。", "Bull fever is everywhere—just hoping the music doesn't stop before I take profits.")
                };
            }
            else if (sentiment.Score <= 22.0)
            {
                priority = 65;
                key = "panic";
                text = variant switch
                {
                    0 => MarketText.Get("盘面一片惨淡，大伙儿都捂紧钱包装死，连证券讨论群都安静得像图书馆。", "Board looks grim today—everyone's sitting on their hands and the trading chat is dead silent."),
                    1 => MarketText.Get("跌得都不敢点开持仓了，不过老股民总说「别人恐惧我贪婪」，真敢抄吗？", "Can barely look at my portfolio right now, though old-timers keep saying panic is where bottoms form."),
                    _ => MarketText.Get("全城股民情绪都冰封了，就等一个业绩反转或者市政救市的信号。", "Sentiment around town is frozen solid—everyone's waiting for earnings or City Hall to spark a bounce.")
                };
            }
            else
            {
                priority = 55;
                text = PickEverydayChatter(out listingId, out key);
            }

            if (!string.IsNullOrEmpty(text))
                News.PublishResidentChatter(key, listingId, senderName, household, text, priority, urgent);
        }

        private string FormatOpsChatter(Listing listing, int kind)
        {
            string name = listing.DisplayName;
            int v = (sampleCounter + listing.Ticker) % 2;
            return kind switch
            {
                1 => v == 0
                    ? MarketText.Get($"听说 {name} 高薪招了半天都缺大学生，HR 天天愁得掉头发，这扩张故事还能讲下去吗？",
                        $"Heard {name} is offering solid pay and still can't find enough college grads—can they even hit their growth targets?")
                    : MarketText.Get($"在 {name} 工作的朋友说技术岗全在超负荷顶班，城里高学历人才真得跟上了。",
                        $"Friend at {name} says their skilled teams are stretched thin. City needs more grads before this stock flies."),
                2 => v == 0
                    ? MarketText.Get($"刚路过 {name} 厂区大门，拉货的大卡车都没几辆，听说上游断料了，怪不得走势这么软……",
                        $"Drove past {name}'s plant—barely any cargo trucks at the dock. Supply crunch explains the weak chart.")
                    : MarketText.Get($"听说 {name} 仓库原料见底了，机器开不满工时，这期利润率肯定要打折！",
                        $"Word is {name}'s raw-material bins are running dry—no way margins survive idle shifts."),
                3 => v == 0
                    ? MarketText.Get($"周末去 {name} 逛了一圈，店里导购比顾客还多，这草根调研完我回来就把持仓减了。",
                        $"Stopped by {name} this weekend and clerks outnumbered shoppers—cut half my position as soon as I got home.")
                    : MarketText.Get($"经过 {name} 门口冷冷清清的，隔壁店倒是在排队，感觉消费风向有点变啊。",
                        $"{name} looked empty while the place next door had a line. Retail traffic might be rotating away."),
                4 => v == 0
                    ? MarketText.Get($"{name} 写字楼连网络都卡得半天打不开系统，员工都在摸鱼等转圈，还吹什么效率龙头？",
                        $"Internet is crawling over at {name}'s office—staff are staring at loading spinners while management hypes growth!")
                    : MarketText.Get($"刚去 {name} 办事，扫码下单转半天转不出来，城里电信基站再不升级真耽误企业挣钱。",
                        $"Tried checking out at {name} and the terminal froze twice. Spotty telecom is literally costing them sales."),
                5 => v == 0
                    ? MarketText.Get($"{name} 门口垃圾都快堆到招牌上了，路人全捂着鼻子绕道走，股价能好看才怪！",
                        $"Trash is piling up right by {name}'s front sign—people are crossing the street to avoid it. Bad look for shareholders!")
                    : MarketText.Get($"经过 {name} 后巷全是没清运的废料箱，环卫再不跟上，这家口碑和客流都得掉。",
                        $"Alley behind {name} is packed with uncollected bins. Hard to stay bullish when garbage hurts foot traffic."),
                6 => v == 0
                    ? MarketText.Get($"听在 {name} 做财务的邻居吐槽，合同和发票在邮局堵了半个月，回款慢得要命！",
                        $"Neighbor in {name}'s finance team says invoices and contracts have been stuck in the mail for days!")
                    : MarketText.Get($"{name} 的业务单据老是被邮政延误，这年头收个对账单都像等快递盲盒。",
                        $"Postal delays are bottlenecking {name}'s billing and paperwork—feels like waiting on mystery boxes just to settle orders."),
                7 => v == 0
                    ? MarketText.Get($"听说 {name} 车间一多半人请了病假，这波流感顺着生产线直接把股价也给带感冒了……",
                        $"Heard half the shift at {name} called in sick—looks like the flu bug hit their share price too.")
                    : MarketText.Get($"今天去 {name} 窗口只开了一个，店员说同事全病倒了，短期营收怕是要打个折。",
                        $"Only one counter open at {name} today—staff are out sick everywhere. Near-term revenue is bound to take a dent."),
                8 => v == 0
                    ? MarketText.Get($"早上拼车碰到 {name} 员工吐槽了一路，内部怨气这么重，短线我是不敢重仓了。",
                        $"Shared a ride with a {name} worker who vented the whole commute—morale sounds rough, keeping my position small.")
                    : MarketText.Get($"在 {name} 干活的同学说大伙儿士气低得很，干活磨洋工，基本面看着有点悬啊。",
                        $"Heard morale inside {name} is in the dumps—when staff check out mentally, earnings usually follow."),
                _ => string.Empty
            };
        }

        private string PickEverydayChatter(out string listingId, out string key)
        {
            listingId = string.Empty;
            key = "daily/" + (sampleCounter % 6);

            Listing topGainer = null;
            double bestMove = 0.015;
            Listing haltedHeld = null;
            Listing dividendStar = null;
            long bestProfit = 0;
            Listing bleeder = null;
            long worstLoss = 0;

            foreach (Listing item in Book.Listings)
            {
                if (!item.Active)
                {
                    if (item.Status == ListingStatus.Halted && (item.Shares > 0 || HasRiskPosition(item)))
                        haltedHeld ??= item;
                    continue;
                }
                if (item.History.Count > 0 && item.History[item.History.Count - 1].Open > 0)
                {
                    double move = (item.Price - item.History[item.History.Count - 1].Open) / (double)item.History[item.History.Count - 1].Open;
                    if (move > bestMove) { bestMove = move; topGainer = item; }
                }
                if (item.ReportingLocations > 0)
                {
                    if (item.Profit > bestProfit) { bestProfit = item.Profit; dividendStar = item; }
                    if (item.Profit < worstLoss) { worstLoss = item.Profit; bleeder = item; }
                }
            }

            int slot = sampleCounter % 6;
            if (slot == 0 && topGainer != null)
            {
                listingId = topGainer.Id;
                key = "daily-top/" + topGainer.Id;
                return MarketText.Get($"连楼下卖早点的老板都在打听 {topGainer.DisplayName} 还能不能追，我是不是该先落袋一半了？",
                    $"Even the breakfast cart guy asked if {topGainer.DisplayName} still has room to run—might be time to lock in half!");
            }
            if (slot == 1 && haltedHeld != null)
            {
                listingId = haltedHeld.Id;
                key = "daily-halt/" + haltedHeld.Id;
                return MarketText.Get($"{haltedHeld.DisplayName} 到底啥时候复牌啊，我那点私房钱全锁在里头动弹不得！",
                    $"When is {haltedHeld.DisplayName} resuming trading?! Half my rainy-day stash is frozen in there!");
            }
            if (slot == 2 && bleeder != null)
            {
                listingId = bleeder.Id;
                key = "daily-loss/" + bleeder.Id;
                return MarketText.Get($"买 {bleeder.DisplayName} 的时候以为抄在半山腰，没想到地下居然还有十八层……",
                    $"Thought I bought the dip on {bleeder.DisplayName} halfway down—turns out there was a basement under the basement.");
            }
            if (slot == 3 && dividendStar != null)
            {
                listingId = dividendStar.Id;
                key = "daily-div/" + dividendStar.Id;
                return MarketText.Get($"刚发工资不敢乱折腾，定投点 {dividendStar.DisplayName} 稳稳吃月度分红，主打一个省心。",
                    $"Payday hit—skipping the hype and parking a bit in {dividendStar.DisplayName} for steady monthly dividends.");
            }
            if (slot == 4)
            {
                return MarketText.Get("午休躲茶水间偷偷刷了眼盘面，还好今天大盘没跳水，下午安心回去搬砖！",
                    "Sneaked a peek at the market in the breakroom—no sudden crash today, back to work in peace.");
            }
            return MarketText.Get("刚才打车，司机师傅拍着方向盘给我分析半天全市牛熊周期，听得我差点直接开仓……",
                "Taxi driver spent the whole ride breaking down city sector rotations—almost placed a trade before stepping out!");
        }

        private bool TryPickResidentSpeaker(out Entity household, out string senderName)
        {
            household = Entity.Null;
            senderName = string.Empty;
            if (residentAccounts.Count > 0)
            {
                int targetIndex = residentChatterCursor % residentAccounts.Count;
                residentChatterCursor++;
                int index = 0;
                foreach (Entity candidate in residentAccounts.Keys)
                {
                    if (index++ < targetIndex) continue;
                    if (TryReadResident(candidate, out _))
                    {
                        household = candidate;
                        break;
                    }
                }
                if (household == Entity.Null)
                {
                    foreach (Entity candidate in residentAccounts.Keys)
                    {
                        if (TryReadResident(candidate, out _))
                        {
                            household = candidate;
                            break;
                        }
                    }
                }
            }

            if (household == Entity.Null && !residentQuery.IsEmptyIgnoreFilter)
            {
                using var chunks = residentQuery.ToArchetypeChunkArray(Allocator.Temp);
                if (chunks.Length > 0)
                {
                    var entityType = GetEntityTypeHandle();
                    var entities = chunks[sampleCounter % chunks.Length].GetNativeArray(entityType);
                    for (int i = 0; i < Math.Min(entities.Length, 16); i++)
                    {
                        Entity candidate = entities[(sampleCounter + i) % entities.Length];
                        if (TryReadResident(candidate, out _))
                        {
                            household = candidate;
                            break;
                        }
                    }
                }
            }

            if (household == Entity.Null) return false;
            string raw = names.GetRenderedLabelName(household);
            senderName = !string.IsNullOrWhiteSpace(raw) && !raw.StartsWith("Assets.NAME[", StringComparison.Ordinal)
                ? raw
                : MarketText.Get("本地居民", "Local resident");
            return true;
        }
    }
}
