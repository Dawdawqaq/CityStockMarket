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
        private const int LedgerFormatVersion = 4;
        private const int LegacyAccountLimit = 2_048;

        internal readonly Dictionary<int, RiskPosition> RiskPositions = new Dictionary<int, RiskPosition>();
        internal readonly HashSet<int> IssuedTickers = new HashSet<int>();
        internal readonly MarketSentimentState Sentiment = new MarketSentimentState();
        internal readonly RegulatoryState Regulatory = new RegulatoryState();

        internal long PendingPlayerCredit;
        internal int IssueMonth;
        internal bool LoadFailed { get; private set; }

        protected override void OnUpdate() { }

        internal void Reset()
        {
            RiskPositions.Clear();
            IssuedTickers.Clear();
            Sentiment.Reset();
            Regulatory.Reset();
            PendingPlayerCredit = 0;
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
            RequireLedgerSave(version >= 1 && version <= LedgerFormatVersion);
            reader.Read(out long pending);
            RequireLedgerSave(pending >= 0 && pending <= MarketBook.CashLimit);

            if (version <= 3)
            {
                // 跳过旧版测试存档的居民资金池字段，保持向前兼容。
                reader.Read(out byte investing);
                reader.Read(out long _);
                reader.Read(out long _);
                reader.Read(out int accountCount);
                RequireLedgerSave(investing <= 1 && accountCount >= 0 && accountCount <= LegacyAccountLimit);
                for (int i = 0; i < accountCount; i++)
                {
                    reader.Read(out Entity _);
                    reader.Read(out long _);
                }
            }

            reader.Read(out int positionCount);
            RequireLedgerSave(positionCount >= 0 && positionCount <= MarketBook.ListingLimit);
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
            }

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
