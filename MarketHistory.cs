using System;
using System.Collections.Generic;

namespace CityStockMarket
{
    internal readonly struct HistoryPoint
    {
        internal readonly int Month;
        internal readonly int Value;
        internal readonly int Listed;

        internal HistoryPoint(int month, int value, int listed = 0)
        {
            Month = month;
            Value = value;
            Listed = listed;
        }
    }

    internal sealed partial class MarketHistory
    {
        internal const int RecentLimit = 48;
        internal const int MonthlyLimit = 240;
        internal const int MonthScale = 1024;
        internal const int MinBaselineWorkers = 100;
        internal const int MinBaselineLocations = 15;
        internal const int MinBaselineReporting = 5;

        private long baselineWorkers;
        private long baselineLocations;
        private double baselineMargin;
        private bool scoredThisSession;
        private int month;
        private HistoryPoint? pendingIndex;
        private readonly Dictionary<int, HistoryPoint> pendingPrices = new Dictionary<int, HistoryPoint>();
        private readonly List<HistoryPoint> recent = new List<HistoryPoint>(RecentLimit);
        private readonly List<HistoryPoint> monthly = new List<HistoryPoint>(MonthlyLimit);
        private readonly Dictionary<int, List<HistoryPoint>> monthlyPrices = new Dictionary<int, List<HistoryPoint>>();

        internal IReadOnlyList<HistoryPoint> Recent => recent;
        internal IReadOnlyList<HistoryPoint> Monthly => monthly;
        internal bool CurrentValid { get; private set; }
        internal double? CurrentChange { get; private set; }
        internal (double Scale, double Quality, double Margin, double Utilization, double Breadth)? CurrentBreakdown { get; private set; }
        internal bool HasBaseline => baselineWorkers > 0;
        internal (long Workers, long Locations, double Margin) Baseline => (baselineWorkers, baselineLocations, baselineMargin);
        internal int Revision { get; private set; }
        internal int MonthlyRevision { get; private set; }

        internal IReadOnlyList<HistoryPoint> Prices(int ticker) =>
            monthlyPrices.TryGetValue(ticker, out var prices) ? prices : (IReadOnlyList<HistoryPoint>)Array.Empty<HistoryPoint>();

        internal void RemoveTicker(int ticker)
        {
            bool pendingChanged = pendingPrices.Remove(ticker);
            if (monthlyPrices.Remove(ticker) || pendingChanged)
                MonthlyRevision++;
        }

        internal int Observe(int sampleMonth, long workers, long locations, int reportingLocations, long income, long profit,
            long operatingWorkers, long operatingCapacity, IReadOnlyList<Listing> listings)
        {
            CurrentValid = false;
            CurrentBreakdown = null;
            CurrentChange = null;
            Revision++;
            if (!ValidMonth(sampleMonth) || sampleMonth < month)
                return 0;

            bool validEconomy = workers > 0 && locations > 0 && income > 0;
            int closedMonth = 0;

            if (sampleMonth != month)
            {
                // 等首份有效经营快照再推进月份，存档中的月份同时作为跨月派息的防重边界。
                if (!validEconomy) return 0;
                closedMonth = month;
                // 只结算实际获取过的月份。跳过的月份不造历史点。
                if (pendingIndex.HasValue) Append(monthly, pendingIndex.Value, MonthlyLimit);
                foreach (var pending in pendingPrices)
                {
                    if (!monthlyPrices.TryGetValue(pending.Key, out var prices))
                    {
                        prices = new List<HistoryPoint>();
                        monthlyPrices.Add(pending.Key, prices);
                    }
                    Append(prices, pending.Value, MonthlyLimit);
                }
                if (pendingIndex.HasValue || pendingPrices.Count != 0) MonthlyRevision++;
                pendingIndex = null;
                pendingPrices.Clear();
                month = sampleMonth;
            }

            int reportingListed = 0;
            int profitableListed = 0;
            foreach (Listing listing in listings)
            {
                // 个股只采用已经开盘的报价。同月停牌仍保留此前最后一个有效报价。
                if (listing.Active && ValidTicker(listing.Ticker) && ValidPrice(listing.Price))
                    pendingPrices[listing.Ticker] = new HistoryPoint(month, listing.Price);

                if (listing.Locations > 0 && listing.ReportingLocations > 0)
                {
                    reportingListed++;
                    if (listing.Profit > 0) profitableListed++;
                }
            }

            if (!validEconomy) return closedMonth;
            double margin = StockValuation.ProfitMargin(profit, income);
            if (!HasBaseline)
            {
                if (workers < MinBaselineWorkers || locations < MinBaselineLocations || reportingLocations < MinBaselineReporting) return closedMonth;
                baselineWorkers = workers;
                baselineLocations = locations;
                baselineMargin = margin;
            }
            double activity = .45 * (income / 25_000_000d) + .35 * (workers / 5_000d) + .20 * (locations / 300d);
            double scale = 200d + 1_400d * Math.Pow(activity, .55);
            double utilization = operatingCapacity > 0 ? StockValuation.Clamp((double)operatingWorkers / operatingCapacity, 0, 1) : .75;
            double breadth = (profitableListed + 3d) / (reportingListed + 5d);
            double quality = StockValuation.Clamp(1 + .60 * margin + .50 * (utilization - .75) + .30 * (breadth - .60), .45, 1.45);
            int value = (int)Math.Round(StockValuation.Clamp(scale * quality * 100d, 1d, int.MaxValue));
            var point = new HistoryPoint(month, value, listings.Count);
            CurrentValid = true;
            CurrentBreakdown = (scale, quality, margin, utilization, breadth);
            // 读档后只比较本次会话的有效评分，避免把旧口径和新评分算成涨跌。
            if (scoredThisSession)
                CurrentChange = 100 * ((double)value / recent[recent.Count - 1].Value - 1);
            scoredThisSession = true;
            pendingIndex = point;
            Append(recent, point, RecentLimit);
            return closedMonth;
        }

        internal static bool IsConsecutiveMonth(int previous, int current, int periodsPerYear) =>
            previous > 0 && (previous % MonthScale < periodsPerYear ? current == previous + 1
                : previous % MonthScale == periodsPerYear && current % MonthScale == 1 && current / MonthScale == previous / MonthScale + 1);

        internal void Reset()
        {
            baselineWorkers = baselineLocations = 0;
            baselineMargin = 0;
            month = 0;
            CurrentValid = false;
            CurrentBreakdown = null;
            CurrentChange = null;
            scoredThisSession = false;
            pendingIndex = null;
            pendingPrices.Clear();
            recent.Clear();
            monthly.Clear();
            monthlyPrices.Clear();
            Revision++;
            MonthlyRevision++;
        }

        private static bool ValidMonth(int value) => value >= MonthScale + 1 && value % MonthScale != 0;
        private static bool ValidPrice(int value) => value >= MarketBook.MinPrice && value <= MarketBook.MaxPrice;
        private static bool ValidTicker(int value) => value >= 1001 && value <= 5099 && value % 1000 >= 1 && value % 1000 <= 99;

        private static void Append(List<HistoryPoint> points, HistoryPoint point, int limit)
        {
            if (points.Count == limit) points.RemoveAt(0);
            points.Add(point);
        }
    }
}
