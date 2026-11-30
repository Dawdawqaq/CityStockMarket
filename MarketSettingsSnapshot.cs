namespace CityStockMarket
{
    internal readonly struct MarketSettingsSnapshot
    {
        internal MarketRules Rules { get; }
        internal (int Capacity, IpoThreshold Threshold, SelectionMode Mode) Admission { get; }
        internal (int GlobalCap, int PerSeat, int CooldownHours, int MaxSlots) Funding { get; }
        internal bool DividendsEnabled { get; }
        internal IpoApprovalMode ApprovalMode { get; }

        internal MarketSettingsSnapshot(MarketRules rules, (int Capacity, IpoThreshold Threshold, SelectionMode Mode) admission,
            (int GlobalCap, int PerSeat, int CooldownHours, int MaxSlots) funding, bool dividendsEnabled, IpoApprovalMode approvalMode = IpoApprovalMode.Automatic)
        {
            Rules = rules;
            Admission = admission;
            Funding = funding;
            DividendsEnabled = dividendsEnabled;
            ApprovalMode = approvalMode;
        }

        internal bool Matches(MarketSettingsSnapshot other) =>
            Rules.Signature == other.Rules.Signature && Admission == other.Admission &&
            Funding == other.Funding && DividendsEnabled == other.DividendsEnabled && ApprovalMode == other.ApprovalMode;
    }
}
