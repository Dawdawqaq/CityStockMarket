using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Events;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace CityStockMarket
{
    internal sealed class IndustrySummary
    {
        internal int LocalBrands;
        internal int Locations;
        internal int Workers;
        internal int ListedBrands;
    }

    public sealed partial class StockMarketSystem : GameSystemBase, IDefaultSerializable
    {
        private const uint MarketInterval = 4096;
        private const uint QuoteInterval = 512;
        private EntityQuery companyQuery;
        private EntityQuery historyClock;
        private EntityQuery historyTimeSettings;
        private EntityQuery calibrationEconomy;
        private SimulationSystem simulation;
        private CitySystem citySystem;
        private TaxSystem taxSystem;
        private PrefabSystem prefabs;
        private NameSystem names;
        private LoanSystem loanSystem;
        private NativeParallelHashMap<Entity, BrandStatistics> results;
        private NativeParallelHashSet<Entity> activeBrands;
        private NativeParallelHashMap<BrandIndustryKey, IndustryActivity> productResults;
        private NativeParallelHashMap<BranchKey, BranchSize> branchResults;
        private NativeArray<int> taxSnapshot;
        private JobHandle samplingJob;
        private bool sampling;
        private bool cityReady;
        private bool sampled;
        private bool reportedSnapshot;
        private uint lastUpdateFrame;
        private int sampleMonth;
        internal MarketSettingsSnapshot Settings { get; private set; }
        private decimal monthDividendCap;
        private bool monthHighDividendScale;
        internal decimal EffectiveDividendMultiplier => Math.Min(monthDividendCap, Settings.Rules.DividendMultiplier);
        internal bool EffectiveHighDividendScale => monthHighDividendScale && Settings.Rules.HighDividendScale;

        private void ObserveRules(MarketRules rules)
        {
            monthDividendCap = Math.Min(monthDividendCap, rules.DividendMultiplier);
            monthHighDividendScale = monthHighDividendScale && rules.HighDividendScale;
        }
        private uint lastQuoteFrame;
        private readonly Dictionary<string, MarketCandidate> candidates = new Dictionary<string, MarketCandidate>(256);
        private readonly Dictionary<Entity, string> candidateIds = new Dictionary<Entity, string>(256);
        private readonly Dictionary<(Entity Brand, Sector Sector), IndustryActivity> sectorActivity = new Dictionary<(Entity, Sector), IndustryActivity>(256);
        private readonly Dictionary<string, Listing> listedById = new Dictionary<string, Listing>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<(Entity Building, BranchSize Size)>> branchSites =
            new Dictionary<string, List<(Entity, BranchSize)>>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, MarketCandidate>> candidateOrder = new List<KeyValuePair<string, MarketCandidate>>(256);
        private readonly Dictionary<(Sector Sector, string Product), IndustrySummary> industries = new Dictionary<(Sector, string), IndustrySummary>();
        private readonly HashSet<(Sector Sector, string Product)> primaryListings = new HashSet<(Sector, string)>();
        private readonly HashSet<(Sector Sector, string Id)> sectorBrands = new HashSet<(Sector, string)>();
        private readonly HashSet<(Sector Sector, Resource Product, string Id)> productBrands = new HashSet<(Sector, Resource, string)>();
        private readonly HashSet<string> localBrands = new HashSet<string>(StringComparer.Ordinal);
        private readonly ChirperBridge chirper = new ChirperBridge();
        private readonly MarketMilestones milestones = new MarketMilestones();
        internal const string SectorTotal = "*";

        private struct MarketCandidate
        {
            internal Entity Brand;
            internal BrandStatistics Statistics;
            internal Sector Sector;
            internal string Product;
            internal string PreviousProduct;
            internal Resource ProductResource;
            internal IndustryActivity ProductActivity;
        }

        internal MarketBook Book { get; } = new MarketBook();
        internal MarketHistory History { get; private set; }
        internal int HistoryPeriodsPerYear { get; private set; } = 12;
        internal MarketNews News { get; } = new MarketNews();
        internal IReadOnlyDictionary<(Sector Sector, string Product), IndustrySummary> Industries => industries;
        internal int LocalBrandCount => localBrands.Count;
        internal bool HasIndustrySample => reportedSnapshot;
        internal uint IndustryRevision { get; private set; }
        internal uint Revision { get; private set; }
        internal uint ReliefSession => reliefSession;
        internal long TotalWorkers { get; private set; }
        internal long TotalOperatingWorkers { get; private set; }
        internal long TotalCapacity { get; private set; }
        internal long TotalLocations { get; private set; }
        internal long TotalIncome { get; private set; }
        internal long TotalProfit { get; private set; }
        internal int TotalReportingLocations { get; private set; }
        internal int CityPopulation
        {
            get
            {
                Entity city = citySystem.City;
                return cityReady && city != Entity.Null && EntityManager.HasComponent<Population>(city)
                    ? EntityManager.GetComponentData<Population>(city).m_Population
                    : 0;
            }
        }
        internal ChaosStageRules CurrentStageRules =>
            ChaosDynamics.StageFor(History.HasBaseline, CityPopulation, TotalWorkers, Book.Listings.Count);
        internal int MarketStage => CurrentStageRules.Stage;
        internal DividendSettlement? LastDividend { get; private set; }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 128;

        private DelistingSaveSystem delistingSave;

        protected override void OnCreate()
        {
            base.OnCreate();
            simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            citySystem = World.GetOrCreateSystemManaged<CitySystem>();
            taxSystem = World.GetOrCreateSystemManaged<TaxSystem>();
            prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            names = World.GetOrCreateSystemManaged<NameSystem>();
            loanSystem = World.GetOrCreateSystemManaged<LoanSystem>();
            History = World.GetOrCreateSystemManaged<MarketHistorySaveSystem>().History;
            delistingSave = World.GetOrCreateSystemManaged<DelistingSaveSystem>();
            chaosSave = World.GetOrCreateSystemManaged<ChaosSaveSystem>();
            historyClock = GetEntityQuery(ComponentType.ReadOnly<TimeData>());
            historyTimeSettings = GetEntityQuery(ComponentType.ReadOnly<TimeSettingsData>());
            if (Mod.BenchmarkMode == "calibration")
                calibrationEconomy = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
            companyQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<CompanyData>(), ComponentType.ReadOnly<PropertyRenter>(), ComponentType.ReadOnly<PrefabRef>()
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<CommercialCompany>(), ComponentType.ReadOnly<IndustrialCompany>(),
                    ComponentType.ReadOnly<OfficeCompany>(), ComponentType.ReadOnly<Game.Companies.ExtractorCompany>(),
                    ComponentType.ReadOnly<Game.Companies.StorageCompany>()
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });
            Settings = Mod.ReadMarketSettings();
            CreateChaosQueries();
            results = new NativeParallelHashMap<Entity, BrandStatistics>(512, Allocator.Persistent);
            activeBrands = new NativeParallelHashSet<Entity>(512, Allocator.Persistent);
            productResults = new NativeParallelHashMap<BrandIndustryKey, IndustryActivity>(512, Allocator.Persistent);
            branchResults = new NativeParallelHashMap<BranchKey, BranchSize>(512, Allocator.Persistent);
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            News.Reset();
            milestones.Reset();
            LastDividend = null;
            Settings = Mod.ReadMarketSettings();
            monthDividendCap = Settings.Rules.DividendMultiplier;
            monthHighDividendScale = Settings.Rules.HighDividendScale;
            History.Reset();
            relief.Clear();
            reliefReceipts.Clear();
            reliefSession++;
            TotalWorkers = TotalLocations = TotalIncome = TotalProfit = 0;
            TotalOperatingWorkers = TotalCapacity = 0;
            TotalReportingLocations = 0;
            calibrationSamples = 0;
            calibrationRecipients.Clear();
            ipoArrival.Clear();
            ipoArrivalOrder = 0;
            branchSites.Clear();
            cityReady = false;
            ResetChaosRuntime();
            sampled = false;
            reportedSnapshot = false;
            FinishPendingJob();
            industries.Clear();
            localBrands.Clear();
            IndustryRevision++;
            foreach (Listing listing in Book.Listings)
                listing.ResetTradingSession();
            Revision++;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            chaosConflict = Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "CityStockMarketChaos");
            ValidateChaosLedgerAgainstBook();
            cityReady = mode == GameMode.Game && !chaosConflict && !chaosSave.LoadFailed;
            if (chaosConflict)
                Mod.Log.Warn("检测到旧的独立测试版（CityStockMarketChaos）。标准版已停用，请仅保留一个版本后重启游戏。");
            Revision++;
            EnsureFundsInitialized();
        }

        private void EnsureFundsInitialized()
        {
            if (!Book.FundsInitialized && TryReadCityMoney(out PlayerMoney money))
            {
                Book.InitializeFunds(money.m_Unlimited, Mod.SandboxStartingPool);
                Revision++;
            }
        }

        internal bool TryReadCityMoney(out PlayerMoney money)
        {
            Entity city = citySystem.City;
            if (cityReady && city != Entity.Null && EntityManager.HasComponent<PlayerMoney>(city))
            {
                money = EntityManager.GetComponentData<PlayerMoney>(city);
                return true;
            }
            money = default;
            return false;
        }

        internal string TransferTreasuryFunds(int amount, bool deposit)
        {
            EnsureFundsInitialized();
            if (!TryReadCityMoney(out PlayerMoney cityMoney))
                return MarketText.Get("正在读取市财政。", "Reading city treasury…");
            if (cityMoney.m_Unlimited)
                return MarketText.Get("无限金钱档使用独立投资池。", "Unlimited-money saves use a separate investment pool.");

            int cityCash = cityMoney.money;
            string error = Book.PlanTransfer(amount, deposit, cityCash, PlayerMoney.kMaxMoney, out int nextCityCash, out long nextCash);
            if (error != null) return error;

            // 在主线程用同一笔已校验金额更新两边余额，原版市财政随原版存档写入。
            cityMoney.Add(nextCityCash - cityCash);
            EntityManager.SetComponentData(citySystem.City, cityMoney);
            Book.CommitTransfer(nextCash);
            if (!deposit) RecordTreasuryReturn();
            Revision++;
            return deposit ? MarketText.Get($"已从市财政划入 ₡{amount:N0}。", $"Transferred ₡{amount:N0} from the city treasury.") : MarketText.Get($"已向市财政划回 ₡{amount:N0}。", $"Returned ₡{amount:N0} to the city treasury.");
        }

        protected override void OnDestroy()
        {
            FinishPendingJob();
            if (results.IsCreated)
                results.Dispose();
            if (activeBrands.IsCreated)
                activeBrands.Dispose();
            if (productResults.IsCreated)
                productResults.Dispose();
            if (branchResults.IsCreated)
                branchResults.Dispose();
            if (taxSnapshot.IsCreated)
                taxSnapshot.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!cityReady)
                return;

            EnsureFundsInitialized();
            uint frame = simulation.frameIndex;
            if (sampling)
            {
                if (!samplingJob.IsCompleted)
                    return;

                FinishPendingJob();
                ApplySnapshot();
            }

            if (reportedSnapshot && unchecked(frame - lastQuoteFrame) >= QuoteInterval)
                UpdateQuotes(frame);

            if (sampled && unchecked(frame - lastUpdateFrame) < MarketInterval)
                return;

            var currentTaxRates = taxSystem.GetTaxRates();
            if (!currentTaxRates.IsCreated)
                return;

            // 复制原版税率后再启动任务，玩家在菜单调税时可继续修改原版数组。
            if (!taxSnapshot.IsCreated || taxSnapshot.Length != currentTaxRates.Length)
            {
                if (taxSnapshot.IsCreated)
                    taxSnapshot.Dispose();
                taxSnapshot = new NativeArray<int>(currentTaxRates.Length, Allocator.Persistent);
            }
            NativeArray<int>.Copy(currentTaxRates, taxSnapshot);

            // 低频后台汇总企业组件，UI 更新只读取已完成的市场快照。
            sampleMonth = GetSampleMonth(frame);
            results.Clear();
            activeBrands.Clear();
            productResults.Clear();
            branchResults.Clear();
            var job = new BrandStatisticsJob
            {
                Companies = GetComponentTypeHandle<CompanyData>(true),
                Renters = GetComponentTypeHandle<PropertyRenter>(true),
                WorkProviders = GetComponentTypeHandle<WorkProvider>(true),
                Statistics = GetComponentTypeHandle<CompanyStatisticData>(true),
                CompanyAlerts = GetComponentTypeHandle<CompanyNotifications>(true),
                Employees = GetBufferTypeHandle<Employee>(true),
                Commercial = GetComponentTypeHandle<CommercialCompany>(true),
                Office = GetComponentTypeHandle<OfficeCompany>(true),
                Extractor = GetComponentTypeHandle<Game.Companies.ExtractorCompany>(true),
                Storage = GetComponentTypeHandle<Game.Companies.StorageCompany>(true),
                Prefabs = GetComponentTypeHandle<PrefabRef>(true),
                Processes = GetComponentLookup<IndustrialProcessData>(true),
                Buildings = GetComponentLookup<Building>(true),
                DeletedBuildings = GetComponentLookup<Deleted>(true),
                TemporaryBuildings = GetComponentLookup<Temp>(true),
                AbandonedBuildings = GetComponentLookup<Abandoned>(true),
                DestroyedBuildings = GetComponentLookup<Destroyed>(true),
                Fires = GetComponentLookup<OnFire>(true),
                Electricity = GetComponentLookup<ElectricityConsumer>(true),
                Water = GetComponentLookup<WaterConsumer>(true),
                Efficiencies = GetBufferLookup<Efficiency>(true),
                TaxRates = taxSnapshot,
                Brands = results,
                Industries = productResults,
                ActiveBrands = activeBrands,
                Branches = branchResults
            };
            samplingJob = job.Schedule(companyQuery, Dependency);
            Dependency = samplingJob;
            lastUpdateFrame = frame;
            sampled = true;
            sampling = true;
        }

        private void FinishPendingJob()
        {
            if (sampling)
            {
                samplingJob.Complete();
                sampling = false;
            }
        }

        private void ApplySnapshot()
        {
            // 交易、估值与发行共用同一份经营采样边界生效的设置。
            var nextSettings = Mod.ReadMarketSettings();
            if (Settings.Rules.Hint != nextSettings.Rules.Hint) News.ClearHeadlineText();
            Settings = nextSettings;
            long totalIncome = 0;
            long totalProfit = 0;
            long totalOperatingWorkers = 0;
            long totalCapacity = 0;
            int reportingLocations = 0;
            candidates.Clear();
            candidateIds.Clear();
            primaryListings.Clear();
            listedById.Clear();
            foreach (Listing listing in Book.Listings)
                listedById.Add(listing.Id, listing);
            CollectSectorActivity();
            using (var data = results.GetKeyValueArrays(Allocator.Temp))
            {
                for (int index = 0; index < data.Length; index++)
                {
                    Entity brand = data.Keys[index];
                    if (prefabs.TryGetPrefab(brand, out BrandPrefab prefab) && !string.IsNullOrEmpty(prefab.name))
                    {
                        BrandStatistics statistics = data.Values[index];
                        totalIncome += statistics.Income;
                        totalProfit += statistics.Profit;
                        totalOperatingWorkers += statistics.Workers;
                        totalCapacity += statistics.Capacity;
                        reportingLocations += statistics.ReportingLocations;
                        listedById.TryGetValue(prefab.name, out Listing previous);
                        Sector sector = SelectPrimarySector(brand, previous?.Sector);
                        candidateIds[brand] = prefab.name;
                        candidates[prefab.name] = new MarketCandidate
                        {
                            Brand = brand, Statistics = statistics, Sector = sector, Product = string.Empty,
                            PreviousProduct = previous?.Sector == sector ? previous.Product : null
                        };
                    }
                }
            }
            SelectPrimaryProducts();

            bool hasValidBrands = results.Count() > 0;
            var sectorCounts = new int[5];
            int occupiedSlots = 0;
            for (int index = 0; index < Book.Listings.Count; index++)
            {
                Listing listing = Book.Listings[index];
                if (candidates.TryGetValue(listing.Id, out MarketCandidate candidate))
                {
                    listing.ObserveHalt(HaltReview.AwaitingSample);
                    UpdateListing(listing, candidate);
                    candidates.Remove(listing.Id);
                }
                else
                {
                    bool brandAvailable = prefabs.TryGetPrefab(new PrefabID(nameof(BrandPrefab), listing.Id), out PrefabBase prefab) &&
                        prefab is BrandPrefab;
                    Entity brand = Entity.Null;
                    brandAvailable = brandAvailable && prefabs.TryGetEntity(prefab, out brand);
                    if (brandAvailable) RefreshListingName(listing, brand);
                    listing.Halt();
                    var review = !hasValidBrands ? HaltReview.AwaitingSample : !brandAvailable ? HaltReview.MissingBrand
                        : activeBrands.Contains(brand) ? HaltReview.LocalCompany : HaltReview.ConfirmingAbsence;
                    listing.ObserveHalt(review);
                    if (listing.HaltedSamples == MarketBook.WarningSamples)
                        AnnounceDelistingWarning(listing);
                    if (listing.Shares == 0 && !HasRiskPosition(listing) && listing.HaltedSamples >= MarketBook.DelistSamples)
                    {
                        RemoveListing(listing);
                        AnnounceDelisting(listing);
                        index--;
                        continue;
                    }
                    listing.Locations = 0;
                    listing.Workers = 0;
                    listing.Capacity = 0;
                    listing.Profit = 0;
                    listing.Income = 0;
                    listing.ReportingLocations = 0;
                }
                if (!listing.ExemptFromActiveSlots)
                {
                    occupiedSlots++;
                    CountListing(listing, sectorCounts);
                }
            }

            int previousListingCount = Book.Listings.Count;
            int targetCapacity = Settings.Admission.Capacity;
            int openSlots = MarketAdmission.OpenSlots(targetCapacity, occupiedSlots, Book.Listings.Count);
            if (openSlots > 0 && Settings.ApprovalMode == IpoApprovalMode.Automatic)
                ListNewBrands(sectorCounts, targetCapacity, openSlots);
            ObserveIpoCandidates(sampleMonth);
            BuildIndustryOverview();
            long totalWorkers = 0;
            long totalLocations = 0;
            foreach (var sector in IndustryCatalog.Products)
            {
                IndustrySummary total = GetIndustry(sector.Key, SectorTotal);
                totalWorkers += total.Workers;
                totalLocations += total.Locations;
            }
            TotalWorkers = totalWorkers;
            TotalOperatingWorkers = totalOperatingWorkers;
            TotalCapacity = totalCapacity;
            TotalLocations = totalLocations;
            TotalIncome = totalIncome;
            TotalProfit = totalProfit;
            TotalReportingLocations = reportingLocations;
            int closedMonth = History.Observe(sampleMonth, totalWorkers, totalLocations, reportingLocations, totalIncome, totalProfit,
                totalOperatingWorkers, totalCapacity, Book.Listings);
            MarketRules rules = Settings.Rules;
            ObserveRules(rules);
            if (Settings.DividendsEnabled && MarketHistory.IsConsecutiveMonth(closedMonth, sampleMonth, HistoryPeriodsPerYear))
            {
                DividendSettlement dividend = Book.PayMonthlyDividends(closedMonth, monthDividendCap, monthHighDividendScale);
                LastDividend = dividend;
                if (dividend.PaidCents > 0)
                {
                    int year = closedMonth / MarketHistory.MonthScale;
                    int period = closedMonth % MarketHistory.MonthScale;
                    News.PublishEvent("dividend", null, MarketText.Get($"【分红派息】{year}年{period}月结算落地：{dividend.PaidStocks:N0} 只盈利持仓合计派现 ₡{dividend.PaidCents / 100m:N2}，已入账投资账户", $"Dividends paid · {year}/{period}: {dividend.PaidStocks:N0} profitable holdings distributed ₡{dividend.PaidCents / 100m:N2} to your account."), 100, true);
                }
            }
            CheckRiskPositions();
            CollectMarketMilestones(previousListingCount);
            ObserveChaosEventsAndSentiment();
            ObserveRelief(lastUpdateFrame);
            PublishBranches();
            if (closedMonth != 0)
            {
                monthDividendCap = rules.DividendMultiplier;
                monthHighDividendScale = rules.HighDividendScale;
            }
            if (Mod.BenchmarkMode == "calibration") LogCalibration();
            bool publishChirper = Mod.SyncChirper && chirper.Available;
            News.Collect(Book.Listings, Mod.ShowNewsTicker || publishChirper, rules.Hint);
            if (publishChirper && News.TakeChirperHeadline() is MarketHeadline headline)
                chirper.Publish(headline, EntityManager);
            IndustryRevision++;

            if (!reportedSnapshot)
            {
                int opened = Book.Listings.FindAll(listing => listing.Active).Count;
                Mod.Log.Info($"城市股市首次汇总完成。企业品牌={LocalBrandCount}，上市={Book.Listings.Count}，已开盘={opened}。");
                lastQuoteFrame = simulation.frameIndex;
                reportedSnapshot = true;
            }

            Revision++;
        }

        private void CollectMarketMilestones(int previousListingCount)
        {
            if (reportedSnapshot && Book.Listings.Count > previousListingCount)
            {
                Listing newest = Book.Listings[previousListingCount];
                for (int index = previousListingCount + 1; index < Book.Listings.Count; index++)
                {
                    Listing listing = Book.Listings[index];
                    if (listing.Workers > newest.Workers || (listing.Workers == newest.Workers && string.CompareOrdinal(listing.Id, newest.Id) < 0))
                        newest = listing;
                }
                News.PublishEvent("ipo", newest.Id, MarketText.Get($"【新股鸣锣】{newest.DisplayName} 达标挂牌，今日正式登陆本地交易所（代码 {newest.Ticker}）", $"IPO bell · {newest.DisplayName} debuted on the exchange today (ticker {newest.Ticker})."), 90, true);
                RecordPolicySentimentBoost(1.5);
            }
            if (History.CurrentValid)
            {
                int current = History.Recent[History.Recent.Count - 1].Value;
                int threshold = milestones.ObserveIndex(current);
                if (threshold > 0)
                    News.PublishEvent("index", null, MarketText.Get($"【综指新高】城市综指历史性站上 {threshold:N0} 点整数关口（报 {current / 100m:N2}）", $"Index milestone · City Index broke above {threshold:N0} points (last {current / 100m:N2})."), 94, true);
            }
            int stage = MarketStage;
            if ((!History.HasBaseline || History.CurrentValid) && milestones.ObserveStage(stage))
            {
                string stageName = stage switch
                {
                    4 => MarketText.Get("超级金融中心", "global financial hub"),
                    3 => MarketText.Get("大都市交易所", "metro exchange"),
                    2 => MarketText.Get("成长城市", "growing market"),
                    _ => MarketText.Get("初创市场", "emerging market")
                };
                News.PublishEvent("stage", null, MarketText.Get($"【交易所扩容】市场能级跃升！本地交易所正式迈入「{stageName}」", $"Market upgrade · The city exchange officially entered the {stageName} tier."), 92, true);
            }
        }

        private int GetSampleMonth(uint frame)
        {
            if (!historyTimeSettings.TryGetSingleton(out TimeSettingsData settings) || !historyClock.TryGetSingleton(out TimeData time))
                return 0;

            int days = settings.m_DaysPerYear;
            if (days <= 0 || days >= MarketHistory.MonthScale) return 0;
            HistoryPeriodsPerYear = days;

            // 与原版时间界面使用同一历元和每年天数，在启动企业采样时记录对应年月。
            int ticks = TimeSystem.kTicksPerDay;
            long offset = (long)Math.Round(time.TimeOffset * ticks) + (long)Math.Round(time.GetDateOffset(days) * ticks * days);
            long day = (unchecked(frame - time.m_FirstFrame) + offset) / ticks;
            long year = time.m_StartingYear + day / days;
            long key = year * MarketHistory.MonthScale + day % days + 1;
            return year > 0 && key <= int.MaxValue ? (int)key : 0;
        }

        private void PublishBranches()
        {
            foreach (var sites in branchSites.Values)
                sites.Clear();
            foreach (var branch in branchResults)
            {
                if (!candidateIds.TryGetValue(branch.Key.Brand, out string id) || !CanLocateBranch(id)) continue;
                if (!branchSites.TryGetValue(id, out var sites))
                    branchSites[id] = sites = new List<(Entity, BranchSize)>();
                sites.Add((branch.Key.Building, branch.Value));
            }
            foreach (var sites in branchSites.Values)
            {
                sites.Sort((first, second) =>
                {
                    int rank = second.Size.Workers.CompareTo(first.Size.Workers);
                    if (rank != 0) return rank;
                    rank = second.Size.Capacity.CompareTo(first.Size.Capacity);
                    return rank != 0 ? rank : first.Building.Index.CompareTo(second.Building.Index);
                });
            }
        }

        internal Entity FindNextBranch(string id, Entity last, out int position, out int count)
        {
            position = 0;
            count = 0;
            if (!CanLocateBranch(id) || !branchSites.TryGetValue(id, out var sites) || sites.Count == 0) return Entity.Null;

            Entity next = Entity.Null;
            Entity first = Entity.Null;
            bool passedLast = last == Entity.Null;
            foreach (var site in sites)
            {
                Entity building = site.Building;
                bool exists = EntityManager.Exists(building) && EntityManager.HasComponent<Building>(building) &&
                    !EntityManager.HasComponent<Deleted>(building) && !EntityManager.HasComponent<Temp>(building) &&
                    !EntityManager.HasComponent<Abandoned>(building) && !EntityManager.HasComponent<Destroyed>(building);
                if (exists)
                {
                    if (first == Entity.Null) first = building;
                    count++;
                    if (passedLast && next == Entity.Null)
                    {
                        next = building;
                        position = count;
                    }
                }
                if (building == last) passedLast = true;
            }
            if (next != Entity.Null) return next;
            position = first == Entity.Null ? 0 : 1;
            return first;
        }

        private void CollectSectorActivity()
        {
            sectorActivity.Clear();
            foreach (var entry in productResults)
            {
                BrandIndustryKey key = entry.Key;
                if (key.Sector == Sector.Storage)
                    continue;
                var sectorKey = (key.Brand, key.Sector);
                sectorActivity.TryGetValue(sectorKey, out IndustryActivity activity);
                activity.Add(entry.Value);
                sectorActivity[sectorKey] = activity;
            }
        }

        private Sector SelectPrimarySector(Entity brand, Sector? previous)
        {
            // 仓储仅供经营概览使用。并列时优先保留已有归属。
            Sector best = Sector.Manufacturing;
            IndustryActivity bestActivity = default;
            for (int index = 0; index < (int)Sector.Storage; index++)
            {
                Sector sector = (Sector)index;
                if (!sectorActivity.TryGetValue((brand, sector), out IndustryActivity activity))
                    continue;
                int weight = activity.CompareWeight(bestActivity);
                if (weight > 0 || (weight == 0 && sector == previous))
                {
                    best = sector;
                    bestActivity = activity;
                }
            }
            return best;
        }

        private void SelectPrimaryProducts()
        {
            foreach (var entry in productResults)
            {
                BrandIndustryKey key = entry.Key;
                if (!candidateIds.TryGetValue(key.Brand, out string id) || !candidates.TryGetValue(id, out MarketCandidate candidate) ||
                    key.Sector != candidate.Sector)
                    continue;

                string product = key.Product == Resource.NoResource ? string.Empty : key.Product.ToString();
                int weight = entry.Value.CompareWeight(candidate.ProductActivity);
                bool winsTie = product == candidate.PreviousProduct || (candidate.Product != candidate.PreviousProduct &&
                    key.Product != Resource.NoResource && (candidate.ProductResource == Resource.NoResource ||
                    (ulong)key.Product < (ulong)candidate.ProductResource));
                if (weight > 0 || (weight == 0 && winsTie))
                {
                    candidate.Product = product;
                    candidate.ProductResource = key.Product;
                    candidate.ProductActivity = entry.Value;
                    candidates[id] = candidate;
                }
            }
        }

        private void ListNewBrands(int[] sectorCounts, int targetCapacity, int openSlots)
        {
            candidateOrder.Clear();
            foreach (var pair in candidates)
            {
                if (!delistingSave.Suspended.ContainsKey(pair.Key) && MeetsIpoThreshold(pair.Value))
                    candidateOrder.Add(pair);
            }
            candidateOrder.Sort((first, second) =>
            {
                int compareWorkers = second.Value.Statistics.Workers.CompareTo(first.Value.Statistics.Workers);
                return compareWorkers != 0 ? compareWorkers : string.CompareOrdinal(first.Key, second.Key);
            });

            int[] quotas = Settings.Admission.Mode == SelectionMode.Balanced ? MarketAdmission.Quotas(targetCapacity) : null;
            // 均衡模式优先补足细分行业，两个模式都按在岗人数填充剩余席位。
            if (quotas != null) openSlots = AdmitCandidates(sectorCounts, openSlots, quotas, prioritizeCoverage: true);
            if (openSlots > 0) AdmitCandidates(sectorCounts, openSlots, quotas, prioritizeCoverage: false);
        }

        private int AdmitCandidates(int[] sectorCounts, int openSlots, int[] quotas, bool prioritizeCoverage)
        {
            foreach (var pair in candidateOrder)
            {
                if (openSlots == 0)
                    break;
                MarketCandidate candidate = pair.Value;
                if (!candidates.ContainsKey(pair.Key) || (quotas != null && sectorCounts[(int)candidate.Sector] >= quotas[(int)candidate.Sector]))
                    continue;
                if (prioritizeCoverage && (candidate.Product.Length == 0 || primaryListings.Contains((candidate.Sector, candidate.Product))))
                    continue;

                Listing listing = AdmitBrand(pair.Key, candidate);
                CountListing(listing, sectorCounts);
                openSlots--;
            }
            return openSlots;
        }

        private void CountListing(Listing listing, int[] sectorCounts)
        {
            sectorCounts[(int)listing.Sector]++;
            primaryListings.Add((listing.Sector, listing.Product));
        }

        private void BuildIndustryOverview()
        {
            foreach (IndustrySummary summary in industries.Values)
            {
                summary.LocalBrands = summary.Locations = summary.Workers = 0;
                summary.ListedBrands = 0;
            }
            sectorBrands.Clear();
            productBrands.Clear();
            localBrands.Clear();

            foreach (var sector in IndustryCatalog.Products)
            {
                GetIndustry(sector.Key, SectorTotal);
                foreach (Resource product in sector.Value)
                    GetIndustry(sector.Key, product.ToString());
            }
            foreach (Listing listing in Book.Listings)
            {
                Array.Clear(listing.Business, 0, listing.Business.Length);
                listing.BusinessProducts.Clear();
                listedById[listing.Id] = listing;
                GetIndustry(listing.Sector, SectorTotal).ListedBrands++;
                GetIndustry(listing.Sector, listing.Product).ListedBrands++;
            }

            foreach (var entry in productResults)
            {
                BrandIndustryKey key = entry.Key;
                if (!prefabs.TryGetPrefab(key.Brand, out BrandPrefab prefab) || string.IsNullOrEmpty(prefab.name))
                    continue;

                string id = prefab.name;
                localBrands.Add(id);
                string product = key.Product == Resource.NoResource ? string.Empty : key.Product.ToString();
                IndustrySummary industry = GetIndustry(key.Sector, product);
                IndustrySummary total = GetIndustry(key.Sector, SectorTotal);
                if (productBrands.Add((key.Sector, key.Product, id)))
                    industry.LocalBrands++;
                if (sectorBrands.Add((key.Sector, id)))
                    total.LocalBrands++;
                industry.Locations += entry.Value.Locations;
                total.Locations += entry.Value.Locations;
                industry.Workers += entry.Value.Workers;
                total.Workers += entry.Value.Workers;
                if (listedById.TryGetValue(id, out Listing listing))
                {
                    listing.Business[(int)key.Sector].Add(entry.Value);
                    var productKey = (key.Sector, product);
                    listing.BusinessProducts.TryGetValue(productKey, out IndustryActivity activity);
                    activity.Add(entry.Value);
                    listing.BusinessProducts[productKey] = activity;
                }
            }
        }

        private IndustrySummary GetIndustry(Sector sector, string product)
        {
            var key = (sector, product);
            if (!industries.TryGetValue(key, out IndustrySummary summary))
                industries[key] = summary = new IndustrySummary();
            return summary;
        }

        private void UpdateListing(Listing listing, MarketCandidate candidate, int? issuePrice = null)
        {
            RefreshListingName(listing, candidate.Brand);
            listing.Sector = candidate.Sector;
            listing.Product = candidate.Product;
            BrandStatistics statistics = candidate.Statistics;
            double observedTax = statistics.Locations > 0
                ? (double)statistics.TaxRateTotal / statistics.Locations
                : StockValuation.NeutralTaxRate;
            listing.CurrentObservedTaxRate = observedTax;
            listing.EffectiveTaxRate = Settings.Rules.MarketRegulation
                ? ChaosDynamics.StepEffectiveTaxRate(listing.EffectiveTaxRate, observedTax, listing.TaxRateInitialized)
                : observedTax;
            listing.TaxRateInitialized = true;
            listing.CurrentBurningLocations = statistics.BurningLocations;
            listing.CurrentPowerOutLocations = statistics.PowerOutLocations;
            listing.CurrentWaterOutLocations = statistics.WaterOutLocations;
            listing.CurrentHighEdShortageLocations = statistics.HighEdShortageLocations;
            listing.CurrentMaterialShortageLocations = statistics.MaterialShortageLocations;
            listing.CurrentLowCustomerLocations = statistics.LowCustomerLocations;
            listing.CurrentTelecomIssueLocations = statistics.TelecomIssueLocations;
            listing.CurrentGarbageIssueLocations = statistics.GarbageIssueLocations;
            listing.CurrentMailIssueLocations = statistics.MailIssueLocations;
            listing.CurrentSickStaffLocations = statistics.SickStaffLocations;
            listing.CurrentLowMoraleLocations = statistics.LowMoraleLocations;

            ValuationEstimate? estimate = EstimateListing(statistics, listing.Locations, listing.Workers, listing.EffectiveTaxRate);

            ListingStatus previousStatus = listing.Status;
            listing.ApplyValuation(estimate, issuePrice);
            if (previousStatus != ListingStatus.Trading && listing.Active)
                listing.OpeningFrame = simulation.frameIndex;
            listing.Locations = statistics.Locations;
            listing.Workers = statistics.Workers;
            listing.Capacity = statistics.Capacity;
            listing.Profit = statistics.Profit;
            listing.Income = statistics.Income;
            listing.ReportingLocations = statistics.ReportingLocations;
            if (previousStatus != listing.Status && previousStatus != ListingStatus.AwaitingSnapshot &&
                (listing.Active || listing.Status == ListingStatus.ProfitUnavailable))
                Mod.Log.Info($"股市预热状态 品牌={listing.Id} 状态={listing.Status} 有效利润样本={listing.ReportingLocations}。");
        }

        private void RefreshListingName(Listing listing, Entity brand)
        {
            // 采样时读取游戏当前译名，品牌标识继续用于报价、持仓和新闻跳转。
            listing.Name = GetBrandDisplayName(brand, listing.Name);
        }

        private string GetBrandDisplayName(Entity brand, string fallback)
        {
            string name = names.GetRenderedLabelName(brand);
            return !string.IsNullOrWhiteSpace(name) && !name.StartsWith("Assets.NAME[", StringComparison.Ordinal) ? name : fallback;
        }

        private ValuationEstimate? EstimateListing(BrandStatistics statistics, int previousLocations = 0, int previousWorkers = 0, double? taxRateOverride = null) =>
            statistics.ReportingLocations > 0 && statistics.Locations > 0
                ? StockValuation.Calculate(statistics.Locations, statistics.Workers, statistics.Capacity,
                    statistics.Profit, statistics.Income, taxRateOverride ?? (double)statistics.TaxRateTotal / statistics.Locations,
                    previousLocations, previousWorkers, Settings.Rules.TaxSensitivity)
                : (ValuationEstimate?)null;

        private void UpdateQuotes(uint frame)
        {
            lastQuoteFrame = frame;
            uint period = frame / QuoteInterval;
            MarketRules rules = Settings.Rules;
            double marketNoise = QuotePricing.MarketNoise(period, rules.Volatility);
            bool fullMood = rules.MarketRegulation;
            double fairMult = sentiment.EffectiveFairValueMultiplier(fullMood);
            double volMult = sentiment.EffectiveVolatilityMultiplier(fullMood);
            double downsideAccel = fullMood ? sentiment.DownsideAcceleration : 1.0;
            bool quoted = false;
            foreach (Listing listing in Book.Listings)
            {
                if (!listing.Active || listing.OpeningFrame == frame)
                    continue;

                double jump = listing.PendingJump;
                listing.PendingJump = 0.0;
                int price = QuotePricing.NextPrice(
                    listing.Id, period, listing.Price, listing.FairPrice, marketNoise, rules, ref listing.QuoteVelocity,
                    fairMult, volMult, downsideAccel, listing.ActiveShock, jump);
                listing.MarkPrice(price);
                quoted = true;
            }
            CheckRiskPositions();
            if (quoted)
                Revision++;
        }

        public void SetDefaults(Context context)
        {
            Book.Reset();
            News.Reset();
            branchSites.Clear();
            industries.Clear();
            localBrands.Clear();
            IndustryRevision++;
            Revision++;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter => Book.Write(writer);

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            Book.Read(reader);
            News.Reset();
            branchSites.Clear();
            industries.Clear();
            localBrands.Clear();
            IndustryRevision++;
            Revision++;
        }
    }
}
