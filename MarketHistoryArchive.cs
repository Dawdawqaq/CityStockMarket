using System;
using System.Collections.Generic;
using System.IO;

namespace CityStockMarket
{
    internal sealed partial class MarketHistory
    {
        private const int ArchiveVersion = 1;
        internal const int MaximumArchiveBytes = 256 * 1024;

        internal byte[] Export()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(ArchiveVersion);
                writer.Write(month);
                writer.Write(baselineWorkers);
                writer.Write(baselineLocations);
                writer.Write(baselineMargin);
                WriteSeries(writer, recent, true);
                WriteSeries(writer, monthly, true);
                writer.Write(pendingPrices.Count);
                foreach (var entry in pendingPrices)
                {
                    writer.Write(entry.Key);
                    writer.Write(entry.Value.Value);
                }
                writer.Write(monthlyPrices.Count);
                foreach (var entry in monthlyPrices)
                {
                    writer.Write(entry.Key);
                    WriteSeries(writer, entry.Value, false);
                }
                return stream.ToArray();
            }
        }

        internal bool TryRestore(byte[] data)
        {
            if (data.Length == 0 || data.Length > MaximumArchiveBytes) return false;

            // 整块先在临时账本中验证，错误记录不能覆盖当前状态或污染交易账本。
            var restored = new MarketHistory();
            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var reader = new BinaryReader(stream))
                {
                    restored.ReadArchive(reader);
                    if (stream.Position != stream.Length) return false;
                }
            }
            catch (EndOfStreamException) { return false; }
            catch (InvalidDataException) { return false; }

            Reset();
            month = restored.month;
            baselineWorkers = restored.baselineWorkers;
            baselineLocations = restored.baselineLocations;
            baselineMargin = restored.baselineMargin;
            pendingIndex = restored.pendingIndex;
            recent.AddRange(restored.recent);
            monthly.AddRange(restored.monthly);
            foreach (var entry in restored.pendingPrices) pendingPrices.Add(entry.Key, entry.Value);
            foreach (var entry in restored.monthlyPrices) monthlyPrices.Add(entry.Key, entry.Value);
            return true;
        }

        private void ReadArchive(BinaryReader reader)
        {
            if (reader.ReadInt32() != ArchiveVersion) throw new InvalidDataException();
            month = reader.ReadInt32();
            baselineWorkers = reader.ReadInt64();
            baselineLocations = reader.ReadInt64();
            baselineMargin = reader.ReadDouble();
            if ((month != 0 && !ValidMonth(month)) || baselineWorkers < 0 || baselineLocations < 0 ||
                (baselineWorkers == 0) != (baselineLocations == 0) ||
                double.IsNaN(baselineMargin) || Math.Abs(baselineMargin) > 1)
                throw new InvalidDataException();

            ReadSeries(reader, recent, RecentLimit, true, false);
            ReadSeries(reader, monthly, MonthlyLimit, true, true);
            if (baselineWorkers == 0 && (recent.Count > 0 || monthly.Count > 0)) throw new InvalidDataException();
            if (recent.Count > 0 && recent[recent.Count - 1].Month == month)
                pendingIndex = recent[recent.Count - 1];

            int pending = ReadCount(reader, MarketBook.ListingLimit);
            for (int i = 0; i < pending; i++)
            {
                int ticker = reader.ReadInt32();
                int value = reader.ReadInt32();
                if (!ValidMonth(month) || !ValidTicker(ticker) || !ValidPrice(value) || pendingPrices.ContainsKey(ticker))
                    throw new InvalidDataException();
                pendingPrices.Add(ticker, new HistoryPoint(month, value));
            }
            int stocks = ReadCount(reader, MarketBook.ListingLimit);
            for (int i = 0; i < stocks; i++)
            {
                int ticker = reader.ReadInt32();
                if (!ValidTicker(ticker) || monthlyPrices.ContainsKey(ticker)) throw new InvalidDataException();
                var prices = new List<HistoryPoint>();
                ReadSeries(reader, prices, MonthlyLimit, false, true);
                if (prices.Count == 0) throw new InvalidDataException();
                monthlyPrices.Add(ticker, prices);
            }
        }

        private static void WriteSeries(BinaryWriter writer, List<HistoryPoint> points, bool includeListed)
        {
            writer.Write(points.Count);
            foreach (HistoryPoint point in points)
            {
                writer.Write(point.Month);
                writer.Write(point.Value);
                if (includeListed) writer.Write(point.Listed);
            }
        }

        private void ReadSeries(BinaryReader reader, List<HistoryPoint> points, int limit, bool includeListed, bool closed)
        {
            int count = ReadCount(reader, limit);
            int previous = 0;
            for (int i = 0; i < count; i++)
            {
                int date = reader.ReadInt32();
                int value = reader.ReadInt32();
                int listed = includeListed ? reader.ReadInt32() : 0;
                if (!ValidMonth(date) || date < previous || date > month ||
                    (closed && (date == previous || date == month)) ||
                    (includeListed ? value <= 0 || listed < 0 || listed > MarketBook.ListingLimit : !ValidPrice(value)))
                    throw new InvalidDataException();
                points.Add(new HistoryPoint(date, value, listed));
                previous = date;
            }
        }

        private static int ReadCount(BinaryReader reader, int limit)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > limit) throw new InvalidDataException();
            return count;
        }
    }
}
