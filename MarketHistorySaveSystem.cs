using Colossal.Serialization.Entities;
using Game;
using Game.Serialization;

namespace CityStockMarket
{
    public sealed partial class MarketHistorySaveSystem : GameSystemBase, IDefaultSerializable
    {
        internal MarketHistory History { get; } = new MarketHistory();

        protected override void OnUpdate() { }

        public void SetDefaults(Context context) => History.Reset();

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // 由游戏为独立系统存档分块，缺少此系统时原版加载器会跳过该块。
            WriterBlock block = writer.Begin();
            foreach (byte value in History.Export()) writer.Write(value);
            writer.End(block);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            ReaderBlock block = reader.Begin(out int size);
            History.Reset();
            try
            {
                if (size > 0 && size <= MarketHistory.MaximumArchiveBytes)
                {
                    var data = new byte[size];
                    for (int i = 0; i < data.Length; i++) reader.Read(out data[i]);
                    if (History.TryRestore(data)) return;
                }
                Mod.Log.Warn("城市综指历史块未通过校验，将重新开始记录。");
            }
            finally
            {
                reader.End(block);
            }
        }
    }
}
