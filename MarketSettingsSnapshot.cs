namespace CityStockMarket
{
    internal readonly struct MarketSettingsSnapshot
    {
        internal MarketRules Rules { get; }
        internal (int Capacity, IpoThreshold Threshold, SelectionMode Mode) Admission { get; }
        internal (int GlobalCap, int PerSeat, int CooldownHours, int MaxSlots) Funding { get; }
        internal bool DividendsEnabled { get; }

        internal MarketSettingsSnapshot(MarketRules rules, (int Capacity, IpoThreshold Threshold, SelectionMode Mode) admission,
            (int GlobalCap, int PerSeat, int CooldownHours, int MaxSlots) funding, bool dividendsEnabled)
        {
            Rules = rules;
            Admission = admission;
            Funding = funding;
            DividendsEnabled = dividendsEnabled;
        }

        internal bool Matches(MarketSettingsSnapshot other) =>
            Rules.Signature == other.Rules.Signature && Admission == other.Admission &&
            Funding == other.Funding && DividendsEnabled == other.DividendsEnabled;
    }
}
