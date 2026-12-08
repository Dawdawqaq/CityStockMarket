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
    [SettingsUITabOrder(DisplayTab, RulesTab, ExchangeTab, InvestmentTab, AboutTab)]
    public sealed class StockMarketSettings : ModSetting
    {
        internal const string AboutTab = "About";
        private const string AboutGroup = "About";
        internal const string DisplayTab = "Display";
        private const string DisplayGroup = "Display";
        internal const string RulesTab = "Rules";
        internal const string ExchangeTab = "Exchange";
        internal const string InvestmentTab = "DirectedInvestment";
        private string exchangeTitleSuffix = string.Empty;
        private string indexTitleSuffix = string.Empty;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIMultilineText]
        public string RulesTiming => string.Empty;

        [SettingsUISection(ExchangeTab, ExchangeTab)]
        [SettingsUIMultilineText]
        public string ExchangeTiming => string.Empty;

        [SettingsUISection(InvestmentTab, InvestmentTab)]
        [SettingsUIMultilineText]
        public string InvestmentTiming => string.Empty;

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
        public IpoApprovalMode IpoApproval { get; set; }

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

        [SettingsUISection(RulesTab, RulesTab)]
        public MarketPreset MarketPreset { get; set; }

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIMultilineText]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules), true)]
        public string PresetSummary => string.Empty;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules))]
        public ValuationHint CustomValuationHint { get; set; } = ValuationHint.Band;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules))]
        [SettingsUISlider(min = 50, max = 250, step = 25)]
        public int CustomTaxSensitivity { get; set; } = 100;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules))]
        [SettingsUISlider(min = 50, max = 250, step = 25)]
        public int CustomVolatility { get; set; } = 100;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules))]
        [SettingsUISlider(min = 0, max = 200, step = 25)]
        public int CustomDividendMultiplier { get; set; } = 100;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules))]
        [SettingsUISlider(min = 5, max = 50, step = 5)]
        public int CustomCommissionBps { get; set; } = 15;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules))]
        [SettingsUISlider(min = 50, max = 90, step = 10)]
        public int CustomLiquidationRecovery { get; set; } = 80;

        [SettingsUISection(RulesTab, RulesTab)]
        [SettingsUIHideByCondition(typeof(StockMarketSettings), nameof(HideCustomRules))]
        public bool CustomMarketRegulation { get; set; }

        public bool HideCustomRules() => MarketPreset != MarketPreset.Custom;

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
            IpoApproval = IpoApprovalMode.Automatic;
            SelectionMode = SelectionMode.Balanced;
            EnableDividends = true;
            SandboxStartingPool = MarketBook.DefaultSandboxPool;
            DirectedInvestmentGlobalCap = CashRelief.DefaultLimit;
            DirectedInvestmentPerSeat = 1_000;
            DirectedInvestmentCooldownHours = 24;
            DirectedInvestmentMaxSlots = 4;
            MarketPreset = MarketPreset.Relaxed;
            CustomValuationHint = ValuationHint.Band;
            CustomTaxSensitivity = CustomVolatility = CustomDividendMultiplier = 100;
            CustomCommissionBps = 15;
            CustomLiquidationRecovery = 80;
            CustomMarketRegulation = false;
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
                    ? "在城市股市看板滚动播报企业经营动态、市场警报与市民热议。"
                    : "Rotate company updates, market alerts, and citizen buzz in the stock market panel.",
                [settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.SyncChirper))] = simplifiedChinese
                    ? "同步重点新闻与市民热议到微谈（需 Custom Chirps）" : "Send headlines & citizen buzz to Chirper (requires Custom Chirps)",
                [settings.GetOptionDescLocaleID(nameof(StockMarketSettings.SyncChirper))] = simplifiedChinese
                    ? "请额外下载 Custom Chirps（Paradox Mods 编号 121812），并在同一播放集中启用。启用后，重点消息与市民热议可在微谈中查看，股市看板上的滚动新闻由独立开关控制。"
                    : "Download Custom Chirps (Paradox Mods ID 121812) and enable it in the same playset. Priority headlines and citizen buzz then appear in Chirper. The board ticker has its own setting.",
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
            string timing = simplifiedChinese
                ? "市场设置在下一轮经营采样完成后生效。每 4,096 模拟帧采样一次，暂停时等待恢复。"
                : "Market settings apply after the next business sample. Samples are taken every 4,096 simulation frames and wait while paused.";
            entries[settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.RulesTiming))] = timing;
            entries[settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.ExchangeTiming))] = timing + (simplifiedChinese
                ? "\n上市门槛、选股模式和容量仅影响后续上市。分红仍按月结算。无限资金起始金仅用于首次初始化投资账户。"
                : "\nIPO criteria, selection and capacity apply to future listings. Dividends still settle monthly. Sandbox starting funds apply only when the account is first created.");
            entries[settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.InvestmentTiming))] = timing + (simplifiedChinese
                ? "\n已开始的冷却按拨付时的期限结束。"
                : "\nExisting cooldowns end according to the duration set when funding was paid.");
            Option(nameof(StockMarketSettings.ListingCapacity), "上市容量", "Listing capacity", "新股上市的目标上限，已有股票继续保留。", "Target for new listings. Existing stocks are retained.");
            Option(nameof(StockMarketSettings.IpoThreshold), "新股上市门槛", "IPO threshold", "新股必须有在岗人员。该门槛仅影响后续上市。", "A new listing must have active employees. Applies to future listings.");
            Option(nameof(StockMarketSettings.IpoApproval), "IPO 审批方式", "IPO approval",
                "下一轮经营采样后生效。自动由系统选股和定价，手动在股市看板的 IPO 页逐家批准并设定发行价。切换仅影响后续上市。",
                "Applies after the next business sample. Automatic selects and prices stocks. Manual lets you approve and price each IPO in the market panel. Only future listings are affected.");
            Option(nameof(StockMarketSettings.SelectionMode), "新股选取模式", "Listing selection", "按细分行业补足配额，或优先录取在岗人数最多的品牌。", "Fill industry quotas by subsector, or prioritize brands by workforce.");
            Option(nameof(StockMarketSettings.EnableDividends), "盈利股月度分红", "Monthly dividends from profitable stocks", "跨月后按首份有效经营快照和当时的持仓派息。可在投资账户查看结算结果。", "Pay dividends based on holdings and the first valid market snapshot after the month rolls over. See the result in the investment account.");
            Option(nameof(StockMarketSettings.DirectedInvestmentGlobalCap), "全局单笔上限", "Maximum single payment", "设为 0 时关闭。提高限额会增加单笔财政支出，营业点仍受岗位额度限制。", "Set to 0 to disable. Higher values allow larger payments; branch limits also apply.");
            Option(nameof(StockMarketSettings.DirectedInvestmentPerSeat), "单岗位拨款额度", "Funding per job", "按营业点岗位计算额度。调高会让小门店也能收到更多款项。", "Sets the branch cap per job. Higher values also increase small branches' caps.");
            Option(nameof(StockMarketSettings.DirectedInvestmentCooldownHours), "同品牌冷却（游戏小时）", "Brand cooldown (game hours)", "缩短冷却可更频繁拨款。本次设置用于后续拨款。", "Shorter cooldowns allow more frequent funding. Applies to future payments.");
            Option(nameof(StockMarketSettings.DirectedInvestmentMaxSlots), "全城最高冷却名额", "Maximum citywide slots", "实际名额随上市数增加。提高上限可同时扶持更多品牌。", "Available slots grow with listing count. Higher limits allow more brands to be funded concurrently.");
            entries[settings.GetOptionTabLocaleID(StockMarketSettings.RulesTab)] = simplifiedChinese ? "规则" : "Rules";
            entries[settings.GetOptionLabelLocaleID(nameof(StockMarketSettings.PresetSummary))] = simplifiedChinese
                ? "轻松：估值评级 · 波动 0.85× · 税率影响 1.0× · 稳健分红 · 佣金 0.15% · 清算残值 80% · 温和情绪（无监管问询与滑点）\n精英：隐藏估值 · 波动 1.8× · 税率影响 1.6× · 高息分红 · 佣金 0.50% · 清算残值 55% · 完整情绪周期与监管/滑点"
                : "Relaxed: valuation bands · 0.85× volatility · 1.0× tax impact · steady dividends · 0.15% fee · 80% recovery · mild sentiment (no audits/slippage)\nElite: hidden valuation · 1.8× volatility · 1.6× tax impact · high dividends · 0.50% fee · 55% recovery · full sentiment, audits & slippage";
            Option(nameof(StockMarketSettings.MarketPreset), "股市模式", "Market preset", "轻松提供估值评级、温和情绪且无监管罚款和滑点。精英启用完整情绪周期、高息分红、大单滑点与内幕监管问询。自定义可单独调节规则。", "Relaxed offers valuation bands, milder mood swings, and no audits or slippage. Elite enables full sentiment cycles, higher dividends, order slippage, and regulatory audits. Custom unlocks individual controls.");
            Option(nameof(StockMarketSettings.CustomValuationHint), "估值提示", "Valuation hints", "选择隐藏、显示评级或显示精确参考价。", "Hide hints, show valuation bands, or show exact fair values.");
            Option(nameof(StockMarketSettings.CustomTaxSensitivity), "税率影响（%）", "Tax impact (%)", "100 对应原版模组税率影响。调高会放大税率调整对估值的影响。", "100 preserves the original mod tax impact. Higher values make fair values respond more strongly to taxes.");
            Option(nameof(StockMarketSettings.CustomVolatility), "行情波动（%）", "Market volatility (%)", "100 对应基础波动。调高会扩大随机波动，降低回归速度。", "100 is baseline volatility. Higher values increase noise and slow mean reversion.");
            Option(nameof(StockMarketSettings.CustomDividendMultiplier), "分红倍率（%）", "Dividend multiplier (%)", "100 为基础分红，0 关闭分红。高分红与低佣金组合可能放宽短线套利限制。", "100 is the base payout; 0 turns off payouts. High dividends and low fees may permit short-term gains.");
            Option(nameof(StockMarketSettings.CustomCommissionBps), "单边佣金（基点）", "One-way commission (bps)", "15 个基点等于 0.15%。低佣金与高分红组合可能放宽短线套利限制。", "15 basis points equals 0.15%. Low fees combined with high dividends may permit short-term gains.");
            Option(nameof(StockMarketSettings.CustomLiquidationRecovery), "停牌清算残值（%）", "Halted stock recovery (%)", "手动清算时，以停牌前的价格乘残值率，再扣佣金。", "Voluntary liquidation uses the last price multiplied by this percentage, less fees.");
            Option(nameof(StockMarketSettings.CustomMarketRegulation), "监管问询与盘口滑点", "Regulatory audits & order slippage", "开启后启用全幅市场情绪、税率缓释传导、大额订单滑点，以及调税前后重仓触发监管问询。仅普通资金档生效。", "Enables full sentiment swings, gradual tax repricing, large-order slippage, and regulatory audits for heavy trades near tax changes. Finite-money saves only.");
            EnumLabel(MarketPreset.Relaxed, "轻松 · 稳健容错", "Relaxed · Steady & forgiving");
            EnumLabel(MarketPreset.Elite, "精英 · 交易更难但收益更高", "Elite · Harder trades, higher reward");
            EnumLabel(MarketPreset.Custom, "自定义 · 微调参数", "Custom · Tune parameters");
            EnumLabel(ValuationHint.None, "隐藏", "Hidden");
            EnumLabel(ValuationHint.Band, "估值评级", "Valuation bands");
            EnumLabel(ValuationHint.Exact, "精确参考价", "Exact fair value");
            EnumLabel(DefaultView.Market, "行情", "Market");
            EnumLabel(DefaultView.Index, "综指", "Index");
            EnumLabel(DefaultView.Portfolio, "持仓", "Portfolio");
            EnumLabel(ListingCapacity.Thirty, "30 · 精英 30", "30 · Elite 30");
            EnumLabel(ListingCapacity.Fifty, "50 · 标普 50", "50 · S&P 50");
            EnumLabel(ListingCapacity.Sixty, "60 · 全产业链 60", "60 · 60 across industries");
            EnumLabel(IpoThreshold.Relaxed, "宽松（≥1 人）", "Relaxed (1+ employee)");
            EnumLabel(IpoThreshold.Standard, "规范（≥10 人或 ≥2 店）", "Standard (10+ employees or 2+ locations)");
            EnumLabel(IpoThreshold.Strict, "严格（≥30 人或 ≥3 店）", "Strict (30+ employees or 3+ locations)");
            EnumLabel(IpoApprovalMode.Automatic, "自动上市 · 系统定价", "Automatic listing · System pricing");
            EnumLabel(IpoApprovalMode.Manual, "手动审批 · 自定发行价", "Manual approval · Custom issue price");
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
