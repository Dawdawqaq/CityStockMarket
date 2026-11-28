using System;

namespace CityStockMarket
{
    public enum MarketPreset { Relaxed, Elite, Custom }
    public enum ValuationHint { None, Band, Exact }

    internal readonly struct MarketRules
    {
        internal ValuationHint Hint { get; }
        internal double TaxSensitivity { get; }
        internal double Volatility { get; }
        internal decimal DividendMultiplier { get; }
        internal int CommissionBps { get; }
        internal int RecoveryPercent { get; }

        internal double Reversion => StockValuation.Clamp(.15 / Volatility, .06, .20);
        internal double Retention => StockValuation.Clamp(.52 + .12 * (Volatility - 1), .45, .66);

        internal (ValuationHint Hint, double Tax, double Volatility, decimal Dividends, int Commission, int Recovery) Signature =>
            (Hint, TaxSensitivity, Volatility, DividendMultiplier, CommissionBps, RecoveryPercent);

        private MarketRules(ValuationHint hint, int tax, int volatility, int dividends, int commission, int recovery)
        {
            Hint = hint;
            TaxSensitivity = tax / 100d;
            Volatility = volatility / 100d;
            DividendMultiplier = dividends / 100m;
            CommissionBps = commission;
            RecoveryPercent = recovery;
        }

        internal static MarketRules Resolve(MarketPreset preset, ValuationHint hint, int tax, int volatility,
            int dividends, int commission, int recovery) => preset switch
        {
            MarketPreset.Elite => new MarketRules(ValuationHint.None, 180, 180, 150, 25, 50),
            MarketPreset.Custom => new MarketRules(hint is ValuationHint.None or ValuationHint.Exact ? hint : ValuationHint.Band,
                Math.Max(50, Math.Min(250, tax)), Math.Max(50, Math.Min(250, volatility)), Math.Max(0, Math.Min(200, dividends)),
                Math.Max(5, Math.Min(35, commission)), Math.Max(50, Math.Min(90, recovery))),
            _ => new MarketRules(ValuationHint.Band, 100, 85, 100, 15, 80)
        };

        internal bool MatchesTrade(int commissionBps) => commissionBps == CommissionBps;

        internal bool MatchesLiquidation(int commissionBps, int recoveryPercent) =>
            MatchesTrade(commissionBps) && recoveryPercent == RecoveryPercent;

        internal static int ValuationBand(int price, int fairPrice) =>
            100L * price <= 90L * fairPrice ? -1 : 100L * price >= 110L * fairPrice ? 1 : 0;
    }
}
