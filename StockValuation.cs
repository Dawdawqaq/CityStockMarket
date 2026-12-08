using System;

namespace CityStockMarket
{
    internal readonly struct ValuationEstimate
    {
        internal readonly int FairPrice;
        internal readonly int? LocationChange;
        internal readonly int? WorkerChange;
        internal readonly double? Utilization;
        internal readonly double Margin;
        internal readonly double TaxRate;
        internal readonly double TaxAdjustment;

        internal ValuationEstimate(int fairPrice, int? locationChange, int? workerChange, double? utilization,
            double margin, double taxRate, double taxAdjustment)
        {
            FairPrice = fairPrice;
            LocationChange = locationChange;
            WorkerChange = workerChange;
            Utilization = utilization;
            Margin = margin;
            TaxRate = taxRate;
            TaxAdjustment = taxAdjustment;
        }
    }

    internal static class StockValuation
    {
        private const double BasePrice = 10000;
        internal const double NeutralTaxRate = 10;

        internal static ValuationEstimate Calculate(
            int locations, int workers, int capacity, long profit, long income,
            double taxRate, int previousLocations, int previousWorkers, double taxSensitivity = 1)
        {
            double utilization = capacity > 0 ? Clamp((double)workers / capacity, 0, 1) : 0;
            double margin = ProfitMargin(profit, income);
            double size = .45 + .35 * Math.Log(1 + locations) + .48 * Math.Log(1 + workers / 20d);
            double operations = .75 + .35 * utilization + .30 * margin;

            // 给小基数设下限，避免仅增加一间营业点或一名员工就大幅改变估值。
            double growth = 0;
            int? locationChange = null;
            int? workerChange = null;
            if (previousLocations > 0)
            {
                locationChange = locations - previousLocations;
                workerChange = workers - previousWorkers;
                double locationGrowth = Clamp(locationChange.Value / (double)Math.Max(previousLocations, 5), -.5, .5);
                double workerGrowth = Clamp(workerChange.Value / (double)Math.Max(previousWorkers, 50), -.5, .5);
                growth = .6 * locationGrowth + .4 * workerGrowth;
            }

            // 税率以百分点表示。这里是政策折溢价，保留企业账面利润的原始口径。
            double maxTaxOffset = Clamp(.12 * taxSensitivity, .06, .30);
            double taxMultiplier = Clamp(1 + .45 * taxSensitivity * (NeutralTaxRate - taxRate) / 100, 1 - maxTaxOffset, 1 + maxTaxOffset);
            int fairPrice = LimitPrice(BasePrice * size * operations * (1 + .55 * growth) * taxMultiplier);
            return new ValuationEstimate(fairPrice, locationChange, workerChange, capacity > 0 ? utilization : (double?)null,
                margin, taxRate, taxMultiplier - 1);
        }

        internal static int LimitPrice(double price) => (int)Math.Round(Clamp(price, ChaosDynamics.MinPrice, ChaosDynamics.MaxPrice));

        internal static double ProfitMargin(long profit, long income) => income > 0 ? Clamp((double)profit / income, -1, 1) : 0;

        internal static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
    }
}
