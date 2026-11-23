# 城市股市 · CityStockMarket

**《都市：天际线 II》经济模组** · v1.0.0

把本地品牌的经营变化带进交易所。划区扩建、调整税率或改善用工条件后，可以查看企业经营数据和参考估值的变化，也可以用投资账户交易股票。

## 主要功能

- **行情与个股**：按主营行业和细分资源筛选，按现价或周期涨跌排序。查看 K 线、估值依据和业务构成，或定位到地图上的营业点。仓储入口提供资源供需和仓储点统计。
- **城市综指**：以经营体量和经营质量计算城市评分，展示近期走势、月度历史、板块景气和经营线索。
- **交易与持仓**：支持快捷仓位、持仓成本和浮动盈亏。买卖各收 0.15% 佣金。符合条件的盈利持仓可在跨月结算时获得分红，并在投资账户查看最近一次到账。
- **国库划转与定向投资**：普通资金新档的投资账户从 ₡0 起步，可从市财政划入资金。可划回的现金可转回国库。无限资金档使用设置中的初始投资池。定向投资可向符合条件的亏损营业点拨款，并查看到账回执和后续经营观察。
- **城市财经**：看板滚动播报业绩、行情和政策快讯。微谈同步是可选功能，同一播放集需启用 [Custom Chirps](https://mods.paradoxplaza.com/mods/121812/Windows)。
- **可调设置**：在游戏的「选项 → 城市股市」调整上市容量和准入规则、交易所与综指名称、涨跌配色、新闻和定向投资额度。

## 安装与使用

本仓库提供 v1.0.0 源码，Paradox Mods 玩家版正在进行最后的游戏内验收。开发和测试使用 Windows 版《都市：天际线 II》1.6.4f1。

1. 按下文构建模组，并在当前游戏播放集中启用 `CityStockMarket`。
2. 进入城市后，点击左上角的 K 线图标打开交易所。首次采样尚未取得有效经营数据时，相关股票会处于预热状态。
3. 普通资金新档可先在「资金划转」拨入预算。投资账户的余额、持仓和行情历史随城市存档保存。定向投资的回执、同期观察与冷却仅在当前会话保留，已拨付到账的企业现金由原版游戏保存。

## 存档安全与语言说明

- 城市股市本身不使用 Harmony 补丁，也不向原版实体挂载自定义组件。可在既有存档中启用，之后也可禁用或卸载。若要在禁用状态下另存，建议保留启用时保存的副本。
- 普通资金档卸载前，建议先卖出可交易持仓，再将可划回的现金转回市财政。禁用或卸载期间无法访问股市的独立账本。
- 当前游戏内交易所看板为简体中文。「选项 → 城市股市」支持简体中文和英文。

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
- The stock exchange dashboard is currently in Simplified Chinese. The game settings page supports English and Simplified Chinese.
