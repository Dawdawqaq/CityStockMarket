using System;

namespace CityStockMarket
{
    internal enum FinanceAction { Margin = 1, Short = 2, Close = 3, Subscribe = 4, SettleInquiry = 7, DefyInquiry = 8, StabilizeMarket = 9 }

    internal readonly struct RiskPosition
    {
        internal readonly int Shares;
        internal readonly int EntryPrice;
        internal readonly long OpeningFee;
        internal readonly bool Short;
        internal long Notional => (long)Shares * EntryPrice;
        internal long Loan => Short ? 0 : Notional / 2;
        internal long Escrow => Short ? Notional * 2 : 0;
        internal long OpeningDebit => Notional - Loan + OpeningFee;

        internal RiskPosition(int shares, int entryPrice, long openingFee, bool isShort)
        {
            Shares = shares;
            EntryPrice = entryPrice;
            OpeningFee = openingFee;
            Short = isShort;
        }

        internal long FinanceFee(int financeFeeBps = ChaosDynamics.BaseFinanceFeeBps) =>
            ChaosDynamics.FinanceFeeFor(Short ? Notional : Loan, financeFeeBps);

        internal (long Repayment, long PlayerCredit, long Loss) Close(int price, int commissionBps, int financeFeeBps = ChaosDynamics.BaseFinanceFeeBps)
        {
            long value = (long)Shares * price;
            long fee = ChaosDynamics.CommissionFor(value, commissionBps);
            long financeFee = FinanceFee(financeFeeBps);
            if (Short)
            {
                long obligation = value + fee + financeFee;
                return (0, Math.Max(0, Escrow - obligation), Math.Max(0, obligation - Escrow));
            }

            long available = Math.Max(0, value - fee);
            long repayment = Math.Min(available, Loan + financeFee);
            return (repayment, available - repayment, Math.Max(0, Loan - repayment));
        }

        internal bool NeedsLiquidation(int price, int commissionBps, int financeFeeBps = ChaosDynamics.BaseFinanceFeeBps)
        {
            long marked = (long)Shares * price;
            long equity = Close(price, commissionBps, financeFeeBps).PlayerCredit;
            return equity * 4 <= marked;
        }
    }
}
