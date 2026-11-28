using System;
using Game.SceneFlow;

namespace CityStockMarket
{
    internal static class MarketText
    {
        internal static bool IsChinese => string.Equals(GameManager.instance?.localizationManager?.activeLocaleId,
            "zh-HANS", StringComparison.OrdinalIgnoreCase);

        internal static string Locale => IsChinese ? "zh" : "en";

        internal static string Get(string chinese, string english) => IsChinese ? chinese : english;
    }
}
