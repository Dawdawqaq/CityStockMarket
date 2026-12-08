using System;
using System.IO;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using UnityEngine;

namespace CityStockMarket
{
    public sealed class Mod : IMod
    {
        internal static readonly ILog Log = LogManager.GetLogger(nameof(CityStockMarket)).SetShowsErrorsInUI(false);
        internal static string BenchmarkMode { get; private set; }
        internal static bool RedUp => settings?.RedUp ?? false;
        internal static bool ShowNewsTicker => settings?.ShowNewsTicker ?? true;
        internal static bool SyncChirper => settings?.SyncChirper ?? true;
        internal static int SandboxStartingPool => settings?.SandboxStartingPool ?? MarketBook.DefaultSandboxPool;
        internal static int ListingTarget => MarketAdmission.Limit(settings?.ListingCapacity ?? ListingCapacity.Fifty);
        internal static IpoThreshold IpoThreshold => settings?.IpoThreshold ?? IpoThreshold.Standard;
        internal static SelectionMode SelectionMode => settings?.SelectionMode ?? SelectionMode.Balanced;
        internal static int DefaultMarketView => (int)(settings?.DefaultView ?? DefaultView.Market);
        internal static bool EnableDividends => settings?.EnableDividends ?? true;
        internal static MarketRules Rules => MarketRules.Resolve(settings?.MarketPreset ?? MarketPreset.Relaxed,
            settings?.CustomValuationHint ?? ValuationHint.Band, settings?.CustomTaxSensitivity ?? 100,
            settings?.CustomVolatility ?? 100, settings?.CustomDividendMultiplier ?? 100,
            settings?.CustomCommissionBps ?? 15, settings?.CustomLiquidationRecovery ?? 80,
            settings?.CustomMarketRegulation ?? false);
        internal static MarketSettingsSnapshot ReadMarketSettings() => new MarketSettingsSnapshot(Rules,
            (ListingTarget, IpoThreshold, SelectionMode),
            (DirectedInvestmentGlobalCap, DirectedInvestmentPerSeat, DirectedInvestmentCooldownHours, DirectedInvestmentMaxSlots),
            EnableDividends, settings?.IpoApproval == IpoApprovalMode.Manual ? IpoApprovalMode.Manual : IpoApprovalMode.Automatic);
        internal static string ExchangeTitleSuffix => settings?.ExchangeTitleSuffix.Trim() ?? string.Empty;
        internal static string IndexTitleSuffix => settings?.IndexTitleSuffix.Trim() ?? string.Empty;
        internal static int DirectedInvestmentGlobalCap => Math.Min(CashRelief.MaxLimit, Math.Max(0, settings?.DirectedInvestmentGlobalCap ?? CashRelief.DefaultLimit));
        internal static int DirectedInvestmentPerSeat => Math.Min(2_500, Math.Max(500, settings?.DirectedInvestmentPerSeat ?? 1_000));
        internal static int DirectedInvestmentCooldownHours => Math.Min(72, Math.Max(6, settings?.DirectedInvestmentCooldownHours ?? 24));
        internal static int DirectedInvestmentMaxSlots => Math.Min(6, Math.Max(1, settings?.DirectedInvestmentMaxSlots ?? 4));

        private static StockMarketSettings settings;
        private StockMarketSettingsLocale englishLocale;
        private StockMarketSettingsLocale chineseLocale;

        public void OnLoad(UpdateSystem updateSystem)
        {
            string modePath = Path.Combine(Application.persistentDataPath, "ModsData", nameof(CityStockMarket), "benchmark-mode.txt");
            BenchmarkMode = File.Exists(modePath) ? File.ReadAllText(modePath).Trim() : string.Empty;

            if (BenchmarkMode == "baseline" || BenchmarkMode == "sampling")
                updateSystem.UpdateAt<SimulationBenchmarkSystem>(SystemUpdatePhase.GameSimulation);

            if (BenchmarkMode != "baseline")
            {
                settings = new StockMarketSettings(this);
                AssetDatabase.global.LoadSettings(nameof(CityStockMarket), settings, new StockMarketSettings(this));
                englishLocale = new StockMarketSettingsLocale(settings, simplifiedChinese: false);
                chineseLocale = new StockMarketSettingsLocale(settings, simplifiedChinese: true);
                var localization = GameManager.instance.localizationManager;
                localization.AddSource("en-US", englishLocale);
                localization.AddSource("zh-HANS", chineseLocale);
                settings.RegisterInOptionsUI();

                updateSystem.UpdateAt<StockMarketSystem>(SystemUpdatePhase.GameSimulation);
                updateSystem.UpdateAt<StockMarketUiSystem>(SystemUpdatePhase.UIUpdate);
            }

            Log.Info($"城市股市 v{typeof(Mod).Assembly.GetName().Version.ToString(3)} 已加载。");
        }

        public void OnDispose()
        {
            if (settings == null)
                return;

            settings.UnregisterInOptionsUI();
            var localization = GameManager.instance.localizationManager;
            localization.RemoveSource("zh-HANS", chineseLocale);
            localization.RemoveSource("en-US", englishLocale);
            settings = null;
        }
    }
}
