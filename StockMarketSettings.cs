using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;

namespace CityStockMarket
{
    [FileLocation(nameof(CityStockMarket))]
    [SettingsUITabOrder(DisplayTab, ExchangeTab, InvestmentTab, AboutTab)]
    public sealed class StockMarketSettings : ModSetting
    {
        internal const string AboutTab = "About";
        private const string AboutGroup = "About";
        internal const string DisplayTab = "Display";
        private const string DisplayGroup = "Display";
        internal const string ExchangeTab = "Exchange";
        internal const string InvestmentTab = "DirectedInvestment";
        private string exchangeTitleSuffix = string.Empty;
        private string indexTitleSuffix = string.Empty;

        public StockMarketSettings(IMod mod) : base(mod)
        {
        }

        [SettingsUISection(AboutTab, AboutGroup)]
        [SettingsUIMultilineText]
        public string VersionInfo => string.Empty;

        [SettingsUISection(DisplayTab, DisplayGroup)]
        public bool RedUp { get; set; }

        [SettingsUISection(DisplayTab, DisplayGroup)]
        public bool ShowNewsTicker { get; set; } = true;

        [SettingsUISection(DisplayTab, DisplayGroup)]
        public bool SyncChirper { get; set; } = true;

        [SettingsUISection(DisplayTab, DisplayGroup)]
        public DefaultView DefaultView { get; set; }

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        [SettingsUITextInput]
        public string ExchangeTitleSuffix { get => exchangeTitleSuffix; set => exchangeTitleSuffix = CleanSuffix(value); }

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        [SettingsUITextInput]
        public string IndexTitleSuffix { get => indexTitleSuffix; set => indexTitleSuffix = CleanSuffix(value); }

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        public ListingCapacity ListingCapacity { get; set; } = ListingCapacity.Fifty;

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        public IpoThreshold IpoThreshold { get; set; }

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        public SelectionMode SelectionMode { get; set; }

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        public bool EnableDividends { get; set; } = true;

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        [SettingsUISlider(min = 0, max = MarketBook.MaxSandboxPool, step = 10_000)]
        public int SandboxStartingPool { get; set; } = MarketBook.DefaultSandboxPool;

        [SettingsUISection(InvestmentTab, InvestmentTab)]
        [SettingsUISlider(min = 0, max = CashRelief.MaxLimit, step = 10_000)]
        public int DirectedInvestmentGlobalCap { get; set; } = CashRelief.DefaultLimit;

        [SettingsUISection(InvestmentTab, InvestmentTab)]
        [SettingsUISlider(min = 500, max = 2_500, step = 100)]
        public int DirectedInvestmentPerSeat { get; set; } = 1_000;

        [SettingsUISection(InvestmentTab, InvestmentTab)]
        [SettingsUISlider(min = 6, max = 72, step = 6)]
        public int DirectedInvestmentCooldownHours { get; set; } = 24;

        [SettingsUISection(InvestmentTab, InvestmentTab)]
        [SettingsUISlider(min = 1, max = 6, step = 1)]
        public int DirectedInvestmentMaxSlots { get; set; } = 4;

        private static string CleanSuffix(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var clean = new StringBuilder(value.Length);
            foreach (char character in value)
                if (!char.IsControl(character)) clean.Append(character);
            string input = clean.ToString();
            int[] characters = StringInfo.ParseCombiningCharacters(input);
            return characters.Length <= 16 ? input : input.Substring(0, characters[16]);
        }

        public override void SetDefaults()
        {
            RedUp = false;
            ShowNewsTicker = true;
            SyncChirper = true;
            DefaultView = DefaultView.Market;
            ExchangeTitleSuffix = IndexTitleSuffix = string.Empty;
            ListingCapacity = ListingCapacity.Fifty;
            IpoThreshold = IpoThreshold.Standard;
            SelectionMode = SelectionMode.Balanced;
            EnableDividends = true;
            SandboxStartingPool = MarketBook.DefaultSandboxPool;
            DirectedInvestmentGlobalCap = CashRelief.DefaultLimit;
            DirectedInvestmentPerSeat = 1_000;
            DirectedInvestmentCooldownHours = 24;
            DirectedInvestmentMaxSlots = 4;
        }
    }

    internal sealed class StockMarketSettingsLocale : IDictionarySource
    {
        private readonly StockMarketSettings settings;
        private readonly bool simplifiedChinese;

        internal StockMarketSettingsLocale(StockMarketSettings settings, bool simplifiedChinese)
        {
            this.settings = settings;
            this.simplifiedChinese = simplifiedChinese;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            string version = typeof(Mod).Assembly.GetName().Version.ToString(3);
            var entries = new Dictionary<string, string>
            {
                [settings.GetSettingsLocaleID()] = simplifiedChinese ? "城市股市" : "City Stock Market",
                [settings.GetOptionTabLocaleID(StockMarketSettings.AboutTab)] = simplifiedChinese ? "关于" : "About",
                [settings.GetOptionTabLocaleID(StockMarketSettings.DisplayTab)] = simplifiedChinese ? "显示" : "Display",
                [settings.GetOptionTabLocaleID(StockMarketSettings.ExchangeTab)] = simplifiedChinese ? "交易所" : "Exchange",
                [settings.GetOptionTabLocaleID(StockMarketSettings.InvestmentTab)] = simplifiedChinese ? "定向投资" : "Directed investment",
                [settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.RedUp))] = simplifiedChinese ? "红涨绿跌" : "Red for gains",
                [settings.GetOptionDescLocaleID(nameof(StockMarketSettings.RedUp))] = simplifiedChinese
                    ? "开启时用红色表示上涨和盈利，用绿色表示下跌和亏损。关闭时采用绿涨红跌。"
                    : "Use red for gains and green for losses. Turn off for green gains and red losses.",
                [settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.ShowNewsTicker))] = simplifiedChinese ? "显示滚动新闻" : "Show market news ticker",
                [settings.GetOptionDescLocaleID(nameof(StockMarketSettings.ShowNewsTicker))] = simplifiedChinese
                    ? "在城市股市看板滚动播报企业经营动态与行情快讯。"
                    : "Rotate company updates and market headlines in the stock market panel.",
                [settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.SyncChirper))] = simplifiedChinese
                    ? "同步重点新闻到微谈（需 Custom Chirps）" : "Send headlines to Chirper (requires Custom Chirps)",
                [settings.GetOptionDescLocaleID(nameof(StockMarketSettings.SyncChirper))] = simplifiedChinese
                    ? "请额外下载 Custom Chirps（Paradox Mods 编号 121812），并在同一播放集中启用。启用后，重点消息可在微谈中查看，股市看板上的滚动新闻由独立开关控制。"
                    : "Download Custom Chirps (Paradox Mods ID 121812) and enable it in the same playset. Priority headlines then appear in Chirper. The board ticker has its own setting.",
                [settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.SandboxStartingPool))] = simplifiedChinese
                    ? "无限金钱档初始投资池" : "Starting investment pool in unlimited-money cities",
                [settings.GetOptionDescLocaleID(nameof(StockMarketSettings.SandboxStartingPool))] = simplifiedChinese
                    ? "设置无限金钱档首次建立股市账户时的资金。已建立的账户继续使用存档中的余额。"
                    : "Sets the opening balance for newly created market accounts in unlimited-money cities. Existing accounts keep their saved balance.",
                [settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.VersionInfo))] = simplifiedChinese
                    ? $"版本 {version}\n进入城市后，点击左上角的 K 线图标打开股市。"
                    : $"Version {version}\nOpen the market from the candlestick icon in the top-left corner of a city."
            };
            Option(nameof(StockMarketSettings.DefaultView), "默认页面", "Default tab", "每次打开股市看板时进入的页面。", "The tab selected each time the market panel opens.");
            Option(nameof(StockMarketSettings.ExchangeTitleSuffix), "交易所名称后缀", "Exchange name suffix", "城市名后的文字，最多 16 字。留空使用证券交易所。", "Up to 16 characters after the city name. Leave empty for the default.");
            Option(nameof(StockMarketSettings.IndexTitleSuffix), "综指名称后缀", "Index name suffix", "城市名后的文字，最多 16 字。留空使用综指。", "Up to 16 characters after the city name. Leave empty for the default.");
            Option(nameof(StockMarketSettings.ListingCapacity), "上市容量", "Listing capacity", "新股上市的目标上限，已有股票继续保留。", "Target for new listings. Existing stocks are retained.");
            Option(nameof(StockMarketSettings.IpoThreshold), "新股上市门槛", "IPO threshold", "新股必须有在岗人员。该门槛仅影响后续上市。", "A new listing must have active employees. Applies to future listings.");
            Option(nameof(StockMarketSettings.SelectionMode), "新股选取模式", "Listing selection", "按细分行业补足配额，或优先录取在岗人数最多的品牌。", "Fill industry quotas by subsector, or prioritize brands by workforce.");
            Option(nameof(StockMarketSettings.EnableDividends), "盈利股月度分红", "Monthly dividends from profitable stocks", "跨月后按首份有效经营快照和当时的持仓派息。可在投资账户查看结算结果。", "Pay dividends based on holdings and the first valid market snapshot after the month rolls over. See the result in the investment account.");
            Option(nameof(StockMarketSettings.DirectedInvestmentGlobalCap), "全局单笔上限", "Maximum single payment", "设为 0 时关闭。提高限额会增加单笔财政支出，营业点仍受岗位额度限制。", "Set to 0 to disable. Higher values allow larger payments; branch limits also apply.");
            Option(nameof(StockMarketSettings.DirectedInvestmentPerSeat), "单岗位拨款额度", "Funding per job", "按营业点岗位计算额度。调高会让小门店也能收到更多款项。", "Sets the branch cap per job. Higher values also increase small branches' caps.");
            Option(nameof(StockMarketSettings.DirectedInvestmentCooldownHours), "同品牌冷却（游戏小时）", "Brand cooldown (game hours)", "缩短冷却可更频繁拨款。本次设置用于后续拨款。", "Shorter cooldowns allow more frequent funding. Applies to future payments.");
            Option(nameof(StockMarketSettings.DirectedInvestmentMaxSlots), "全城最高冷却名额", "Maximum citywide slots", "实际名额随上市数增加。提高上限可同时扶持更多品牌。", "Available slots grow with listing count. Higher limits allow more brands to be funded concurrently.");
            EnumLabel(DefaultView.Market, "行情", "Market");
            EnumLabel(DefaultView.Index, "综指", "Index");
            EnumLabel(DefaultView.Portfolio, "持仓", "Portfolio");
            EnumLabel(ListingCapacity.Thirty, "30 · 精英 30", "30 · Elite 30");
            EnumLabel(ListingCapacity.Fifty, "50 · 标普 50", "50 · S&P 50");
            EnumLabel(ListingCapacity.Sixty, "60 · 全产业链 60", "60 · 60 across industries");
            EnumLabel(IpoThreshold.Relaxed, "宽松（≥1 人）", "Relaxed (1+ employee)");
            EnumLabel(IpoThreshold.Standard, "规范（≥10 人或 ≥2 店）", "Standard (10+ employees or 2+ locations)");
            EnumLabel(IpoThreshold.Strict, "严格（≥30 人或 ≥3 店）", "Strict (30+ employees or 3+ locations)");
            EnumLabel(SelectionMode.Balanced, "细分均衡", "Balanced subsectors");
            EnumLabel(SelectionMode.ScaleFirst, "规模优先（不限板块）", "Workforce first (all sectors)");
            return entries;

            void Option(string name, string labelZh, string labelEn, string descriptionZh, string descriptionEn)
            {
                entries[settings.GetOptionLabelLocaleID(name)] = simplifiedChinese ? labelZh : labelEn;
                entries[settings.GetOptionDescLocaleID(name)] = simplifiedChinese ? descriptionZh : descriptionEn;
            }
            void EnumLabel<T>(T value, string zh, string en) where T : Enum =>
                entries[settings.GetEnumValueLocaleID(value)] = simplifiedChinese ? zh : en;
        }

        public void Unload()
        {
        }
    }
}
