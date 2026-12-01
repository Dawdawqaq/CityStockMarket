using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Colossal.Serialization.Entities;
using Game;
using Game.Serialization;

namespace CityStockMarket
{
    public sealed partial class DelistingSaveSystem : GameSystemBase, IDefaultSerializable
    {
        internal const int EntryLimit = 4096;
        private const int ArchiveVersion = 1;
        private const int MaximumBytes = 8 * 1024 * 1024;
        internal const int TextLimit = 256;

        internal readonly Dictionary<string, string> Suspended = new Dictionary<string, string>(StringComparer.Ordinal);

        protected override void OnUpdate() { }
        public void SetDefaults(Context context) => Suspended.Clear();

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // 单独分块，沿用原版对缺失 Mod 系统的读取机制。
            using (var stream = new MemoryStream())
            using (var archive = new System.IO.BinaryWriter(stream))
            {
                archive.Write(ArchiveVersion);
                archive.Write(Suspended.Count);
                foreach (var entry in Suspended.OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    archive.Write(entry.Key);
                    archive.Write(entry.Value);
                }
                WriterBlock block = writer.Begin();
                foreach (byte value in stream.ToArray()) writer.Write(value);
                writer.End(block);
            }
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            ReaderBlock block = reader.Begin(out int size);
            Suspended.Clear();
            try
            {
                if (size < 8 || size > MaximumBytes) throw new InvalidDataException();
                var bytes = new byte[size];
                for (int i = 0; i < size; i++) reader.Read(out bytes[i]);
                using (var stream = new MemoryStream(bytes))
                using (var archive = new System.IO.BinaryReader(stream))
                {
                    if (archive.ReadInt32() != ArchiveVersion) throw new InvalidDataException();
                    int count = archive.ReadInt32();
                    if (count < 0 || count > EntryLimit) throw new InvalidDataException();

                    var restored = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                    {
                        string id = archive.ReadString();
                        string name = archive.ReadString();
                        if (id.Length == 0 || id.Length > TextLimit || name.Length > TextLimit || restored.ContainsKey(id))
                            throw new InvalidDataException();
                        restored.Add(id, name);
                    }
                    if (stream.Position != stream.Length) throw new InvalidDataException();
                    foreach (var entry in restored) Suspended.Add(entry.Key, entry.Value);
                }
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is FormatException || error is ArgumentException)
            {
                Mod.Log.Warn("主动退市名单未通过校验。挂牌、持仓和资金记录仍使用独立账本。");
            }
            finally { reader.End(block); }
        }
    }
}
