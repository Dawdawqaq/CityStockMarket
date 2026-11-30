namespace CityStockMarket
{
    public enum ListingCapacity { Thirty = 30, Fifty = 50, Sixty = 60 }
    public enum IpoThreshold { Standard, Relaxed, Strict }
    public enum SelectionMode { Balanced, ScaleFirst }
    public enum IpoApprovalMode { Automatic, Manual }
    public enum DefaultView { Market, Index, Portfolio }

    internal static class MarketAdmission
    {
        private static readonly int[] ThirtyQuotas = { 10, 8, 5, 5, 2 };
        private static readonly int[] FiftyQuotas = { 16, 14, 8, 8, 4 };
        private static readonly int[] SixtyQuotas = { 18, 16, 10, 10, 6 };

        internal static int Limit(ListingCapacity capacity) => capacity switch
        {
            ListingCapacity.Thirty => 30,
            ListingCapacity.Sixty => 60,
            _ => 50
        };

        internal static int[] Quotas(int limit) => limit switch
        {
            30 => ThirtyQuotas,
            60 => SixtyQuotas,
            _ => FiftyQuotas
        };

        internal static int OpenSlots(int targetCapacity, int occupied, int total) =>
            System.Math.Min(System.Math.Max(0, targetCapacity - occupied), MarketBook.ListingLimit - total);

        internal static (int Minimum, int Maximum) IssuePriceBand(int suggestedPrice) =>
            (System.Math.Max(MarketBook.MinPrice, (suggestedPrice * 90 + 99) / 100),
             System.Math.Min(MarketBook.MaxPrice, suggestedPrice * 110 / 100));

        internal static bool IsEligible(IpoThreshold threshold, int workers, int locations) => workers > 0 && threshold switch
        {
            IpoThreshold.Relaxed => true,
            IpoThreshold.Strict => workers >= 30 || locations >= 3,
            _ => workers >= 10 || locations >= 2
        };
    }
}
