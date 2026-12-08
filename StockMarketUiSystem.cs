using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Colossal.UI.Binding;
using Game;
using Game.City;
using Game.Economy;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;
using Game.Simulation;
using Game.UI;
using Game.UI.InGame;
using Game.Common;
using Game.Companies;
using Newtonsoft.Json;
using Unity.Entities;

namespace CityStockMarket
{
    public sealed partial class StockMarketUiSystem : UISystemBase
    {
        private const string Group = "cityStockMarket";
        private const string IndustryWatchPreference = "CityStockMarket.IndustryWatch";
        private ValueBinding<string> watchedIndustries;
        private static readonly JsonSerializerSettings UiJsonSettings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore
        };
        private StockMarketSystem market;
        private RawValueBinding snapshot;
        private RawValueBinding chart;
        private RawValueBinding indexChart;
        private RawValueBinding monthlyChart;
        private RawValueBinding overview;
        private RawValueBinding businessDetail;
        private RawValueBinding news;
        private RawValueBinding branchFocus;
        private RawValueBinding reliefOffer;
        private RawValueBinding presentation;
        private RawValueBinding ipoQueue;
        private ValueBinding<string> ipoStatus;
        private RawValueBinding suspendedBrands;
        private ValueBinding<string> managementStatus;
        private CameraUpdateSystem camera;
        private SelectedInfoUISystem selectedInfo;
        private ValueBinding<string> selectedCompanyStock;
        private ValueBinding<string> openCompanyStock;
        private ValueBinding<bool> settingsPending;
        private Entity lastSelectedCompanyBuilding;
        private uint lastCompanyIndustryRevision = uint.MaxValue;
        private int companyOpenRequest;
        private CityProductionStatisticSystem production;
        private CityProductionCapacityCalculationSystem capacity;
        private ResourceSystem resources;
        private PrefabSystem prefabs;
        private ValueBinding<bool> redUp;
        private ValueBinding<bool> showNewsTicker;
        private ValueBinding<string> orderStatus;
        private ValueBinding<string> treasuryStatus;
        private ValueBinding<string> reliefStatus;
        private string reliefId = string.Empty;
        private ReliefRecipient reliefRecipient;
        private bool reliefOpen;
        private uint reliefSession;
        private (string Exchange, string Index, int View, string Locale) lastPresentation;
        private (ValuationHint Hint, double Tax, double Volatility, decimal Dividends, int Commission, int Recovery, bool Regulation, bool HighDividend)? lastRules;
        private (int Capacity, IpoThreshold Threshold, SelectionMode Mode) lastAdmission;
        private (int GlobalCap, int PerSeat, int CooldownHours, int MaxSlots) lastReliefSettings;
        private int lastReliefRequest;
        private int lastTreasuryRequest;
        private string chartId = string.Empty;
        private string monthlyChartId = string.Empty;
        private int indexRange;
        private int lastHistoryRevision;
        private int lastMonthlyRevision;
        private string businessId = string.Empty;
        private uint lastRevision;
        private bool lastDividendSetting;
        private uint lastIndustryRevision;
        private uint measuredSnapshotRevision = uint.MaxValue;
        private string focusedBrand = string.Empty;
        private Entity focusedBuilding;
        private int focusRequest;
        private int focusPosition;
        private int focusCount;
        private bool focusSucceeded;
        private readonly List<(Resource Product, bool Weighted, long Consumption, int Produced, int Capacity)> productionRows =
            new List<(Resource, bool, long, int, int)>(48);

        public override GameMode gameMode => GameMode.Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            market = World.GetOrCreateSystemManaged<StockMarketSystem>();
            production = World.GetOrCreateSystemManaged<CityProductionStatisticSystem>();
            capacity = World.GetOrCreateSystemManaged<CityProductionCapacityCalculationSystem>();
            resources = World.GetOrCreateSystemManaged<ResourceSystem>();
            prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            selectedInfo = World.GetOrCreateSystemManaged<SelectedInfoUISystem>();
            AddBinding(selectedCompanyStock = new ValueBinding<string>(Group, "selectedCompanyStock", string.Empty));
            AddBinding(openCompanyStock = new ValueBinding<string>(Group, "openCompanyStock", string.Empty));
            AddBinding(settingsPending = new ValueBinding<bool>(Group, "settingsPending", false));
            AddBinding(new TriggerBinding<string>(Group, "openSelectedCompanyStock", OnOpenSelectedCompanyStock));
            BindChaos();
            AddBinding(snapshot = BindJson("snapshot", ReadSnapshot));
            AddBinding(chart = BindJson("chart", ReadChart));
            AddBinding(indexChart = BindJson("indexChart", ReadIndexChart));
            AddBinding(monthlyChart = BindJson("monthlyChart", ReadMonthlyChart));
            AddBinding(overview = BindJson("overview", ReadOverview));
            AddBinding(ipoQueue = BindJson("ipoQueue", market.ReadIpoQueue));
            AddBinding(watchedIndustries = new ValueBinding<string>(Group, "watchedIndustries", UnityEngine.PlayerPrefs.GetString(IndustryWatchPreference, string.Empty)));
            AddBinding(new TriggerBinding<int, string, bool>(Group, "setIndustryWatch", OnSetIndustryWatch));
            AddBinding(suspendedBrands = BindJson("suspendedBrands", market.ReadSuspendedBrands));
            AddBinding(managementStatus = new ValueBinding<string>(Group, "managementStatus", string.Empty));
            AddBinding(new TriggerBinding<string, int, bool, int>(Group, "manageListing", OnManageListing));
            AddBinding(ipoStatus = new ValueBinding<string>(Group, "ipoStatus", string.Empty));
            AddBinding(new TriggerBinding<string, int, int, string>(Group, "approveIpo", OnApproveIpo));
            AddBinding(businessDetail = BindJson("businessDetail", ReadBusinessDetail));
            AddBinding(news = BindJson("news", ReadNews));
            AddBinding(branchFocus = BindJson("branchFocus", ReadBranchFocus));
            AddBinding(reliefOffer = BindJson("reliefOffer", ReadReliefOffer));
            AddBinding(presentation = BindJson("presentation", () => new
            {
                exchange = Mod.ExchangeTitleSuffix, index = Mod.IndexTitleSuffix, view = Mod.DefaultMarketView, locale = MarketText.Locale
            }));
            AddBinding(redUp = new ValueBinding<bool>(Group, "redUp", Mod.RedUp));
            AddBinding(showNewsTicker = new ValueBinding<bool>(Group, "showNewsTicker", Mod.ShowNewsTicker));
            AddBinding(orderStatus = new ValueBinding<string>(Group, "orderStatus", string.Empty));
            AddBinding(treasuryStatus = new ValueBinding<string>(Group, "treasuryStatus", string.Empty));
            AddBinding(reliefStatus = new ValueBinding<string>(Group, "reliefStatus", string.Empty));
            AddBinding(new TriggerBinding<string>(Group, "selectChart", OnChartSelection));
            AddBinding(new TriggerBinding<int>(Group, "selectIndexRange", OnSelectIndexRange));
            AddBinding(new TriggerBinding<string>(Group, "selectMonthlyChart", OnSelectMonthlyChart));
            AddBinding(new TriggerBinding<string>(Group, "selectBusiness", OnBusinessSelection));
            AddBinding(new TriggerBinding<string, int, int, string>(Group, "trade", OnTrade));
            AddBinding(new TriggerBinding<string, int, int, string>(Group, "liquidateHalted", OnLiquidateHalted));
            AddBinding(new TriggerBinding<string, string>(Group, "renameListing", OnRenameListing));
            AddBinding(new TriggerBinding<string, int, bool>(Group, "focusBranch", OnFocusBranch));
            AddBinding(new TriggerBinding<int, bool, int>(Group, "transferTreasury", OnTreasuryTransfer));
            AddBinding(new TriggerBinding<string, bool>(Group, "selectRelief", OnSelectRelief));
            AddBinding(new TriggerBinding<string, int, bool, int>(Group, "payRelief", OnPayRelief));
        }

        private void OnSetIndustryWatch(int sectorValue, string product, bool watched)
        {
            var sector = (Sector)sectorValue;
            if (sector == Sector.Storage || string.IsNullOrEmpty(product) || product == StockMarketSystem.SectorTotal ||
                product.IndexOfAny(new[] { ',', ':' }) >= 0 || !market.Industries.ContainsKey((sector, product)))
                return;

            var values = new HashSet<string>(
                UnityEngine.PlayerPrefs.GetString(IndustryWatchPreference, string.Empty)
                    .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            string key = FormattableString.Invariant($"{sectorValue}:{product}");
            bool changed = watched ? values.Add(key) : values.Remove(key);
            if (!changed)
                return;

            string updated = string.Join(",", values.OrderBy(value => value, StringComparer.Ordinal));
            UnityEngine.PlayerPrefs.SetString(IndustryWatchPreference, updated);
            UnityEngine.PlayerPrefs.Save();
            watchedIndustries.Update(updated);
        }

        private RawValueBinding BindJson(string name, Func<object> read) =>
            // 字符串由托管代码编码，Cohtml 只负责转发，避免原生 TypeEnd 处理嵌套对象。
            new RawValueBinding(Group, name + "Json", writer =>
            {
                bool measure = name == "snapshot" && Mod.BenchmarkMode == "calibration" && market.HasIndustrySample &&
                    measuredSnapshotRevision != market.IndustryRevision;
                long start = measure ? Stopwatch.GetTimestamp() : 0;
                string json = JsonConvert.SerializeObject(read(), UiJsonSettings);
                if (measure)
                {
                    double elapsed = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                    measuredSnapshotRevision = market.IndustryRevision;
                    Mod.Log.Info($"界面快照校准 上市={market.Book.Listings.Count} 字节={Encoding.UTF8.GetByteCount(json)} 序列化毫秒={elapsed:F3}。");
                }
                writer.Write(json);
            });

        private void OnRenameListing(string id, string alias)
        {
            if (!market.ChaosAvailable) return;
            if (market.Book.TrySetAlias(id, alias))
                snapshot.Update();
        }

        private void OnFocusBranch(string id, int request, bool cycle)
        {
            Entity last = cycle && id == focusedBrand ? focusedBuilding : Entity.Null;
            focusedBrand = id ?? string.Empty;
            focusRequest = request;
            focusedBuilding = market.FindNextBranch(focusedBrand, last, out focusPosition, out focusCount);
            var orbit = camera.orbitCameraController;
            focusSucceeded = focusedBuilding != Entity.Null && orbit != null;
            if (focusSucceeded)
            {
                orbit.followedEntity = focusedBuilding;
                orbit.TryMatchPosition(camera.activeCameraController);
                camera.activeCameraController = orbit;
            }
            branchFocus.Update();
        }

        private object ReadBranchFocus() => new
        {
            request = focusRequest,
            position = focusPosition,
            count = focusCount,
            succeeded = focusSucceeded
        };

        protected override void OnUpdate()
        {
            if (chaosAvailable.value != market.ChaosAvailable) chaosAvailable.Update(market.ChaosAvailable);
            UpdateSelectedCompanyStock();
            settingsPending.Update(!market.Settings.Matches(Mod.ReadMarketSettings()));
            redUp.Update(Mod.RedUp);
            showNewsTicker.Update(Mod.ShowNewsTicker);
            string locale = MarketText.Locale;
            bool languageChanged = lastPresentation.Locale != null && lastPresentation.Locale != locale;
            var titles = (Mod.ExchangeTitleSuffix, Mod.IndexTitleSuffix, Mod.DefaultMarketView, locale);
            if (lastPresentation != titles)
            {
                lastPresentation = titles;
                presentation.Update();
            }
            var rules = market.Settings.Rules;
            bool rulesChanged = lastRules != rules.Signature;
            lastRules = rules.Signature;
            if (languageChanged)
            {
                market.News.ClearHeadlineText();
                news.Update();
            }
            if (languageChanged)
            {
                snapshot.Update();
                overview.Update();
                if (reliefId.Length != 0) reliefOffer.Update();
                ipoQueue.Update();
                if (indexRange != 0) indexChart.Update();
            }
            if (ResetReliefSession())
            {
                reliefStatus.Update(string.Empty);
                reliefOffer.Update();
            }
            var admission = (market.Settings.Admission.Capacity, market.Settings.Admission.Threshold, market.Settings.Admission.Mode);
            bool newAdmission = lastAdmission != admission;
            if (newAdmission) lastAdmission = admission;
            var reliefSettings = (market.Settings.Funding.GlobalCap, market.Settings.Funding.PerSeat,
                market.Settings.Funding.CooldownHours, market.Settings.Funding.MaxSlots);
            bool newReliefSettings = lastReliefSettings != reliefSettings;
            if (newReliefSettings) lastReliefSettings = reliefSettings;
            if (lastHistoryRevision != market.History.Revision)
            {
                lastHistoryRevision = market.History.Revision;
                if (indexRange != 0) indexChart.Update();
            }
            if (lastMonthlyRevision != market.History.MonthlyRevision)
            {
                lastMonthlyRevision = market.History.MonthlyRevision;
                if (monthlyChartId.Length != 0) monthlyChart.Update();
            }
            bool newIndustry = lastIndustryRevision != market.IndustryRevision;
            if (newIndustry || newAdmission)
            {
                overview.Update();
                ipoQueue.Update();
                suspendedBrands.Update();
            }
            if (newIndustry)
            {
                lastIndustryRevision = market.IndustryRevision;
                news.Update();
                if (businessId.Length != 0)
                    businessDetail.Update();
            }
            if (reliefId.Length != 0 && (newIndustry || newReliefSettings))
            {
                if (newReliefSettings && reliefOpen && reliefRecipient.Company == Entity.Null)
                    reliefRecipient = market.SelectReliefRecipient(reliefId);
                reliefOffer.Update();
            }
            bool dividendSetting = market.Settings.DividendsEnabled;
            if (lastRevision == market.Revision && lastDividendSetting == dividendSetting && !rulesChanged)
                return;

            lastRevision = market.Revision;
            lastDividendSetting = dividendSetting;
            snapshot.Update();
            chart.Update();
        }

        private void UpdateSelectedCompanyStock()
        {
            Entity building = selectedInfo.selectedEntity;
            if (lastSelectedCompanyBuilding == building && lastCompanyIndustryRevision == market.IndustryRevision) return;
            lastSelectedCompanyBuilding = building;
            lastCompanyIndustryRevision = market.IndustryRevision;
            selectedCompanyStock.Update(FindSelectedCompanyStock());
        }

        private string FindSelectedCompanyStock()
        {
            Entity building = selectedInfo.selectedEntity;
            if (building == Entity.Null || !EntityManager.Exists(building) || EntityManager.HasComponent<Deleted>(building)
                || !CompanyUIUtils.HasCompany(EntityManager, building, selectedInfo.selectedPrefab, out Entity company)
                || company == Entity.Null || EntityManager.HasComponent<Deleted>(company)
                || !EntityManager.HasComponent<CompanyData>(company))
                return string.Empty;

            Entity brand = EntityManager.GetComponentData<CompanyData>(company).m_Brand;
            return prefabs.TryGetPrefab(brand, out BrandPrefab prefab) &&
                market.Book.Listings.Exists(listing => listing.Id == prefab.name) ? prefab.name : string.Empty;
        }

        private void OnOpenSelectedCompanyStock(string id)
        {
            if (string.IsNullOrEmpty(id) || id != FindSelectedCompanyStock()) return;
            openCompanyStock.Update($"{++companyOpenRequest}|{id}");
        }

        private object ReadNews() => new
        {
            sampled = market.HasIndustrySample,
            localBrands = market.LocalBrandCount,
            listed = market.Book.Listings.Count,
            open = market.News.OpenStocks,
            headlines = market.News.Headlines.Select(headline => new
            {
                id = headline.Id,
                kind = headline.Kind,
                age = market.News.SampleAge(headline),
                listingId = headline.ListingId ?? string.Empty,
                sender = headline.SenderName ?? string.Empty,
                text = headline.Text
            })
        };

        private void OnBusinessSelection(string id)
        {
            string requested = id ?? string.Empty;
            if (businessId == requested)
                return;

            businessId = requested;
            businessDetail.Update();
        }

        private object ReadBusinessDetail()
        {
            // 只向已展开的个股传输细分营业点，报价变化不重发构成数据。
            Listing listing = market.Book.Listings.Find(item => item.Id == businessId);
            return new
            {
                id = listing?.Id ?? string.Empty,
                products = listing?.BusinessProducts.Select(product => new
                {
                    sector = (int)product.Key.Sector,
                    product = product.Key.Product,
                    workers = product.Value.Workers,
                    locations = product.Value.Locations
                }) ?? Enumerable.Empty<object>()
            };
        }

        private void OnChartSelection(string id)
        {
            string requested = id ?? string.Empty;
            if (chartId == requested)
                return;

            chartId = requested;
            chart.Update();
        }

        private void OnSelectIndexRange(int range)
        {
            if (range < 0 || range > 2 || indexRange == range) return;
            indexRange = range;
            indexChart.Update();
        }

        private void OnSelectMonthlyChart(string id)
        {
            if (string.Equals(id, monthlyChartId, StringComparison.Ordinal)) return;
            monthlyChartId = market.Book.Listings.Exists(listing => listing.Id == id) ? id : string.Empty;
            monthlyChart.Update();
        }

        private object ReadIndexChart()
        {
            MarketHistory history = market.History;
            var points = indexRange == 1 ? history.Recent : indexRange == 2 ? history.Monthly : Array.Empty<HistoryPoint>();
            var breakdown = history.CurrentBreakdown;
            return new
            {
                range = indexRange,
                valid = history.CurrentValid,
                baseline = history.HasBaseline,
                progress = new
                {
                    workers = market.TotalWorkers, locations = market.TotalLocations, reporting = market.TotalReportingLocations,
                    minWorkers = MarketHistory.MinBaselineWorkers, minLocations = MarketHistory.MinBaselineLocations,
                    minReporting = MarketHistory.MinBaselineReporting
                },
                periodsPerYear = market.HistoryPeriodsPerYear,
                latest = history.Recent.Count > 0 ? history.Recent[history.Recent.Count - 1].Value : 0,
                change = history.CurrentChange,
                firstScoreAfterLoad = history.CurrentValid && history.Recent.Count > 1 && !history.CurrentChange.HasValue,
                breakdown = breakdown.HasValue ? new
                {
                    scale = breakdown.Value.Scale, quality = breakdown.Value.Quality, margin = breakdown.Value.Margin,
                    utilization = breakdown.Value.Utilization, breadth = breakdown.Value.Breadth
                } : null,
                listed = market.Book.Listings.Count,
                points = points.Select(point => new[] { point.Month, point.Value, point.Listed })
            };
        }

        private object ReadMonthlyChart() => new
        {
            id = monthlyChartId,
            periodsPerYear = market.HistoryPeriodsPerYear,
            points = market.History.Prices(market.Book.Listings.Find(listing => listing.Id == monthlyChartId)?.Ticker ?? 0)
                .Select(point => new[] { point.Month, point.Value })
        };

        private void OnManageListing(string id, int ticker, bool restore, int request)
        {
            if (!market.ChaosAvailable) return;
            string receipt = market.ManageListing(id, ticker, restore);
            snapshot.Update();
            overview.Update();
            ipoQueue.Update();
            suspendedBrands.Update();
            news.Update();
            managementStatus.Update($"{request}|{receipt}");
        }

        private void OnApproveIpo(string id, int suggested, int issuePrice, string order)
        {
            if (!market.ChaosAvailable) return;
            int separator = order?.IndexOf('|') ?? -1;
            if (separator <= 0 || !int.TryParse(order.Substring(0, separator), out int request)) return;
            string receipt = market.ApproveIpo(id, suggested, issuePrice, order.Substring(separator + 1));
            ipoQueue.Update();
            snapshot.Update();
            ipoStatus.Update($"{request}|{receipt}");
        }

        private void OnLiquidateHalted(string id, int shares, int quotedPrice, string order)
        {
            if (!market.ChaosAvailable) return;
            if (!TryReadOrder(order, true, out _, out int commission, out int recovery)) return;

            var rules = market.Settings.Rules;
            string receipt = rules.MatchesLiquidation(commission, recovery)
                ? market.LiquidateHalted(id, shares, quotedPrice, rules)
                : MarketText.Get("清算条件或费率已更新，请核对后重新确认。", "Liquidation terms or fees have changed. Review the updated amount before confirming.");
            orderStatus.Update(order + "|" + receipt);
            snapshot.Update();
        }

        private void OnTrade(string id, int quantity, int quotedPrice, string order)
        {
            if (!market.ChaosAvailable) return;
            if (!TryReadOrder(order, false, out char action, out int commission, out _)) return;

            var rules = market.Settings.Rules;
            string receipt = rules.MatchesTrade(commission)
                ? market.ExecuteSpotTrade(id, quantity, quotedPrice, action == 'B', commission)
                : MarketText.Get("交易规则已变化，请核对最新金额后再确认。", "Trading rules changed. Review the updated amount before confirming.");
            Mod.Log.Info($"交易回执 {order} {receipt}");
            orderStatus.Update(order + "|" + receipt);
            news.Update();
            snapshot.Update();
            if (reliefOpen) reliefOffer.Update();
        }

        private static bool TryReadOrder(string order, bool liquidation, out char action, out int commission, out int recovery)
        {
            action = default;
            commission = recovery = 0;
            if (string.IsNullOrEmpty(order) || order.Length > 48) return false;
            var parts = order.Split(':');
            if (parts.Length != (liquidation ? 4 : 3) || parts[0].Length != 1
                || !long.TryParse(parts[1], out _) || !int.TryParse(parts[2], out commission))
                return false;

            action = parts[0][0];
            return liquidation ? action == 'L' && int.TryParse(parts[3], out recovery) : action is 'B' or 'S';
        }

        private void OnTreasuryTransfer(int amount, bool deposit, int request)
        {
            if (!market.ChaosAvailable) return;
            if (ResetReliefSession()) reliefStatus.Update(string.Empty);
            if (request <= lastTreasuryRequest) return;
            lastTreasuryRequest = request;
            string message = market.TransferTreasuryFunds(amount, deposit);
            snapshot.Update();
            treasuryStatus.Update($"{request}|{message}");
            if (reliefOpen) reliefOffer.Update();
        }

        private void OnSelectRelief(string id, bool open)
        {
            if (ResetReliefSession()) reliefStatus.Update(string.Empty);
            reliefId = id ?? string.Empty;
            reliefOpen = open && reliefId.Length > 0;
            reliefRecipient = reliefOpen ? market.SelectReliefRecipient(reliefId) : default;
            reliefOffer.Update();
        }

        private bool ResetReliefSession()
        {
            if (reliefSession == market.ReliefSession) return false;
            reliefSession = market.ReliefSession;
            reliefRecipient = default;
            reliefId = string.Empty;
            reliefOpen = false;
            lastReliefRequest = 0;
            lastTreasuryRequest = 0;
            treasuryStatus.Update(string.Empty);
            return true;
        }

        private object ReadReliefOffer() => market.ReadReliefOffer(reliefId, reliefRecipient, reliefOpen);

        private void OnPayRelief(string id, int amount, bool fromTreasury, int request)
        {
            if (!market.ChaosAvailable) return;
            if (request <= lastReliefRequest) return;
            lastReliefRequest = request;
            string receipt = reliefSession == market.ReliefSession && reliefOpen && id == reliefId
                ? market.PayCashRelief(id, reliefRecipient, amount, fromTreasury)
                : MarketText.Get("请重新打开该品牌的定向投资面板。", "Please reopen funding for this brand.");
            snapshot.Update();
            reliefOffer.Update();
            news.Update();
            reliefStatus.Update($"{request}|{receipt}");
        }

        private object ReadSnapshot()
        {
            var rules = market.Settings.Rules;
            var dividendMultiplier = market.EffectiveDividendMultiplier;
            var highDividendScale = market.EffectiveHighDividendScale;
            return new
            {
                cash = market.Book.Cash,
                cashLimit = MarketBook.CashLimit,
                commissionBasisPoints = rules.CommissionBps,
                liquidationRecoveryPercent = rules.RecoveryPercent,
                valuationHint = (int)rules.Hint,
                hardListingLimit = MarketBook.ListingLimit,
                orderLimit = market.CurrentStageRules.SpotOrderLimit,
                positionLimit = MarketBook.PositionLimit,
                aliasLimit = MarketBook.AliasLimit,
                dividendsEnabled = market.Settings.DividendsEnabled,
                regulationEnabled = market.IsRegulationActive,
                sentiment = market.ReadSentiment(),
                regulatory = market.ReadRegulatory(),
                dividend = market.LastDividend is { } dividend ? new
                {
                    month = dividend.Month, stocks = dividend.PaidStocks, eligible = dividend.EligibleStocks,
                    amount = dividend.PaidCents, cashLimited = dividend.CashLimited
                } : null,
                treasury = ReadTreasury(),
                finance = market.ReadChaos(),
                listings = market.Book.Listings.Select(listing => ReadListing(
                    listing, rules.Hint, dividendMultiplier, highDividendScale, market.Settings.DividendsEnabled, market.SamplesUntilEarnings(listing.Ticker)))
            };
        }

        private object ReadTreasury()
        {
            bool ready = market.TryReadCityMoney(out PlayerMoney money) && market.Book.FundsInitialized;
            bool hasLoan = market.TryReadMunicipalLoan(out int loanAmount, out int creditLimit, out float dailyInterestRate, out int dailyPayment);
            double debtRatio = hasLoan ? ChaosDynamics.MunicipalDebtRatio(loanAmount, creditLimit) : 0.0;
            int creditTier = hasLoan ? ChaosDynamics.CreditTier(debtRatio) : 0;
            int financeFeeBps = hasLoan ? ChaosDynamics.BrokerFinanceFeeBps(debtRatio) : ChaosDynamics.BaseFinanceFeeBps;
            return new
            {
                ready,
                unlimited = ready && money.m_Unlimited,
                cityCash = ready && !money.m_Unlimited ? money.money : 0,
                returnable = ready && !money.m_Unlimited ? market.Book.WithdrawableCash / 100L : 0L,
                investmentRoom = Math.Max(0, MarketBook.CashLimit - market.Book.Cash) / 100L,
                max = PlayerMoney.kMaxMoney,
                loanAmount,
                creditLimit,
                debtRatio = Math.Round(debtRatio * 100.0, 1),
                dailyInterestRate = Math.Round(dailyInterestRate * 100.0, 2),
                dailyPayment,
                creditTier,
                financeFeeBps
            };
        }

        private object ReadOverview()
        {
            bool? fishingAvailable = null;
            if (market.HasIndustrySample && prefabs.TryGetPrefab(new PrefabID(nameof(CompanyPrefab), "Industrial_FishExtractor"), out PrefabBase fishing))
                fishingAvailable = prefabs.IsAvailable(fishing);
            CollectProduction();

            return new
            {
                sampled = market.HasIndustrySample,
                localBrands = market.LocalBrandCount,
                listingLimit = market.Settings.Admission.Capacity,
                ipoThreshold = (int)market.Settings.Admission.Threshold,
                manualIpo = market.Settings.ApprovalMode == IpoApprovalMode.Manual,
                selectionMode = (int)market.Settings.Admission.Mode,
                quotas = market.Settings.Admission.Mode == SelectionMode.Balanced ? MarketAdmission.Quotas(market.Settings.Admission.Capacity) : Array.Empty<int>(),
                marketSummary = ReadMarketSummary(),
                fishingAvailable,
                industries = market.Industries.Select(entry => new
                {
                    sector = (int)entry.Key.Sector,
                    product = entry.Key.Product,
                    localBrands = entry.Value.LocalBrands,
                    listedBrands = entry.Value.ListedBrands,
                    locations = entry.Value.Locations,
                    workers = entry.Value.Workers
                }),
                businesses = market.Book.Listings.Select(listing => new
                {
                    id = listing.Id,
                    sectors = listing.Business.Select(activity => new[] { activity.Workers, activity.Locations })
                }),
                production = productionRows.Select(row => new
                {
                    product = row.Product.ToString(),
                    weighted = row.Weighted,
                    consumption = row.Consumption,
                    production = row.Produced,
                    capacity = row.Capacity
                })
            };
        }

        private object ReadMarketSummary()
        {
            if (!market.HasIndustrySample) return null;
            var listed = market.Book.Listings;
            var operating = listed.Where(stock => stock.Locations > 0).ToArray();
            var reporting = operating.Where(stock => stock.ReportingLocations > 0).ToArray();
            return new
            {
                stage = market.MarketStage,
                clues = ReadEconomyClues(reporting),
                brands = market.LocalBrandCount,
                workers = market.TotalWorkers,
                locations = market.TotalLocations,
                income = market.TotalIncome,
                profit = market.TotalProfit,
                reports = market.TotalReportingLocations,
                profitable = reporting.Count(stock => stock.Profit > 0),
                unprofitable = reporting.Count(stock => stock.Profit < 0),
                sectors = IndustryCatalog.Products.Keys.Select(sector =>
                {
                    market.Industries.TryGetValue((sector, StockMarketSystem.SectorTotal), out IndustrySummary industry);
                    var members = reporting.Where(stock => stock.Sector == sector && stock.Income > 0).ToArray();
                    var quotes = listed.Where(stock => stock.Sector == sector && stock.Active && stock.History.Count > 0).ToArray();
                    return new
                    {
                        sector = (int)sector, workers = industry?.Workers ?? 0, listed = industry?.ListedBrands ?? 0,
                        margin = members.Length > 0 ? (double?)(100d * members.Average(stock => StockValuation.ProfitMargin(stock.Profit, stock.Income))) : null,
                        change = quotes.Length > 0 ? (double?)quotes.Average(PeriodChange) : null
                    };
                }),
                leaders = operating.OrderByDescending(stock => stock.Workers).ThenBy(stock => stock.Id, StringComparer.Ordinal).Take(3)
                    .Select(stock => new { id = stock.Id, name = stock.DisplayName, workers = stock.Workers }),
                warnings = reporting.Where(stock => stock.Profit < 0).OrderBy(stock => stock.Profit).ThenBy(stock => stock.Id, StringComparer.Ordinal).Take(3)
                    .Select(stock => new { id = stock.Id, name = stock.DisplayName, profit = stock.Profit })
            };
        }

        private static double PeriodChange(Listing stock) => 100d * ((double)stock.Price / stock.History[stock.History.Count - 1].Open - 1);

        private List<object> ReadEconomyClues(Listing[] reporting)
        {
            var clues = new List<object>(3);
            double largestGap = 0;
            Sector? shortageSector = null;
            Resource shortage = default;
            foreach (var row in productionRows)
            {
                if (row.Consumption <= 0 || row.Produced >= row.Consumption) continue;
                double gap = (row.Consumption - row.Produced) / (double)row.Consumption;
                if (gap < .20 || gap <= largestGap || !(IndustryCatalog.ProductionSector(row.Product) is Sector sector)) continue;
                largestGap = gap;
                shortageSector = sector;
                shortage = row.Product;
            }
            if (shortageSector is Sector industry)
                clues.Add(new { kind = "supply", sector = (int)industry, product = shortage.ToString(), gap = largestGap });

            long jobs = market.TotalCapacity;
            long workers = market.TotalOperatingWorkers;
            if (jobs >= 20 && workers / (double)jobs < .75)
                clues.Add(new { kind = "workforce", workers, jobs });

            Sector? strainedSector = null;
            double lowestMargin = 0;
            double averageTax = 0;
            foreach (var industryGroup in reporting.Where(stock => stock.Income > 0 && stock.Valuation.HasValue).GroupBy(stock => stock.Sector))
            {
                double margin = industryGroup.Average(stock => StockValuation.ProfitMargin(stock.Profit, stock.Income));
                if (margin >= lowestMargin) continue;
                double tax = industryGroup.Average(stock => stock.Valuation.Value.TaxRate);
                if (tax <= 12) continue;
                lowestMargin = margin;
                averageTax = tax;
                strainedSector = industryGroup.Key;
            }
            if (strainedSector is Sector strained)
                clues.Add(new { kind = "tax", sector = (int)strained, tax = averageTax, margin = lowestMargin });

            return clues;
        }

        private void CollectProduction()
        {
            // 复用原版生产面板的已发布快照，不为看板另外跑生产计算。
            productionRows.Clear();
            if (!market.HasIndustrySample)
                return;
            var volumes = production.GetConsumptionProductions();
            if (!volumes.IsCreated) return;

            var resourcePrefabs = resources.GetPrefabs();
            var iterator = ResourceIterator.GetIterator();
            while (iterator.Next())
            {
                Resource resource = iterator.resource;
                if (!prefabs.TryGetPrefab(resourcePrefabs[resource], out ResourcePrefab prefab) ||
                    (!prefab.m_IsProduceable && !prefab.m_IsMaterial && !prefab.m_IsLeisure))
                    continue;
                int index = EconomyUtils.GetResourceIndex(resource);
                if (index < 0 || index >= volumes.Length)
                    continue;
                var volume = volumes[index];
                if (!prefab.TryGet<UIProductionLinks>(out var links))
                    continue;

                long consumption = Math.Abs((long)volume.x) + Math.Abs((long)production.GetCityResourceUsages(
                    CityProductionStatisticSystem.CityResourceUsage.Consumer.ServiceUpkeep, resource));
                if (links.m_FinalConsumers != null)
                {
                    foreach (UIProductionLinkPrefab link in links.m_FinalConsumers)
                    {
                        if (link != null)
                            consumption += Math.Abs((long)production.GetCityResourceUsages(ResolveConsumer(link), resource));
                    }
                }
                productionRows.Add((resource, prefab.m_Weight > 0, consumption, volume.y, capacity.GetProductionCapacity(resource)));
            }

        }

        private static CityProductionStatisticSystem.CityResourceUsage.Consumer ResolveConsumer(UIProductionLinkPrefab link)
        {
            // 与原版生产面板的终端用途映射一致。
            return link.m_Type.ToString() switch
            {
                "Upkeep" => CityProductionStatisticSystem.CityResourceUsage.Consumer.LevelUp,
                "Industry" => CityProductionStatisticSystem.CityResourceUsage.Consumer.Industrial,
                "Offices" => CityProductionStatisticSystem.CityResourceUsage.Consumer.Office,
                "Commerce" => CityProductionStatisticSystem.CityResourceUsage.Consumer.Commercial,
                "Heating" => CityProductionStatisticSystem.CityResourceUsage.Consumer.Heating,
                "Consumers" => CityProductionStatisticSystem.CityResourceUsage.Consumer.Citizens,
                _ => CityProductionStatisticSystem.CityResourceUsage.Consumer.Retail
            };
        }

        private static object ReadListing(Listing listing, ValuationHint hint, decimal dividendMultiplier, bool highDividendScale, bool dividendsEnabled, int samplesUntilEarnings) => new
        {
            id = listing.Id,
            name = listing.DisplayName,
            gameName = listing.Name,
            alias = listing.Alias,
            ticker = listing.Ticker,
            sector = (int)listing.Sector,
            product = listing.Product,
            price = listing.Price,
            open = listing.History.Count > 0 ? listing.History[listing.History.Count - 1].Open : 0,
            locations = listing.Locations,
            workers = listing.Workers,
            capacity = listing.Capacity,
            profit = listing.Profit,
            reports = listing.ReportingLocations,
            monthlyDividendRate = dividendsEnabled ? (decimal?)(100m * MarketBook.MonthlyDividendRate(listing, dividendMultiplier, highDividendScale)) : null,
            active = listing.Active,
            status = (int)listing.Status,
            delistingWarning = listing.HasDelistingWarning,
            haltReview = listing.Status == ListingStatus.Halted && listing.Shares > 0 ? (int?)listing.Review : null,
            remainingClearanceSamples = listing.Status == ListingStatus.Halted && listing.Shares > 0 && listing.Review == HaltReview.ConfirmingAbsence
                ? (int?)Math.Max(0, MarketBook.WarningSamples - listing.HaltedSamples) : null,
            exemptFromSlots = listing.ExemptFromActiveSlots,
            shares = listing.Shares,
            cost = listing.Cost,
            fairPrice = hint == ValuationHint.Exact && listing.Active && listing.FairPrice > 0 ? (int?)listing.FairPrice : null,
            valuationBand = hint == ValuationHint.Band && listing.Active && listing.FairPrice > 0 ? (int?)MarketRules.ValuationBand(listing.Price, listing.FairPrice) : null,
            operatingMargin = listing.ReportingLocations > 0 && listing.Income > 0 ? (double?)StockValuation.ProfitMargin(listing.Profit, listing.Income) : null,
            income = hint == ValuationHint.None && listing.ReportingLocations > 0 ? (long?)listing.Income : null,
            shockKind = listing.ShockKind,
            shockPct = Math.Abs(listing.ActiveShock) >= 0.005 ? (double?)Math.Round(listing.ActiveShock * 100.0, 1) : null,
            earningsSurprise = listing.EarningsReportCount > 0 ? (double?)Math.Round(listing.LastEarningsSurprise * 100.0, 1) : null,
            shortCrowding = Math.Round(listing.ShortCrowding * 100.0, 0),
            squeezing = listing.SqueezeTicks > 0,
            orderPressure = listing.RecentOrderPressure,
            samplesUntilEarnings,
            valuation = ReadValuation(listing.Valuation, hint)
        };

        private object ReadChart()
        {
            // 完整 K 线只为正在查看的股票序列化。
            Listing selected = market.Book.Listings.Find(listing => listing.Id == chartId);
            return new
            {
                id = selected?.Id ?? string.Empty,
                bars = selected?.History.Select(bar => new[] { bar.Open, bar.High, bar.Low, bar.Close })
                    ?? Enumerable.Empty<int[]>()
            };
        }

        private static object ReadValuation(ValuationEstimate? valuation, ValuationHint hint)
        {
            if (!(valuation is ValuationEstimate estimate)) return null;
            return new
            {
                locationChange = estimate.LocationChange,
                workerChange = estimate.WorkerChange,
                utilization = estimate.Utilization,
                margin = estimate.Margin,
                taxRate = estimate.TaxRate,
                neutralTaxRate = hint == ValuationHint.Exact ? (double?)StockValuation.NeutralTaxRate : null,
                taxAdjustment = hint == ValuationHint.Exact ? (double?)estimate.TaxAdjustment : null
            };
        }
    }
}
