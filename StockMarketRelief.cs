using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Agents;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;

namespace CityStockMarket
{
    internal readonly struct ReliefRecipient
    {
        internal readonly Entity Company;
        internal readonly Entity Property;
        internal readonly Entity Brand;
        internal readonly uint Session;

        internal ReliefRecipient(Entity company, Entity property, Entity brand, uint session)
        {
            Company = company;
            Property = property;
            Brand = brand;
            Session = session;
        }
    }

    public sealed partial class StockMarketSystem
    {
        private readonly CashRelief relief = new CashRelief();
        private readonly Dictionary<string, ReliefReceipt> reliefReceipts = new Dictionary<string, ReliefReceipt>();
        private uint reliefSession;

        private sealed class ReliefReceipt
        {
            internal ReliefRecipient Recipient;
            internal string Target;
            internal bool FromTreasury;
            internal int Amount, Before, After, Workers, Capacity, Month, ObservedSamples;
            internal bool TurnaroundReported;
            internal uint Frame;
            internal (int Locations, int Workers, long? Profit) Baseline;
        }

        internal ReliefRecipient SelectReliefRecipient(string id)
        {
            if (!TryReadCityMoney(out PlayerMoney cityMoney) || cityMoney.m_Unlimited || Mod.DirectedInvestmentGlobalCap == 0 ||
                !listedById.TryGetValue(id, out Listing listing) || !listing.Active ||
                !branchSites.TryGetValue(id, out var sites) ||
                !prefabs.TryGetPrefab(new PrefabID(nameof(BrandPrefab), id), out PrefabBase prefab) ||
                !(prefab is BrandPrefab) || !prefabs.TryGetEntity(prefab, out Entity brand))
                return default;

            // 展开时复用已有营业点排序，固定本次表单的收款企业。
            int currentSamples = 0, lossSamples = 0, missingWallets = 0;
            foreach (var site in sites)
            {
                if (!CanPayAt(site.Building) || !EntityManager.TryGetBuffer(site.Building, true, out DynamicBuffer<Renter> tenants))
                    continue;

                foreach (Renter tenant in tenants)
                {
                    var recipient = new ReliefRecipient(tenant.m_Renter, site.Building, brand, reliefSession);
                    if (!IsOperating(recipient) || !EntityManager.TryGetComponent(recipient.Company, out CompanyStatisticData sample) || sample.m_Income <= 0)
                        continue;
                    currentSamples++;
                    if (sample.m_Profit >= 0) continue;
                    lossSamples++;
                    if (TryReadCompanyCash(recipient.Company, true, out _, out int moneyIndex, out _))
                    {
                        if (Mod.BenchmarkMode == "calibration" && moneyIndex < 0)
                            Mod.Log.Info($"定向投资资格 品牌={id} 企业={recipient.Company.Index} 原版现金条目缺失，按余额 0 处理。");
                        if (Mod.BenchmarkMode == "calibration") TrackReliefCandidate(id, recipient);
                        return recipient;
                    }
                    missingWallets++;
                }
            }
            if (Mod.BenchmarkMode == "calibration")
                Mod.Log.Info($"定向投资资格 品牌={id} 汇总利润={listing.Profit} 汇总样本={listing.ReportingLocations} 实时有效={currentSamples} 实时亏损={lossSamples} 缺少资源缓冲={missingWallets}。");
            return default;
        }

        internal object ReadReliefOffer(string id, ReliefRecipient recipient, bool open)
        {
            int globalCap = Mod.DirectedInvestmentGlobalCap;
            int perSeat = Mod.DirectedInvestmentPerSeat;
            int cooldownHours = Mod.DirectedInvestmentCooldownHours;
            int slots = CashRelief.Slots(Book.Listings.Count, Mod.DirectedInvestmentMaxSlots);
            int used = 0, remainingHours = 0, effectiveJobs = 0, branchLimit = 0;
            long companyRoom = 0, treasuryBalance = 0, investmentBalance = 0;
            PlayerMoney cityMoney = default;
            string reason = open ? GetReliefProblem(id, slots, out _, out cityMoney, out used, out remainingHours) : string.Empty;
            string target = string.Empty;
            if (open && reason.Length == 0)
            {
                if (!CanPayAt(recipient.Property) || !CanPayCompany(recipient) ||
                    !TryReadCompanyCash(recipient.Company, true, out _, out _, out int cash))
                    reason = MarketText.Get("没有仍在运营且有有效亏损样本的营业点。", "No operating location has a valid loss sample.");
                else
                {
                    target = names.GetRenderedLabelName(recipient.Property);
                    var size = ReadReliefWorkforce(recipient.Company);
                    effectiveJobs = CashRelief.EffectiveJobs(size.Capacity, size.Workers);
                    branchLimit = CashRelief.BranchLimit(effectiveJobs, perSeat, globalCap);
                    companyRoom = CashRelief.CashHeadroom(cash);
                    treasuryBalance = Math.Max(0, cityMoney.money);
                    investmentBalance = Book.WithdrawableCash / 100L;
                    if (companyRoom == 0) reason = MarketText.Get("该营业点的现金已达游戏上限。", "The location has reached the game’s cash cap.");
                }
            }
            return new
            {
                id,
                open,
                reason,
                target,
                used,
                slots, cooldownHours, remainingHours, globalCap, perSeat, effectiveJobs, branchLimit, companyRoom,
                treasuryBalance, investmentBalance,
                treasury = Math.Min(Math.Min(branchLimit, companyRoom), treasuryBalance),
                investment = Math.Min(Math.Min(branchLimit, companyRoom), investmentBalance),
                receipt = ReadReliefReceipt(id)
            };
        }

        internal string PayCashRelief(string id, ReliefRecipient recipient, int requested, bool fromTreasury)
        {
            int slots = CashRelief.Slots(Book.Listings.Count, Mod.DirectedInvestmentMaxSlots);
            string problem = GetReliefProblem(id, slots, out Listing listing, out PlayerMoney cityMoney, out _, out _);
            if (problem.Length != 0) return problem;
            int limit = Mod.DirectedInvestmentGlobalCap;
            if (requested <= 0 || requested > limit) return MarketText.Get($"请输入 1 至 {limit:N0} 的整元金额。", $"Enter a whole amount between 1 and {limit:N0}.");
            if (!CanPayAt(recipient.Property) || !CanPayCompany(recipient) ||
                !TryReadCompanyCash(recipient.Company, false, out var wallet, out int index, out int companyCash))
                return MarketText.Get("原受助营业点已不符合条件，请关闭定向投资面板后重新查看。", "The selected recipient is no longer eligible. Close and reopen the funding panel.");

            var size = ReadReliefWorkforce(recipient.Company);
            int jobs = CashRelief.EffectiveJobs(size.Capacity, size.Workers);
            int branchLimit = CashRelief.BranchLimit(jobs, Mod.DirectedInvestmentPerSeat, limit);
            if (requested > branchLimit) return MarketText.Get($"该营业点当次额度为 ₡{branchLimit:N0}，请调整金额。", $"The limit for this location is ₡{branchLimit:N0}. Adjust your amount.");
            long available = fromTreasury ? cityMoney.money : Book.WithdrawableCash / 100L;
            int payment = CashRelief.PlanPayout(requested, branchLimit, companyCash, available);
            if (payment == 0) return MarketText.Get("资金不足或企业现金已达上限，未执行拨款。", "Payment canceled. Available funds are insufficient or the recipient has reached its cash cap.");

            uint frame = simulation.frameIndex;
            var receipt = new ReliefReceipt
            {
                Recipient = recipient, Target = names.GetRenderedLabelName(recipient.Property),
                FromTreasury = fromTreasury, Amount = payment,
                Before = companyCash, After = companyCash + payment, Workers = size.Workers, Capacity = size.Capacity,
                Frame = frame, Month = GetSampleMonth(frame), Baseline = ReadBrandOperations(listing)
            };

            // 资源缓冲存在时，缺失的现金条目遵循原版余额为零的约定。
            bool treasuryDebited = false;
            try
            {
                if (fromTreasury)
                {
                    PlayerMoney updated = cityMoney;
                    updated.Subtract(payment);
                    EntityManager.SetComponentData(citySystem.City, updated);
                    treasuryDebited = true;
                }
                var credit = new Resources { m_Resource = Resource.Money, m_Amount = receipt.After };
                if (index < 0) wallet.Add(credit);
                else wallet[index] = credit;
                if (!fromTreasury) Book.CommitTransfer(Book.Cash - 100L * payment);
            }
            catch (Exception exception)
            {
                if (treasuryDebited) EntityManager.SetComponentData(citySystem.City, cityMoney);
                Mod.Log.Error(exception, "定向投资付款未能完成。");
                return MarketText.Get("未完成拨款，请核对资金和营业点状态。", "Payment failed. Check funds and the recipient’s status.");
            }

            relief.Record(listing.Ticker, frame, Mod.DirectedInvestmentCooldownHours);
            reliefReceipts[id] = receipt;
            if (Mod.ShowNewsTicker)
                News.PublishPolicy(id, fromTreasury
                    ? MarketText.Get($"政策快讯　市政府批准动用市财政向 {listing.DisplayName} 定向投资 ₡{payment:N0}", $"City policy · The treasury funded {listing.DisplayName} with ₡{payment:N0}.")
                    : MarketText.Get($"政策快讯　城市投资账户向 {listing.DisplayName} 定向投资 ₡{payment:N0}", $"City policy · The investment account funded {listing.DisplayName} with ₡{payment:N0}."));
            Revision++;
            Mod.Log.Info($"定向投资付款 品牌={id} 营业点={recipient.Property.Index} 帧={frame} 金额={payment} 来源={receipt.FromTreasury} 企业现金={companyCash}→{receipt.After}。");
            return MarketText.Get($"已向 {listing.DisplayName} 的一处营业点拨付 ₡{payment:N0}。", $"Funded a {listing.DisplayName} location with ₡{payment:N0}.");
        }

        private string GetReliefProblem(string id, int slots, out Listing listing, out PlayerMoney money, out int used, out int remainingHours)
        {
            used = 0;
            remainingHours = 0;
            listing = null;
            if (!TryReadCityMoney(out money)) return MarketText.Get("正在读取市财政。", "Reading city treasury…");
            if (money.m_Unlimited) return MarketText.Get("定向投资需要普通资金档。", "Business funding requires a finite-money save.");
            if (Mod.DirectedInvestmentGlobalCap == 0) return MarketText.Get("定向投资已在设置中关闭。", "Business funding is disabled in settings.");
            if (!listedById.TryGetValue(id, out listing) || !listing.Active) return MarketText.Get("仅向仍在经营的上市品牌拨款。", "Funding is available to listed brands that are still operating.");
            return relief.Availability(listing.Ticker, simulation.frameIndex, slots, out used, out remainingHours);
        }

        private bool CanPayAt(Entity property) =>
            property != Entity.Null && EntityManager.Exists(property) && !EntityManager.HasComponent<Deleted>(property) &&
            !EntityManager.HasComponent<Temp>(property) && !EntityManager.HasComponent<Abandoned>(property) &&
            !EntityManager.HasComponent<Destroyed>(property) &&
            EntityManager.TryGetComponent(property, out Building building) && !BuildingUtils.CheckOption(building, BuildingOption.Inactive);

        private bool IsOperating(ReliefRecipient recipient) =>
            recipient.Session == reliefSession && recipient.Company != Entity.Null && EntityManager.Exists(recipient.Company) &&
            !EntityManager.HasComponent<Deleted>(recipient.Company) && !EntityManager.HasComponent<Temp>(recipient.Company) &&
            !EntityManager.HasComponent<MovingAway>(recipient.Company) &&
            EntityManager.TryGetComponent(recipient.Company, out CompanyData data) && data.m_Brand == recipient.Brand &&
            EntityManager.TryGetComponent(recipient.Company, out PropertyRenter renter) && renter.m_Property == recipient.Property;

        private bool CanPayCompany(ReliefRecipient recipient) => IsOperating(recipient) &&
            EntityManager.TryGetComponent(recipient.Company, out CompanyStatisticData sample) && sample.m_Income > 0 && sample.m_Profit < 0;

        private bool TryReadCompanyCash(Entity company, bool readOnly, out DynamicBuffer<Resources> wallet, out int index, out int cash)
        {
            index = -1;
            cash = 0;
            if (!EntityManager.TryGetBuffer(company, readOnly, out wallet)) return false;
            for (int i = 0; i < wallet.Length; i++)
            {
                if (wallet[i].m_Resource != Resource.Money) continue;
                index = i;
                cash = wallet[i].m_Amount;
                return true;
            }
            return true;
        }

        private (int Workers, int Capacity) ReadReliefWorkforce(Entity company) => (
            EntityManager.TryGetBuffer(company, true, out DynamicBuffer<Employee> employees) ? employees.Length : 0,
            EntityManager.TryGetComponent(company, out WorkProvider workplace) ? workplace.m_MaxWorkers : 0);

        private static (int Locations, int Workers, long? Profit) ReadBrandOperations(Listing listing) =>
            (listing.Locations, listing.Workers, listing.ReportingLocations > 0 ? (long?)listing.Profit : null);

        private void ObserveRelief(uint sampledFrame)
        {
            foreach (var entry in reliefReceipts)
            {
                ReliefReceipt receipt = entry.Value;
                if (unchecked((int)(sampledFrame - receipt.Frame)) <= 0) continue;
                receipt.ObservedSamples++;
                if (receipt.TurnaroundReported || !(receipt.Baseline.Profit < 0) || !listedById.TryGetValue(entry.Key, out Listing listing) ||
                    listing.ReportingLocations <= 0 || listing.Profit <= 0) continue;
                receipt.TurnaroundReported = true;
                News.PublishEvent("turnaround/" + entry.Key, entry.Key,
                    MarketText.Get($"经营转正　{listing.DisplayName} 最新采样录得正利润 ₡{listing.Profit:N0}（拨款前最近有效品牌利润为负）", $"Return to profitability · {listing.DisplayName} recorded ₡{listing.Profit:N0} in profit. Its last valid pre-funding sample showed a loss."), 96, true);
            }
        }

        private object ReadReliefReceipt(string id)
        {
            if (!reliefReceipts.TryGetValue(id, out ReliefReceipt receipt)) return null;
            bool operating = IsOperating(receipt.Recipient) && CanPayAt(receipt.Recipient.Property);
            int? currentCash = operating && TryReadCompanyCash(receipt.Recipient.Company, true, out _, out _, out int cash) ? (int?)cash : null;
            var current = listedById.TryGetValue(id, out Listing listing) ? ReadBrandOperations(listing) : default;
            return new
            {
                target = receipt.Target, source = receipt.FromTreasury ? MarketText.Get("市财政", "City treasury") : MarketText.Get("投资账户", "Investment account"), amount = receipt.Amount, before = receipt.Before, after = receipt.After,
                workers = receipt.Workers, capacity = receipt.Capacity, month = receipt.Month, observedSamples = receipt.ObservedSamples,
                operating, currentCash, turnaround = receipt.TurnaroundReported,
                baseline = new { locations = receipt.Baseline.Locations, workers = receipt.Baseline.Workers, profit = receipt.Baseline.Profit },
                current = new { locations = current.Locations, workers = current.Workers, profit = current.Profit }
            };
        }
    }
}
