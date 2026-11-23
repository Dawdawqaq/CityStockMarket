using System.Collections.Generic;
using Colossal.Entities;
using Game.Agents;
using Game.Buildings;
using Game.Companies;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace CityStockMarket
{
    public sealed partial class StockMarketSystem
    {
        private int calibrationSamples;
        private readonly Dictionary<string, ReliefRecipient> calibrationRecipients = new Dictionary<string, ReliefRecipient>();

        private void TrackReliefCandidate(string id, ReliefRecipient recipient)
        {
            if (calibrationRecipients.TryGetValue(id, out ReliefRecipient tracked) && tracked.Company == recipient.Company) return;
            calibrationRecipients[id] = recipient;
            LogReliefTarget(id, recipient, simulation.frameIndex);
        }

        private void LogCalibration()
        {
            int opened = Book.Listings.FindAll(stock => stock.Active).Count;
            var baseline = History.Baseline;
            int point = History.Recent.Count > 0 ? History.Recent[History.Recent.Count - 1].Value : 0;
            string score = History.CurrentBreakdown is { } breakdown
                ? $"规模分={breakdown.Scale:F2} 质量乘数={breakdown.Quality:F6} 在岗率={breakdown.Utilization:P2} 盈利广度={breakdown.Breadth:P2}"
                : "评分=无有效样本";
            Mod.Log.Info($"综指校准 帧={lastUpdateFrame} 月={sampleMonth} 在岗={TotalWorkers} 营业点={TotalLocations} 有效利润点={TotalReportingLocations} 收入={TotalIncome} 利润={TotalProfit} 上市={Book.Listings.Count} 开盘={opened} 基期={baseline.Workers}/{baseline.Locations}/{baseline.Margin:R} 有效={History.CurrentValid} 点位分={point} {score}。");

            calibrationSamples++;
            if (calibrationSamples % 8 == 0) LogReliefOutcome();
            // 每城最多两次分桶快照，日常模式无需额外遍历实体。
            if (calibrationSamples == 1 || calibrationSamples == 65) LogLossSamples();
        }

        private void LogLossSamples()
        {
            string threshold = calibrationEconomy.TryGetSingleton(out EconomyParameterData parameters)
                ? parameters.m_CompanyBankruptcyLimit.ToString() : "未知";
            Mod.Log.Info($"亏损分桶开始 帧={lastUpdateFrame} 破产净值门槛={threshold}。");
            using var companies = companyQuery.ToEntityArray(Allocator.Temp);
            foreach (Entity company in companies)
            {
                if (!EntityManager.TryGetComponent(company, out CompanyData data) ||
                    !EntityManager.TryGetComponent(company, out PropertyRenter renter) ||
                    !EntityManager.TryGetComponent(company, out CompanyStatisticData sample) || sample.m_Income <= 0 || sample.m_Profit >= 0)
                    continue;
                var recipient = new ReliefRecipient(company, renter.m_Property, data.m_Brand, reliefSession);
                if (!IsOperating(recipient) || !CanPayAt(renter.m_Property) || !candidateIds.TryGetValue(data.m_Brand, out string id)) continue;
                var size = ReadReliefWorkforce(company);
                string bucket = size.Capacity <= 10 ? "≤10" : size.Capacity <= 30 ? "11–30" : size.Capacity <= 80 ? "31–80" : "81+";
                bool wallet = TryReadCompanyCash(company, true, out _, out int moneyIndex, out int cash);
                Mod.Log.Info($"亏损营业点 品牌={id} 企业={company.Index} 分桶={bucket} 在岗={size.Workers} 岗位={size.Capacity} 收入={sample.m_Income} 利润={sample.m_Profit} 净值={sample.m_Worth} 现金={(wallet ? cash.ToString() : "未知")} 原版现金条目={moneyIndex >= 0}。");
            }
        }

        private void LogReliefOutcome()
        {
            foreach (var entry in calibrationRecipients) LogReliefTarget(entry.Key, entry.Value, lastUpdateFrame);
        }

        private void LogReliefTarget(string id, ReliefRecipient recipient, uint frame)
        {
            reliefReceipts.TryGetValue(id, out ReliefReceipt receipt);
            if (receipt != null && receipt.Recipient.Company != recipient.Company) receipt = null;
            Entity company = recipient.Company;
            bool exists = EntityManager.Exists(company);
            bool moving = exists && EntityManager.HasComponent<MovingAway>(company);
            CompanyStatisticData sample = default;
            bool hasSample = exists && EntityManager.TryGetComponent(company, out sample);
            var size = exists ? ReadReliefWorkforce(company) : default;
            string cash = exists && TryReadCompanyCash(company, true, out _, out _, out int companyCash) ? companyCash.ToString() : "未知";
            listedById.TryGetValue(id, out Listing listing);
            Mod.Log.Info($"拨款对照 品牌={id} 营业点={recipient.Property.Index} 企业={company.Index} 帧={frame} 拨款帧={receipt?.Frame} 观察轮={receipt?.ObservedSamples} 存在={exists} 迁离={moving} 现金={cash} 净值={(hasSample ? sample.m_Worth.ToString() : "未知")} 在岗={size.Workers} 岗位={size.Capacity} 利润={(hasSample ? sample.m_Profit.ToString() : "未知")} 估值分={listing?.FairPrice} 现价分={listing?.Price}。");
        }
    }
}
