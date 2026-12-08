using System;
using System.Collections.Generic;
using System.IO;
using Colossal.Serialization.Entities;
using Game;
using Game.Serialization;
using Unity.Entities;

namespace CityStockMarket
{
    public sealed partial class ChaosSaveSystem : GameSystemBase, IDefaultSerializable
    {
        private const int LedgerFormatVersion = 3;

        internal readonly Dictionary<int, RiskPosition> RiskPositions = new Dictionary<int, RiskPosition>();
        internal readonly ResidentFund ResidentFund = new ResidentFund();
        internal readonly Dictionary<Entity, long> ResidentAccounts = new Dictionary<Entity, long>(ResidentFund.AccountLimit);
        internal readonly HashSet<int> IssuedTickers = new HashSet<int>();
        internal readonly MarketSentimentState Sentiment = new MarketSentimentState();
        internal readonly RegulatoryState Regulatory = new RegulatoryState();

        internal long PendingPlayerCredit;
        internal bool ResidentsInvesting;
        internal int IssueMonth;
        internal bool LoadFailed { get; private set; }

        protected override void OnUpdate() { }

        internal void Reset()
        {
            RiskPositions.Clear();
            ResidentAccounts.Clear();
            IssuedTickers.Clear();
            ResidentFund.Load(0, 0, 0);
            Sentiment.Reset();
            Regulatory.Reset();
            PendingPlayerCredit = 0;
            ResidentsInvesting = false;
            IssueMonth = 0;
            LoadFailed = false;
        }

        internal void MarkLoadFailed() => LoadFailed = true;

        public void SetDefaults(Context context) => Reset();

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            if (LoadFailed)
                throw new InvalidDataException("金融账本未能载入，已阻止覆盖存档。");
            writer.Write(LedgerFormatVersion);
            writer.Write(PendingPlayerCredit);
            writer.Write((byte)(ResidentsInvesting ? 1 : 0));
            writer.Write(ResidentFund.Cash);
            writer.Write(ResidentFund.ForfeitedUnits);
            writer.Write(ResidentAccounts.Count);
            foreach (var entry in ResidentAccounts)
            {
                // 由原版存档系统重映射实体引用，避免用会被复用的实体编号识别家庭。
                writer.Write(entry.Key);
                writer.Write(entry.Value);
            }
            writer.Write(RiskPositions.Count);
            foreach (var entry in RiskPositions)
            {
                writer.Write(entry.Key);
                writer.Write(entry.Value.Shares);
                writer.Write(entry.Value.EntryPrice);
                writer.Write(entry.Value.OpeningFee);
                writer.Write((byte)(entry.Value.Short ? 1 : 0));
            }
            writer.Write(IssueMonth);
            writer.Write(IssuedTickers.Count);
            foreach (int ticker in IssuedTickers) writer.Write(ticker);

            writer.Write(Sentiment.Score);
            writer.Write(Sentiment.Momentum);
            writer.Write(Sentiment.OverheatTicks);
            writer.Write(Sentiment.PanicTicks);

            writer.Write(Regulatory.Scrutiny);
            writer.Write((byte)(Regulatory.InquiryActive ? 1 : 0));
            writer.Write(Regulatory.PendingFineCents);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            Reset();
            LoadFailed = true;
            reader.Read(out int version);
            RequireLedgerSave(version == 1 || version == 2 || version == LedgerFormatVersion);
            reader.Read(out long pending);
            reader.Read(out byte investing);
            reader.Read(out long cash);
            reader.Read(out long forfeited);
            reader.Read(out int accountCount);
            RequireLedgerSave(pending >= 0 && pending <= MarketBook.CashLimit && investing <= 1 &&
                cash >= 0 && cash <= ResidentFund.CapitalLimit && forfeited >= 0 && forfeited <= ResidentFund.UnitLimit &&
                accountCount >= 0 && accountCount <= ResidentFund.AccountLimit);

            long totalUnits = forfeited;
            for (int i = 0; i < accountCount; i++)
            {
                reader.Read(out Entity household);
                reader.Read(out long units);
                RequireLedgerSave(units > 0 && units <= ResidentFund.UnitLimit - totalUnits);
                totalUnits += units;
                if (household == Entity.Null) forfeited += units;
                else
                {
                    RequireLedgerSave(!ResidentAccounts.ContainsKey(household));
                    ResidentAccounts.Add(household, units);
                }
            }

            reader.Read(out int positionCount);
            RequireLedgerSave(positionCount >= 0 && positionCount <= MarketBook.ListingLimit);
            long totalLoan = 0;
            for (int i = 0; i < positionCount; i++)
            {
                reader.Read(out int ticker);
                reader.Read(out int shares);
                reader.Read(out int price);
                reader.Read(out long fee);
                reader.Read(out byte isShort);
                RequireLedgerSave(ticker >= 1001 && ticker <= 5099 &&
                    shares > 0 && shares <= ChaosDynamics.MaxRiskShareLimit &&
                    price >= MarketBook.MinPrice && price <= MarketBook.MaxPrice &&
                    isShort <= 1 && fee >= 0 && fee <= (long)shares * price);
                var position = new RiskPosition(shares, price, fee, isShort == 1);
                RequireLedgerSave(!RiskPositions.ContainsKey(ticker));
                RiskPositions.Add(ticker, position);
                totalLoan += position.Loan;
            }
            RequireLedgerSave(cash + totalLoan <= ResidentFund.CapitalLimit && (totalUnits > 0 || cash + totalLoan == 0));

            reader.Read(out int month);
            reader.Read(out int issues);
            RequireLedgerSave(month >= 0 && issues >= 0 && issues <= 500 && (month > 0 || issues == 0));
            for (int i = 0; i < issues; i++)
            {
                reader.Read(out int ticker);
                RequireLedgerSave(ticker >= 1001 && ticker <= 5099 && IssuedTickers.Add(ticker));
            }

            if (version >= 2)
            {
                reader.Read(out double score);
                reader.Read(out double momentum);
                reader.Read(out int overheat);
                reader.Read(out int panic);
                RequireLedgerSave(!double.IsNaN(score) && !double.IsInfinity(score) && score >= 0.0 && score <= 100.0 &&
                    !double.IsNaN(momentum) && !double.IsInfinity(momentum) && Math.Abs(momentum) <= MarketSentimentState.MaxMomentum &&
                    overheat >= 0 && panic >= 0);
                Sentiment.Load(score, momentum, overheat, panic);
            }
            else
            {
                Sentiment.Reset();
            }

            if (version >= 3)
            {
                reader.Read(out double scrutiny);
                reader.Read(out byte inquiryActive);
                reader.Read(out long pendingFine);
                RequireLedgerSave(!double.IsNaN(scrutiny) && !double.IsInfinity(scrutiny) && scrutiny >= 0.0 && scrutiny <= 100.0 &&
                    inquiryActive <= 1 && pendingFine >= 0L && pendingFine <= MarketBook.CashLimit);
                Regulatory.Load(scrutiny, inquiryActive == 1, pendingFine);
            }
            else
            {
                Regulatory.Reset();
            }

            ResidentFund.Load(cash, totalUnits, forfeited);
            ResidentsInvesting = investing == 1;
            PendingPlayerCredit = pending;
            IssueMonth = month;
            LoadFailed = false;
        }

        private static void RequireLedgerSave(bool valid)
        {
            if (!valid) throw new InvalidDataException("金融账本版本或数值无效，已停止金融结算。");
        }
    }
}
