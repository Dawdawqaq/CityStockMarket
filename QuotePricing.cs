namespace CityStockMarket
{
    internal static class QuotePricing
    {
        internal const double MaxMove = .025;
        private const double MarketNoiseAmplitude = .002;
        private const double CompanyNoiseAmplitude = .0045;

        internal static double MarketNoise(uint period, double volatility) => SignedNoise(period) * MarketNoiseAmplitude * volatility;

        internal static int NextPrice(string id, uint period, int price, int fairPrice, double marketNoise, MarketRules rules, ref double velocity)
        {
            uint seed = 2166136261;
            foreach (char character in id)
                seed = unchecked((seed ^ character) * 16777619);

            double companyNoise = SignedNoise(unchecked(seed + period * 0x9e3779b9u)) * CompanyNoiseAmplitude * rules.Volatility;
            double targetMove = rules.Reversion * (fairPrice / (double)price - 1) + marketNoise + companyNoise;

            // 逐次吸收目标涨跌，保留上一拍的方向，降低相邻随机波动反复抵消的概率。
            double retention = rules.Retention;
            double nextMove = retention * velocity + (1 - retention) * targetMove;
            velocity = StockValuation.Clamp(nextMove, -MaxMove, MaxMove);
            return StockValuation.LimitPrice(price * (1 + velocity));
        }

        private static double SignedNoise(uint seed)
        {
            seed ^= seed >> 16;
            seed = unchecked(seed * 0x7feb352du);
            seed ^= seed >> 15;
            seed = unchecked(seed * 0x846ca68bu);
            seed ^= seed >> 16;
            return seed / (double)uint.MaxValue * 2 - 1;
        }
    }
}
