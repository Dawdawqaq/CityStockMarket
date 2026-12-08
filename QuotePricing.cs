using System;

namespace CityStockMarket
{
    internal static class QuotePricing
    {
        internal const double MaxMove = .045;
        internal const double JumpMaxMove = .09;
        private const double MarketNoiseAmplitude = .0045;
        private const double CompanyNoiseAmplitude = .0085;

        internal static double MarketNoise(uint period, double volatility) => SignedNoise(period) * MarketNoiseAmplitude * volatility;

        internal static int NextPrice(string id, uint period, int price, int fairPrice, double marketNoise, MarketRules rules, ref double velocity) =>
            NextPrice(id, period, price, fairPrice, marketNoise, rules, ref velocity, 1.0, 1.0, 1.0, 0.0, 0.0);

        internal static int NextPrice(
            string id,
            uint period,
            int price,
            int fairPrice,
            double marketNoise,
            MarketRules rules,
            ref double velocity,
            double sentimentFairMultiplier,
            double sentimentVolMultiplier,
            double downsideAccel,
            double activeShock,
            double immediateJump)
        {
            uint seed = 2166136261;
            foreach (char character in id)
                seed = unchecked((seed ^ character) * 16777619);

            double effectiveFair = StockValuation.Clamp(
                fairPrice * sentimentFairMultiplier * (1.0 + activeShock),
                ChaosDynamics.MinPrice,
                ChaosDynamics.MaxPrice);
            double vol = rules.Volatility * sentimentVolMultiplier;
            double companyNoise = SignedNoise(unchecked(seed + period * 0x9e3779b9u)) * CompanyNoiseAmplitude * vol;
            double targetMove = rules.Reversion * (effectiveFair / (double)price - 1.0) + marketNoise * sentimentVolMultiplier + companyNoise;
            if (targetMove < 0.0)
                targetMove *= downsideAccel;

            // 逐次吸收目标涨跌，保留上一拍的方向，降低相邻随机波动反复抵消的概率。
            double retention = rules.Retention;
            double nextMove = retention * velocity + (1.0 - retention) * targetMove;
            bool hasJump = Math.Abs(immediateJump) > 1e-6;
            double cap = hasJump ? JumpMaxMove : MaxMove;
            if (hasJump)
                nextMove += immediateJump;

            velocity = StockValuation.Clamp(nextMove, -cap, cap);
            return StockValuation.LimitPrice(price * (1.0 + velocity));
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
