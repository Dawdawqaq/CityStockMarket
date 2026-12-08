# 城市股市 · CityStockMarket

**《都市：天际线 II》经济模组** · v1.3.0

把本地品牌的经营变化带进交易所。划区扩建、调整税率或改善用工条件后，可以查看企业经营数据和参考估值的变化，也可以用投资账户交易股票。

## 主要功能

- **行情与个股**：按主营行业和细分资源筛选，按现价或周期涨跌排序。查看 K 线、估值依据和业务构成，或定位到地图上的营业点。仓储入口提供资源供需和仓储点统计。
- **城市综指**：以经营体量和经营质量计算城市评分，展示近期走势、月度历史、板块景气和经营线索。
- **交易与持仓**：支持现货快捷仓位、券商 2 倍授信融资买入与借券做空，以及持仓成本和浮动盈亏。轻松模式保持 0.15% 单边佣金、估值评级与温和情绪；精英模式启用完整情绪周期、高息分红、0.50% 佣金、大单滑点与内幕监管问询；自定义模式可单独微调参数。符合条件的盈利持仓在跨月结算时获得分红。
- **国库划转、市政信用与企业增发**：普通资金新档的投资账户从 ₡0 起步，可从市财政划入资金，可划回的现金可转回国库；无限资金档使用设置中的初始投资池。资金划转页同步展示游戏原生银行贷款、授信额度与市政信用评级（AAA–BBB），城市高负债将拉低市场情绪并推高券商融资/借券费率（0.50%–1.50%）。支持向亏损营业点定向投资，以及通过企业增发向品牌各营业点联合注资。
- **动态事件与城市财经**：监测全城市场情绪（支持动用市财政平准托市）、市政与公用事业经营冲击、错峰财报、空头逼空、债市联动与市民热议。滚动动态支持展开历史抽屉，微谈同步需在同一播放集启用 [Custom Chirps](https://mods.paradoxplaza.com/mods/121812/Windows)。
- **可调设置**：在游戏的「选项 → 城市股市」调整上市容量和准入规则、交易所与综指名称、涨跌配色、新闻和定向投资额度。

## v1.3.0 更新日志

- 新增券商 2 倍授信融资买入、借券做空与企业增发认购（普通资金档可用）。
- 接入原版城市银行贷款与信用评级（AAA–BBB）：资金划转页只读展示负债与日息，城市高负债将压制市场情绪并推高券商融资/借券费率，化债减负可提振预期。
- 新增全城市场情绪周期、市财政平准托市、多维公用与用工经营冲击、错峰财报、空头拥挤与逼空、双腔调财经频道、动态新闻抽屉与市民热议。
- 精英模式升级启用完整情绪周期、高息分红、大单滑点、税率缓释传导与内幕监管问询；轻松与自定义模式保持兼容。
- 新增独立金融账本存档块，支持现有 v1.0–v1.2.1 存档无缝升级（升级前建议保留备份）。

## v1.2.1 更新日志

- 优化了界面
- 适配 1.7.0f1

## v1.2.0 更新日志

- 统一稳定版交易所的视觉样式。行情、全部细分、综指、持仓、资金划转和企业管理共用深色输入框、按钮、表格和状态标签。
- 修复 Gameface 中按钮中文显示为方框、区块内边距失效，以及细分表表头与数据错位的问题。
- 新增细分行业总览、搜索和关注。可查看领涨板块、经营风险和用工规模。
- 企业管理整合 IPO、定向投资和主动退市。空仓公司可退市，之后可手动恢复上市资格。

## v1.1.0 更新日志

- 交易所看板、新闻、回执和设置支持简体中文与英文，重排行情、综指、持仓、资金划转、IPO 审批五页。
- 新增轻松、精英和自定义交易规则，每轮经营采样统一应用市场设置。
- 新增停牌预警、空仓自动退市和持仓场外清算。选中地图上的上市企业可直接打开对应个股。
- IPO 支持自动上市或逐家审批。手动模式可定位营业点、设置上市别名，并在建议区间内选择发行价。
- 支持 v1.0 存档升级。如需回退 v1.0，请使用升级前备份。

## 安装与使用

开发和测试使用 Windows 版《都市：天际线 II》1.7.0f1。玩家版可通过 [Paradox Mods](https://mods.paradoxplaza.com/mods/168862/Windows) 订阅。

1. 在 Paradox Mods 订阅「City Stock Market (城市股市)」，并在当前播放集中启用。也可以按下文从源码构建。
2. 进入城市后，点击左上角的 K 线图标打开交易所。首次采样尚未取得有效经营数据时，相关股票会处于预热状态。
3. 普通资金新档可先在「资金划转」拨入预算。投资账户的余额、持仓和行情历史随城市存档保存。定向投资的回执、同期观察与冷却仅在当前会话保留，已拨付到账的企业现金由原版游戏保存。

## 存档安全与语言说明

- 城市股市本身不使用 Harmony 补丁，也不向原版实体挂载自定义组件。可在既有存档中启用，之后也可禁用或卸载。若要在禁用状态下另存，建议保留启用时保存的副本。
- 普通资金档卸载前，建议先卖出可交易持仓，再将可划回的现金转回市财政。禁用或卸载期间无法访问股市的独立账本。
- 游戏内看板和设置支持简体中文与英文。v1.1 可以读取 v1.0 的账本和历史。v1.0 对持仓成本的校验较窄，回退时请使用升级前备份。

## 从源码构建

在 Windows 上安装游戏、[官方代码模组工具链](https://www.paradoxinteractive.com/games/cities-skylines-ii/modding/dev-diary-3-code-modding)、.NET SDK 与 Node.js。游戏内的「设置 → 模组」应能识别工具链。项目从用户环境变量 `CSII_TOOLPATH` 读取官方 `Mod.props` 和 `Mod.targets`，编译时使用本机游戏程序集。

在仓库根目录运行以下命令。

```powershell
npm ci --prefix UI
dotnet build .\CityStockMarket.csproj -c Release
```

第一条命令按锁文件安装 UI 依赖。第二条编译 C# 和 UI，并通过官方工具链将成品复制到本地模组目录。若只想生成测试包，可将输出重定向到仓库内的暂存目录。

```powershell
dotnet build .\CityStockMarket.csproj -c Release "-p:LocalModsPath=$($PWD.Path)\artifacts"
```

此时测试包位于 `artifacts/CityStockMarket/`。若提示找不到 `Mod.props`，请先在游戏中完成工具链安装并重新打开终端。若提示找不到 webpack，请先运行前端依赖安装命令。

## 反馈与许可

提交问题时，请附上游戏和模组版本、复现步骤以及相关日志片段。项目源码按 [MIT 许可](LICENSE) 发布。

## English summary

- CityStockMarket adds a stock exchange to Cities: Skylines II, driven by the performance of local businesses.
- Trade shares, follow the city index, and use municipal funds to support eligible businesses.
- You can add the mod to an existing city. Before uninstalling, sell any tradable holdings and return eligible cash to the treasury in finite-money saves.
- The in-game exchange and settings support English and Simplified Chinese.

### v1.3.0 changelog

- Added 2× broker-credit margin trading, short selling, and multi-branch company share issues (finite-money saves).
- Integrated vanilla city bank loans & credit tiers (AAA–BBB): the Transfers page displays active debt and daily interest, while high municipal debt drags market sentiment and raises broker margin/short fees (0.50%–1.50%); paying down debt boosts sentiment.
- Added citywide market sentiment cycles, treasury stabilization, multi-factor utility/workforce disruptions, staggered earnings, short squeezes, dual-voice financial wire, an expandable feed drawer, and citizen chatter.
- Upgraded Elite mode with full sentiment swings, higher dividends, order slippage, gradual tax repricing, and regulatory audits while keeping Relaxed and Custom modes compatible.
- Stored the extended financial ledger in a dedicated save block for seamless upgrades from v1.0–v1.2.1 saves (keep a backup before upgrading).

### v1.2.1 changelog

- Refined the UI
- Updated for game version 1.7.0f1

### v1.2.0 changelog

- Unified the styling across Market, All Industries, Index, Portfolio, Transfers and Company Management.
- Fixed missing Chinese glyphs on controls, missing spacing and misaligned industry columns in Gameface.
- Added the industry overview, search and watchlist, with quick access to movers, risks and largest employers.
- Company Management brings together IPO approvals, business funding and voluntary delisting. Unheld stocks can be delisted and made eligible for listing again.

### v1.1.0 changelog

- Simplified Chinese and English across the exchange, news, receipts and settings, with a new five-tab layout.
- Relaxed, Elite and Custom rules take effect on the next business sample.
- Delisting warnings, automatic delisting for unheld stocks, voluntary liquidation, and direct navigation from a listed business to its stock.
- Automatic or manual IPOs. Manual approval supports map location, a listing alias and an issue price within the suggested range.
- Existing v1.0 saves can be upgraded. To roll back to v1.0, use a pre-upgrade backup.
