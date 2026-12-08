using System;

namespace CityStockMarket
{
    internal enum FinanceAction { Margin = 1, Short, Close, Subscribe, EnableResidents, RedeemResidents, SettleInquiry, DefyInquiry, StabilizeMarket }

    internal readonly struct RiskPosition
    {
        internal readonly int Shares;
        internal readonly int EntryPrice;
        internal readonly long OpeningFee;
        internal readonly bool Short;
        internal long Notional => (long)Shares * EntryPrice;
        internal long Loan => Short ? 0 : Notional / 2;
        internal long FinanceFee => Short ? (Notional + 100) / 200 : (Loan + 100) / 200;
        internal long Escrow => Short ? Notional * 2 : 0;
        internal long OpeningDebit => Notional - Loan + OpeningFee;

        internal RiskPosition(int shares, int entryPrice, long openingFee, bool isShort)
        {
            Shares = shares;
            EntryPrice = entryPrice;
            OpeningFee = openingFee;
            Short = isShort;
        }

        internal (long Repayment, long PlayerCredit, long Loss) Close(int price, int commissionBps)
        {
            long value = (long)Shares * price;
            long fee = ChaosDynamics.CommissionFor(value, commissionBps);
            if (Short)
            {
                long obligation = value + fee + FinanceFee;
                return (0, Math.Max(0, Escrow - obligation), Math.Max(0, obligation - Escrow));
            }

            long available = Math.Max(0, value - fee);
            long repayment = Math.Min(available, Loan + FinanceFee);
            return (repayment, available - repayment, Math.Max(0, Loan - repayment));
        }

        internal bool NeedsLiquidation(int price, int commissionBps)
        {
            long marked = (long)Shares * price;
            long equity = Close(price, commissionBps).PlayerCredit;
            return equity * 4 <= marked;
        }
    }

    internal sealed class ResidentFund
    {
        internal const long CapitalLimit = ChaosDynamics.MaxResidentCapitalLimit;
        internal const long UnitLimit = ChaosDynamics.MaxResidentUnitLimit;
        internal const int AccountLimit = 2_048;
        internal const int ReserveFloor = 1_000;
        internal const int MaxContributionPercent = 5;
        internal long Cash { get; private set; }
        internal long TotalUnits { get; private set; }
        internal long ForfeitedUnits { get; private set; }

        internal void Load(long cash, long totalUnits, long forfeitedUnits)
        {
            Cash = cash;
            TotalUnits = totalUnits;
            ForfeitedUnits = forfeitedUnits;
        }

        internal double NavRatio(long outstandingLoans) =>
            TotalUnits > 0 ? Math.Max(0.0, (Cash + outstandingLoans) / (double)TotalUnits) : 1.0;

        internal static int Contribution(
            int cash,
            uint dailySpend,
            long roomCents,
            int reserveFloor,
            int contributionPercent,
            int maxContribution)
        {
            long reserve = Math.Max(Math.Max(ReserveFloor, reserveFloor), 7L * dailySpend);
            long surplus = Math.Max(0L, cash - reserve);
            long pct = Math.Max(0, Math.Min(MaxContributionPercent, contributionPercent));
            return (int)Math.Min(maxContribution, Math.Min(surplus * pct / 100L, Math.Max(0L, roomCents / 100L)));
        }

        internal long QuoteUnits(int amount, int maxContribution, long stageCapitalLimit)
        {
            long effectiveCap = Math.Min(CapitalLimit, stageCapitalLimit);
            long cents = 100L * amount;
            if (amount <= 0 || amount > maxContribution || cents > effectiveCap - Cash)
                return 0;
            if (TotalUnits == 0) return cents;
            if (Cash <= 0) return 0;
            long units = (long)Math.Floor((decimal)cents * TotalUnits / Cash);
            return units <= UnitLimit - TotalUnits ? units : 0;
        }

        internal void Deposit(int amount, long units)
        {
            Cash += 100L * amount;
            TotalUnits += units;
        }

        internal int Redemption(long units) => units > 0 && units <= TotalUnits
            ? (int)Math.Floor((decimal)Cash * units / TotalUnits / 100m)
            : 0;

        internal void Redeem(int amount, long units)
        {
            Cash -= 100L * amount;
            TotalUnits -= units;
            // 末次赎回未满整元的尾数归资金池，避免下一个家庭多领。
            if (TotalUnits == 0 && Cash > 0)
                TotalUnits = ForfeitedUnits = Cash;
        }

        internal void Forfeit(long units) => ForfeitedUnits += units;
        internal void Lend(long amount) => Cash -= amount;
        internal void Collect(long amount) => Cash += amount;
    }
}
