using System;
using System.Collections.Generic;

namespace CityStockMarket
{
    internal sealed class CashRelief
    {
        internal const int DefaultLimit = 200_000;
        internal const int MaxLimit = 500_000;
        // 一个原版模拟日对应 24 个游戏小时。
        private const uint TicksPerDay = 262_144;

        private readonly List<(int Ticker, uint Frame, uint Duration)> paid = new List<(int, uint, uint)>(6);

        internal void Clear() => paid.Clear();

        internal string Availability(int ticker, uint frame, int slots, out int used, out int remainingHours)
        {
            paid.RemoveAll(entry => unchecked(frame - entry.Frame) >= entry.Duration);
            used = paid.Count;
            remainingHours = 0;
            foreach (var entry in paid)
            {
                if (entry.Ticker != ticker) continue;
                ulong remaining = entry.Duration - unchecked(frame - entry.Frame);
                remainingHours = (int)((remaining * 24 + TicksPerDay - 1) / TicksPerDay);
                return MarketText.Get($"该品牌仍在冷却中，剩余 {remainingHours} 游戏小时。", $"The brand is on cooldown for {remainingHours} more game hours.");
            }
            return used >= slots ? MarketText.Get($"{slots} 个定向投资名额均在冷却中。", $"All {slots} funding slots are on cooldown.") : string.Empty;
        }

        internal void Record(int ticker, uint frame, int hours) => paid.Add((ticker, frame, (uint)((long)hours * TicksPerDay / 24)));

        internal static int Slots(int listed, int maximum) => Math.Min(maximum, 1 + listed / 10);

        internal static int EffectiveJobs(int capacity, int workers) => Math.Max(5, Math.Max(capacity, workers));

        internal static int BranchLimit(int jobs, int perSeat, int globalLimit) => (int)Math.Min(globalLimit, (long)jobs * perSeat);

        internal static long CashHeadroom(int companyCash) => (long)int.MaxValue - companyCash;

        internal static int ReceiptCapacity(int companyCash, int policyLimit) => (int)Math.Min(policyLimit, CashHeadroom(companyCash));

        internal static int PlanPayout(int requested, int policyLimit, int companyCash, long available)
        {
            if (requested <= 0 || requested > policyLimit) return 0;
            int credit = Math.Min(requested, ReceiptCapacity(companyCash, policyLimit));
            return credit <= available ? credit : 0;
        }
    }
}
