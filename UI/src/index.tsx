import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { bindValue, trigger, useValue } from "cs2/api";
import { bindJsonValue, useJsonValue } from "./jsonBinding";
import { InputActionConsumer } from "cs2/input";
import { LocalizedNumber, Unit, useLocalization } from "cs2/l10n";
import type { ModRegistrar } from "cs2/modding";
import { FloatingButton, Tooltip } from "cs2/ui";
import { BusinessChart } from "./BusinessChart";
import { MarketIndexPanel, MonthlyStockChart, TimeRangeSwitch, labelMonth, type MarketSummary } from "./GrowthChart";
import { ReliefPanel } from "./ReliefPanel";
import { NewsTicker } from "./NewsTicker";
import candlesIcon from "./CityStockMarketCandles.png";
import "./market.css";

type PriceBar = [open: number, high: number, low: number, close: number];

const enum ListingStatus {
    AwaitingSnapshot, WarmingUp, ProfitUnavailable, Trading, Halted
}

interface ValuationEstimate {
    locationChange?: number;
    workerChange?: number;
    utilization?: number;
    margin: number;
    taxRate: number;
    neutralTaxRate: number;
    taxAdjustment: number;
}

interface Listing {
    id: string;
    name: string;
    gameName: string;
    alias: string;
    ticker: number;
    sector: number;
    product: string;
    price: number;
    open: number;
    fairPrice: number;
    valuation?: ValuationEstimate;
    monthlyDividendRate?: number;
    locations: number;
    workers: number;
    capacity: number;
    profit: number;
    reports: number;
    active: boolean;
    status: ListingStatus;
    shares: number;
    cost: number;
}

interface Industry {
    sector: number;
    product: string;
    localBrands: number;
    listedBrands: number;
    locations: number;
    workers: number;
}

interface Production {
    product: string;
    weighted: boolean;
    production: number;
    capacity: number;
    consumption: number;
}

interface BusinessEntry {
    id: string;
    sectors: [workers: number, locations: number][];
}

interface BusinessMix {
    shares: number[];
    byLocations: boolean;
}

interface Overview {
    sampled: boolean;
    localBrands: number;
    listingLimit: number;
    ipoThreshold: number;
    selectionMode: number;
    quotas: number[];
    marketSummary?: MarketSummary;
    fishingAvailable?: boolean | null;
    industries: Industry[];
    businesses: BusinessEntry[];
    production: Production[];
}

interface Snapshot {
    cash: number;
    cashLimit: number;
    commissionBasisPoints: number;
    orderLimit: number;
    positionLimit: number;
    aliasLimit: number;
    listings: Listing[];
    treasury?: TreasuryState;
    dividendsEnabled?: boolean;
    dividend?: DividendResult;
}

interface DividendResult { month: number; stocks: number; eligible: number; amount: number; cashLimited: boolean }

interface TreasuryState {
    ready: boolean;
    unlimited: boolean;
    cityCash: number;
    returnable: number;
    investmentRoom: number;
    max: number;
}

interface StockChart { id: string; bars: PriceBar[] }
interface BranchFocus { request: number; position: number; count: number; succeeded: boolean }

const allocations = [25, 50, 100] as const;
const basisPointScale = 10_000;
type Allocation = typeof allocations[number];

const marketSortColumns = [
    { field: "price", label: "现价", className: "csm-price" },
    { field: "change", label: "周期涨跌", className: "csm-change" }
] as const;
type MarketSortField = typeof marketSortColumns[number]["field"];
type MarketSortDirection = "ascending" | "descending";
type MarketSort = { field: MarketSortField; direction: MarketSortDirection };

const sectors = [
    { name: "制造", color: "#ffca62" },
    { name: "商业", color: "#67baff" },
    { name: "办公", color: "#bb9aff" },
    { name: "原料开采", color: "#ee9b65" },
    { name: "渔业", color: "#61d4cc" },
    { name: "仓储", color: "#a9bdcb", canList: false }
];
const marketGroup = "cityStockMarket";
const cityScreen = 0;
const activeScreen = bindValue("game", "activeScreen", cityScreen);
const cityNameBinding = bindValue("toolbarBottom", "cityName", "");
const snapshotBinding = bindJsonValue<Snapshot>(marketGroup, "snapshot", {
    cash: 0, cashLimit: 0, commissionBasisPoints: 0, orderLimit: 0, positionLimit: 0, aliasLimit: 24, listings: []
});
const overviewBinding = bindJsonValue<Overview>(marketGroup, "overview", { sampled: false, localBrands: 0, listingLimit: 50, ipoThreshold: 0, selectionMode: 0, quotas: [], industries: [], businesses: [], production: [] });
const presentationBinding = bindJsonValue(marketGroup, "presentation", { exchange: "", index: "", view: 0 });
const chartBinding = bindJsonValue<StockChart>(marketGroup, "chart", { id: "", bars: [] });
const branchFocusBinding = bindJsonValue<BranchFocus>(marketGroup, "branchFocus", { request: 0, position: 0, count: 0, succeeded: false });
let branchRequest = 0;
const redUpBinding = bindValue(marketGroup, "redUp", false);
const showNewsTickerBinding = bindValue(marketGroup, "showNewsTicker", true);
const orderStatus = bindValue(marketGroup, "orderStatus", "");
const treasuryStatus = bindValue(marketGroup, "treasuryStatus", "");
let orderSequence = 0;
let treasurySequence = 0;

const groupDigits = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");
const count = (value: number) => groupDigits(Math.round(value).toString());
const money = (cents: number) => {
    const [whole, fraction] = (Math.abs(cents) / 100).toFixed(2).split(".");
    return `${cents < 0 ? "−" : ""}₡${groupDigits(whole)}.${fraction}`;
};
const direction = (value: number) => value < 0 ? "csm-down" : value > 0 ? "csm-up" : "";
const percent = (value: number) => `${value > 0 ? "+" : ""}${value.toFixed(2)}%`;
const signedMoney = (cents: number) => `${cents > 0 ? "+" : ""}${money(cents)}`;

const largeUnits = [[1e12, "T"], [1e9, "B"], [1e6, "M"]] as const;

function compactCurrency(value: number) {
    const magnitude = Math.abs(value);
    const unit = largeUnits.find(([scale]) => magnitude >= scale);
    return unit ? `${value < 0 ? "−" : ""}₡${(magnitude / unit[0]).toFixed(2)}${unit[1]}` : undefined;
}

const displayMoney = (cents: number) => compactCurrency(cents / 100) ?? money(cents);
const displayGain = (cents: number) => `${cents > 0 ? "+" : ""}${displayMoney(cents)}`;
const wholeMoney = (value: number) => `${value < 0 ? "−" : ""}₡${count(Math.abs(value))}`;
const displayWholeMoney = (value: number) => compactCurrency(value) ?? wholeMoney(value);
const productLabel = (translate: ReturnType<typeof useLocalization>["translate"], product: string) =>
    product ? translate(`Resources.TITLE[${product}]`, product) : "未分类";

function getBusinessMix(entries: BusinessEntry[]) {
    const result = new Map<string, BusinessMix>();
    for (const { id, sectors: activities } of entries) {
        const workers = activities.reduce((total, item) => total + item[0], 0);
        const amount = workers || activities.reduce((total, item) => total + item[1], 0);
        if (amount > 0) {
            const index = workers > 0 ? 0 : 1;
            result.set(id, { shares: activities.map(item => item[index] / amount), byLocations: index === 1 });
        }
    }
    return result;
}

function positionReturn(profit: number, cost: number) {
    if (cost <= 0) return "—";
    return percent(Number((profit / cost * 100).toFixed(2)));
}

function barChange(listing: Listing) {
    return listing.open > 0 ? (listing.price / listing.open - 1) * 100 : 0;
}

function marketSortValue(listing: Listing, field: MarketSortField) {
    if (listing.open <= 0) return null;
    if (field === "price") return listing.price;
    return listing.active ? barChange(listing) : null;
}

function compareListings(left: Listing, right: Listing, sort: MarketSort) {
    const first = marketSortValue(left, sort.field);
    const second = marketSortValue(right, sort.field);
    if (first === null) return second === null ? 0 : 1;
    if (second === null) return -1;
    return sort.direction === "ascending" ? first - second : second - first;
}

function nextMarketSort(current: MarketSort | null, field: MarketSortField): MarketSort | null {
    if (current?.field !== field) return { field, direction: "descending" };
    if (current.direction === "descending") return { field, direction: "ascending" };
    return null;
}

function listingStatusLabel(status: ListingStatus) {
    switch (status) {
        case ListingStatus.AwaitingSnapshot: return "待采集";
        case ListingStatus.WarmingUp: return "预热中";
        case ListingStatus.ProfitUnavailable: return "缺样本";
        case ListingStatus.Halted: return "停牌";
        default: return "";
    }
}

function MarketEntry() {
    const screen = useValue(activeScreen);
    const [open, setOpen] = useState(false);
    const close = useCallback(() => setOpen(false), []);
    // 游戏按当前输入优先级分派返回或暂停动作，关闭看板后由原版接管。
    const closeActions = useMemo(() => ({ Back: close, "Pause Menu": close }), [close]);

    useEffect(() => {
        if (screen !== cityScreen)
            close();
    }, [screen, close]);

    if (screen !== cityScreen)
        return null;

    // 以游戏页面为定位基准，面板不受工具栏插槽尺寸影响。
    return (
        <>
            <Tooltip tooltip="股市">
                <FloatingButton src={candlesIcon} selected={open} aria-label="股市" aria-expanded={open}
                    onSelect={() => setOpen(current => !current)} />
            </Tooltip>
            {open && <InputActionConsumer actions={closeActions} ignoreFocusState>
                {createPortal(<div className="csm-stage"><MarketWindow close={close} /></div>, document.body)}
            </InputActionConsumer>}
        </>
    );
}

function MarketWindow({ close }: { close: () => void }) {
    const { translate } = useLocalization();
    const snapshot = useJsonValue(snapshotBinding);
    const chart = useJsonValue(chartBinding);
    const redUp = useValue(redUpBinding);
    const showNewsTicker = useValue(showNewsTickerBinding);
    const overview = useJsonValue(overviewBinding);
    const cityName = (useValue(cityNameBinding) ?? "").trim();
    const presentation = useJsonValue(presentationBinding);
    const marketTitle = cityName ? `${cityName} ${presentation.exchange || "证券交易所"}` : presentation.exchange || "城市股市";
    const indexTitle = `${cityName || "城市"} ${presentation.index || "综指"}`;
    const branchFocus = useJsonValue(branchFocusBinding);
    const { cash, listings } = snapshot;
    const { industries, sampled, localBrands, listingLimit, ipoThreshold, selectionMode, quotas } = overview;
    const businessMix = useMemo(() => getBusinessMix(overview.businesses), [overview.businesses]);
    const [manualView, setView] = useState<"market" | "portfolio" | "treasury" | "index" | null>(null);
    const view = manualView ?? (presentation.view === 1 ? "index" : presentation.view === 2 ? "portfolio" : "market");
    const [sector, setSector] = useState(-1);
    const [product, setProduct] = useState<string | null>(null);
    const [selection, setSelection] = useState("");
    const [sort, setSort] = useState<MarketSort | null>(null);
    const [pendingFocus, setPendingFocus] = useState<{ id: string; request: number } | null>(null);
    const [mapBrand, setMapBrand] = useState("");
    const [focusError, setFocusError] = useState("");
    const mapListing = listings.find(item => item.id === mapBrand);
    const portfolio = view === "portfolio";
    const treasury = view === "treasury";
    const indexView = view === "index";
    const warehouse = !portfolio && sectors[sector]?.canList === false;
    const sectorIndustries = portfolio || sector < 0 ? [] : industries.filter(item => item.sector === sector && item.product !== "*");
    const activeProduct = sectorIndustries.some(item => item.product === product) ? product : null;
    const selectedIndustry = industries.find(item => item.sector === sector && item.product === (activeProduct ?? "*"));
    const fishingStatus = sector === 4 && selectedIndustry?.localBrands === 0 && overview.fishingAvailable !== true
        ? overview.fishingAvailable === false ? "当前渔业内容未启用。" : "渔业内容状态暂未确认。" : "";
    const filtered = warehouse ? [] : portfolio ? listings.filter(item => item.shares > 0)
        : listings.filter(item => sector === -1 || (item.sector === sector && (activeProduct === null || item.product === activeProduct)));
    const thresholdHint = ipoThreshold === 1 ? "至少 1 人在岗" : ipoThreshold === 2 ? "有在岗人员，且至少 30 人在岗或 3 处营业点" : "有在岗人员，且至少 10 人在岗或 2 处营业点";
    const selectionHint = selectionMode === 1 ? "规模优先，按在岗排序，板块不限。" : `细分均衡先补主业细分空缺，再按在岗补齐。${quotas.map((quota, index) => `${sectors[index].name} ${quota}`).join(" · ")}。`;
    const listingHint = `新增上市目标上限 ${listingLimit} 只。非仓储品牌须${thresholdHint}。${selectionHint}已有股票保留。`;
    // 从筛选结果确定详情对象，防止行情排名变化时切换交易标的。
    const selected = filtered.find(item => item.id === selection) ?? filtered[0];
    const selectedId = treasury || indexView ? "" : selected?.id ?? "";
    useEffect(() => { trigger(marketGroup, "selectChart", selectedId); }, [selectedId]);
    useEffect(() => {
        if (!pendingFocus || branchFocus.request !== pendingFocus.request) return;
        if (branchFocus.succeeded) {
            setMapBrand(pendingFocus.id);
            setFocusError("");
        } else {
            setFocusError(pendingFocus.id);
        }
        setPendingFocus(null);
    }, [branchFocus, pendingFocus]);
    if (!portfolio && sort)
        filtered.sort((left, right) => compareListings(left, right, sort));

    function changeSector(next: number) {
        setSector(next);
        setProduct(null);
    }

    function openNewsListing(id: string) {
        if (!listings.some(listing => listing.id === id)) return;
        setView("market");
        changeSector(-1);
        setSelection(id);
    }

    function openIndustry(nextSector: number, nextProduct?: string) {
        if (!industries.some(item => item.sector === nextSector && item.product === "*")) return;
        setView("market");
        setSector(nextSector);
        setProduct(nextProduct && industries.some(item => item.sector === nextSector && item.product === nextProduct) ? nextProduct : null);
        setSelection("");
    }

    function locateBranch(id: string, cycle: boolean) {
        const request = ++branchRequest;
        setPendingFocus({ id, request });
        trigger(marketGroup, "focusBranch", id, request, cycle);
    }

    return (
        <>
        {mapListing && <section className="csm-window csm-map-preview" role="dialog" aria-label="营业点定位">
            <strong>{mapListing.name} <span className="csm-stock-code">{mapListing.ticker}</span></strong>
            <small>{focusError === mapBrand ? "暂无可定位的营业点" : `营业点 ${branchFocus.position} / ${branchFocus.count}`}</small>
            <div className="csm-map-actions">
                <button type="button" disabled={Boolean(pendingFocus)} onClick={() => locateBranch(mapBrand, true)}>下一处</button>
                <button type="button" onClick={() => { setPendingFocus(null); setMapBrand(""); }}>返回看板</button>
            </div>
        </section>}
        <section className={`csm-window${redUp ? " csm-red-up" : ""}`} role="dialog" aria-label={marketTitle} style={mapListing ? { display: "none" } : undefined}>
            <header className="csm-header">
                <h1 title={marketTitle}>{marketTitle}</h1>
                <div className="csm-balance"><span>可用资金</span><strong title={money(cash)}>{displayMoney(cash)}</strong></div>
                <button className="csm-close" type="button" onClick={close}>关闭</button>
            </header>
            <nav className="csm-tabs" aria-label="股市视图">
                <button type="button" aria-pressed={view === "market"} onClick={() => setView("market")}>行情</button>
                <button type="button" aria-pressed={indexView} onClick={() => setView("index")}>综指</button>
                <button type="button" aria-pressed={portfolio} onClick={() => setView("portfolio")}>持仓</button>
                <button type="button" aria-pressed={treasury} onClick={() => setView("treasury")}>资金划转</button>
            </nav>
            {showNewsTicker && <NewsTicker cityName={cityName} openListing={openNewsListing} />}
            {portfolio && <PortfolioSummary cash={cash} holdings={filtered} />}
            {indexView ? <MarketIndexPanel title={indexTitle} summary={overview.marketSummary} sectors={sectors}
                formatCash={wholeMoney} formatCompactCash={displayWholeMoney} openListing={openNewsListing}
                openIndustry={openIndustry} getProductName={key => productLabel(translate, key)} /> : treasury
                ? <TreasuryPanel cash={cash} state={snapshot.treasury} dividend={snapshot.dividend} dividendsEnabled={snapshot.dividendsEnabled !== false} /> : <div className="csm-body">
                <aside className={`csm-list${portfolio ? " csm-holdings" : ""}`} aria-label={portfolio ? "我的持仓" : warehouse ? "仓储筛选" : "上市公司"}>
                    {!portfolio && <div className="csm-legend" aria-label="行业图例和筛选">
                        <button type="button" aria-pressed={sector === -1} onClick={() => changeSector(-1)}>全部</button>
                        {sectors.map((item, index) => (industries.some(group => group.sector === index) || listings.some(stock => stock.sector === index)) &&
                            <button key={item.name} type="button" aria-pressed={sector === index} onClick={() => changeSector(index)}>
                                <i className="csm-dot" style={{ backgroundColor: item.color }} />{item.name}
                            </button>
                        )}
                    </div>}
                    {!portfolio && sector < 0 && <div className="csm-industry">
                        {sampled ? <IndustryCounts brands={localBrands} listed={listings.length} hint={listingHint} /> : <small>等待本市企业数据</small>}
                    </div>}
                    {sectorIndustries.length > 0 && selectedIndustry && <IndustryFilter key={sector} industries={sectorIndustries}
                        selected={selectedIndustry} value={activeProduct} hint={listingHint} warehouse={warehouse} onChange={setProduct} />}
                    {!warehouse && <div className="csm-row csm-labels">
                        <div className="csm-brand">公司</div>
                        {portfolio ? <>
                            <div className="csm-holding-metric">市值 / 成本均价</div>
                            <div className="csm-holding-metric">浮动盈亏</div>
                        </> : marketSortColumns.map(({ field, label, className }) => {
                            const order = sort?.field === field ? sort.direction : undefined;
                            const hint = order === "descending" ? "当前降序，点击切换升序"
                                : order === "ascending" ? "当前升序，点击恢复默认顺序" : "点击按此列降序";
                            return <button key={field} type="button" className={`${className} csm-sort`} data-direction={order}
                                aria-label={`${label}，${hint}`} title={hint} onClick={() => setSort(current => nextMarketSort(current, field))}>
                                {label}
                                <span className="csm-sort-arrows" aria-hidden="true"><i className="csm-sort-asc" /><i className="csm-sort-desc" /></span>
                            </button>;
                        })}
                    </div>}
                    <div className="csm-list-scroll">
                        {filtered.map(item => (
                            <button key={item.id} className="csm-row csm-stock" type="button" aria-pressed={selected?.id === item.id} onClick={() => setSelection(item.id)}
                                title={`${item.name} · ${sectors[item.sector].name}${item.active ? "" : ` · ${listingStatusLabel(item.status)}`}`}>
                                <div className="csm-brand"><i className="csm-dot" style={{ backgroundColor: sectors[item.sector].color }} />
                                    <div className="csm-brand-name">
                                        <div className="csm-brand-heading">
                                            <div className="csm-brand-title">{item.name}</div>
                                            {item.ticker > 0 && <span className="csm-stock-code">{item.ticker}</span>}
                                            {(businessMix.get(item.id)?.shares[item.sector] ?? 1) < .5 && <span className="csm-mixed-brand">综合</span>}
                                        </div>
                                        {portfolio && <small>{`${count(item.shares)}\u00a0股`}</small>}
                                    </div>
                                </div>
                                {portfolio ? <PositionMetrics listing={item} /> : <>
                                    <div className="csm-price">{item.open > 0 ? money(item.price) : "—"}</div>
                                    <div className={`csm-change ${item.active ? direction(barChange(item)) : ""}`}>
                                        {item.active ? percent(barChange(item)) : listingStatusLabel(item.status)}
                                    </div>
                                </>}
                            </button>
                        ))}
                        {!warehouse && filtered.length === 0 && <p className="csm-empty">{portfolio ? "你的账户还没有持仓。" : fishingStatus ||
                            (sectorIndustries.length > 0 ? "当前分类暂无上市股票。" : "解除暂停，等待本市企业上市。")}</p>}
                    </div>
                </aside>
                <div className="csm-detail">
                    {warehouse && <WarehouseOverview industry={selectedIndustry} />}
                    {!portfolio && activeProduct && <ResourceOverview product={activeProduct} data={overview.production.find(item => item.product === activeProduct)} />}
                    {!warehouse && <>
                        {selected ? <CompanyDetail key={selected.id} listing={selected} business={businessMix.get(selected.id)}
                            aliasLimit={snapshot.aliasLimit} locate={() => locateBranch(selected.id, false)} locatePending={Boolean(pendingFocus)}
                            locateFailed={focusError === selected.id}
                            bars={chart.id === selected.id ? chart.bars : []} /> : <div className="csm-empty">
                            {portfolio ? "从行情页选择一家公司即可买入。" : "选中一只上市股票可查看走势图。"}
                        </div>}
                        <OrderTicket listing={selected} cash={cash} cashLimit={snapshot.cashLimit} commissionBasisPoints={snapshot.commissionBasisPoints}
                            orderLimit={snapshot.orderLimit} positionLimit={snapshot.positionLimit} />
                    </>}
                </div>
            </div>}
        </section>
        </>
    );
}

function TreasuryPanel({ cash, state, dividend, dividendsEnabled }: { cash: number; state?: TreasuryState; dividend?: DividendResult; dividendsEnabled: boolean }) {
    const receipt = useValue(treasuryStatus);
    const [amount, setAmount] = useState("");
    const [message, setMessage] = useState("");
    const [pending, setPending] = useState(0);
    const pendingRequest = useRef(0);

    useEffect(() => {
        if (pending === 0) return;
        const prefix = `${pending}|`;
        if (receipt.startsWith(prefix)) {
            pendingRequest.current = 0;
            setPending(0);
            return;
        }
        const timeout = window.setTimeout(() => {
            pendingRequest.current = 0;
            setPending(0);
            setMessage("未收到划转回执，请先核对两边的余额。");
        }, 6000);
        return () => window.clearTimeout(timeout);
    }, [pending, receipt]);

    if (!state?.ready) return <p className="csm-empty" role="status">正在读取市财政。</p>;
    if (state.unlimited) return <section className="csm-treasury" aria-label="无限金钱投资池">
        <h2>独立投资池</h2>
        <p>无限金钱档使用独立投资池。可在「选项 → 城市股市」设置新账户的初始资金。</p>
        <div className="csm-treasury-metric"><span>投资账户可用资金</span><strong>{money(cash)}</strong></div>
        <DividendReceipt dividend={dividend} enabled={dividendsEnabled} />
    </section>;

    const value = Number(amount);
    const valid = /^\d+$/.test(amount) && Number.isSafeInteger(value) && value > 0 && value <= state.max;
    const maxDeposit = Math.max(0, Math.min(state.max, state.cityCash, state.investmentRoom));
    const maxReturn = Math.max(0, Math.min(state.max, state.returnable, state.max - state.cityCash));
    const receiptSeparator = receipt.indexOf("|");
    const transferResult = receiptSeparator >= 0 ? receipt.slice(receiptSeparator + 1) : "";

    function transfer(deposit: boolean) {
        if (!valid || pendingRequest.current || value > (deposit ? maxDeposit : maxReturn)) return;
        const request = ++treasurySequence;
        pendingRequest.current = request;
        setPending(request);
        setMessage("");
        trigger(marketGroup, "transferTreasury", value, deposit, request);
    }

    return <section className="csm-treasury" aria-label="市财政与投资账户">
        <h2>市财政与投资账户</h2>
        <div className="csm-treasury-balances">
            <div className="csm-treasury-metric"><span>市财政</span><strong>{wholeMoney(state.cityCash)}</strong></div>
            <div className="csm-treasury-metric"><span>投资账户可用资金</span><strong>{money(cash)}</strong></div>
            <div className="csm-treasury-metric"><span>可划回市财政</span><strong>{wholeMoney(state.returnable)}</strong></div>
        </div>
        <label className="csm-treasury-field">划转金额（整数）
            <input type="text" inputMode="numeric" maxLength={String(state.max).length} value={amount} disabled={pending !== 0}
                onChange={event => { setAmount(event.target.value); setMessage(""); }} />
        </label>
        <div className="csm-treasury-actions">
            <div>
                <button type="button" onClick={() => transfer(true)} disabled={!valid || pending !== 0 || value > maxDeposit}>从国库划入</button>
                <small>{`最多\u00a0${wholeMoney(maxDeposit)}`}</small>
            </div>
            <div>
                <button type="button" onClick={() => transfer(false)} disabled={!valid || pending !== 0 || value > maxReturn}>划回国库</button>
                <small>{`最多\u00a0${wholeMoney(maxReturn)}`}</small>
            </div>
        </div>
        <p className="csm-treasury-note">可划回金额来自可用现金。持仓要卖出结算后才能划回，旧版赠送本金保留在投资账户。</p>
        <div className="csm-status" role="status">{pending ? "正在划转…" : message || (amount && !valid ? "请输入有效的整数金额。" : "")}</div>
        {transferResult && <section className="csm-account-receipt" aria-label="最近一次资金划转">
            <h3>最近一次资金划转</h3><div role="status">{transferResult}</div>
        </section>}
        <DividendReceipt dividend={dividend} enabled={dividendsEnabled} />
    </section>;
}

function DividendReceipt({ dividend, enabled }: { dividend?: DividendResult; enabled: boolean }) {
    const status = !dividend ? (enabled ? "本会话尚未结算" : "月度分红已关闭")
        : dividend.amount > 0 ? (dividend.cashLimited ? "已入账 · 部分派息受账户上限限制" : "已入账")
        : dividend.cashLimited ? "账户已达上限" : dividend.eligible > 0 ? "派息低于入账精度" : "无符合条件的持仓";
    return <section className="csm-account-receipt" aria-label="最近一次分红结算">
        <h3>最近一次分红结算</h3>
        <div role="status">
            {dividend && <small>{`${labelMonth(dividend.month)} · 派息\u00a0${count(dividend.stocks)}\u00a0只`}</small>}
            <span>{status}</span>
            {dividend && <strong>{`实际到账\u00a0${money(dividend.amount)}`}</strong>}
        </div>
    </section>;
}

function PortfolioSummary({ cash, holdings }: { cash: number; holdings: Listing[] }) {
    let marketValue = 0;
    let cost = 0;
    for (const listing of holdings) {
        marketValue += listing.price * listing.shares;
        cost += listing.cost;
    }
    const profit = marketValue - cost;

    return (
        <section className="csm-portfolio-summary" aria-label="投资账户概况">
            <div><small>总资产</small><strong className="csm-net-worth" title={money(cash + marketValue)}>{displayMoney(cash + marketValue)}</strong></div>
            <div><small>持仓市值</small><strong title={money(marketValue)}>{displayMoney(marketValue)}</strong></div>
            <div><small>浮动盈亏</small><strong className={direction(profit)} title={signedMoney(profit)}>{displayGain(profit)}</strong></div>
        </section>
    );
}

function IndustryCounts({ brands, listed, hint, local = false }: { brands: number; listed: number; hint: string; local?: boolean }) {
    return (
        <div className="csm-industry-counts">
            <small>{`${local ? "经营品牌" : "品牌"} ${count(brands)} · 上市 ${count(listed)}`}</small>
            <Tooltip tooltip={hint}>
                <span className="csm-listing-help" role="img" aria-label={hint} tabIndex={0}>?</span>
            </Tooltip>
        </div>
    );
}

function IndustryFilter({ industries, selected, value, hint, warehouse, onChange }: { industries: Industry[]; selected: Industry; value: string | null;
    hint: string; warehouse: boolean; onChange: (value: string | null) => void }) {
    const { translate } = useLocalization();
    const [expanded, setExpanded] = useState(false);
    const options = expanded ? industries.map(item => ({ ...item, label: productLabel(translate, item.product) }))
        .sort((first, second) => first.label.localeCompare(second.label)) : [];

    function select(product: string | null) {
        onChange(product);
        setExpanded(false);
    }

    return (
        <div className="csm-industry" role="group" aria-label="细分行业">
            <div className="csm-industry-toolbar">
                <button type="button" className="csm-industry-toggle" aria-label="选择细分行业" aria-expanded={expanded} onClick={() => setExpanded(open => !open)}>
                    <span>{value === null ? "全部细分" : productLabel(translate, selected.product)}</span><i aria-hidden="true" />
                </button>
                {!warehouse && <IndustryCounts brands={selected.localBrands} listed={selected.listedBrands}
                    hint={`${hint} 经营品牌包含本板块内的兼营品牌。`} local />}
            </div>
            {!warehouse && <small>{`营业点 ${count(selected.locations)} · 在岗 ${count(selected.workers)}`}</small>}
            {expanded && <div className="csm-industry-options">
                <button type="button" aria-pressed={value === null} onClick={() => select(null)}>全部细分</button>
                {options.map(item => <button key={item.product} type="button" aria-pressed={item.product === value} onClick={() => select(item.product)}>
                    <span>{item.label}</span><small>{warehouse ? `仓储点 ${count(item.locations)}` : `上市 ${count(item.listedBrands)} / 经营品牌 ${count(item.localBrands)}`}</small>
                </button>)}
            </div>}
        </div>
    );
}

function WarehouseOverview({ industry }: { industry?: Industry }) {
    return <section className="csm-resource-overview csm-warehouse-overview" aria-label="仓储经营概览">
        <h2>仓储不上市</h2>
        <p>在左侧选择细分资源，查看全市供需及本地仓储点分布。</p>
        {industry && <div className="csm-fundamentals" aria-label="本地仓储统计">
            <div><small>本地仓储点</small><strong>{count(industry.locations)}</strong></div>
            <div><small>经营品牌</small><strong>{count(industry.localBrands)}</strong></div>
            <div><small>在岗</small><strong>{count(industry.workers)}</strong></div>
        </div>}
    </section>;
}

function ResourceOverview({ product, data }: { product: string; data?: Production }) {
    const { translate } = useLocalization();
    const name = productLabel(translate, product);
    if (!data) return <div className="csm-resource-overview"><small>{`${name} · 原版生产数据暂不可用`}</small></div>;

    const balance = data.production - data.consumption;
    const fields = [
        { label: "产量", value: data.production }, { label: "产能", value: data.capacity },
        { label: "消耗", value: data.consumption }, { label: balance < 0 ? "短缺" : "盈余", value: Math.abs(balance) }
    ];
    const unit = data.weighted ? Unit.Weight : Unit.IntegerRounded;
    return <div className="csm-resource-overview">
        <small>{`${name} · 全市生产数据`}</small>
        <div className="csm-fundamentals">
            {fields.map(field => <div key={field.label}><small>{field.label}</small><strong><LocalizedNumber value={field.value} unit={unit} /></strong></div>)}
        </div>
    </div>;
}

function PositionMetrics({ listing }: { listing: Listing }) {
    const marketValue = listing.price * listing.shares;
    const profit = marketValue - listing.cost;
    const averageCost = money(Math.round(listing.cost / listing.shares));

    return (
        <>
            <div className="csm-holding-metric" title={`市值 ${money(marketValue)} · 成本均价 ${averageCost}`}>
                <span>{displayMoney(marketValue)}</span><small>{averageCost}</small>
            </div>
            <div className={`csm-holding-metric ${direction(profit)}`} title={signedMoney(profit)}>
                <span>{displayGain(profit)}</span><small>{positionReturn(profit, listing.cost)}</small>
            </div>
        </>
    );
}

function BusinessBreakdown({ main, business, expanded, toggle }: {
    main: number; business: BusinessMix; expanded: boolean; toggle: () => void;
}) {
    const other = business.shares.map((share, index) => ({ share, index }))
        .filter(item => item.index !== main && item.share > 0)
        .sort((first, second) => second.share - first.share);
    const rate = (value: number) => `${Math.round(value * 100)}%`;
    const lines = other.map(item => `${sectors[item.index].name} ${rate(item.share)}`);
    return <div className="csm-business-mix" aria-label="业务构成">
        <span>{`主营 ${rate(business.shares[main])}${lines.length ? ` · 兼营 ${lines.join(" · ")}` : ""}${business.byLocations ? "（按营业点）" : ""}`}</span>
        <button type="button" className="csm-business-toggle" aria-expanded={expanded} onClick={toggle}>细分构成<i aria-hidden="true" /></button>
    </div>;
}

function CompanyDetail({ listing, bars, business, aliasLimit, locate, locatePending, locateFailed }: {
    listing: Listing; bars: PriceBar[]; business?: BusinessMix; aliasLimit: number; locate: () => void; locatePending: boolean; locateFailed: boolean;
}) {
    const { translate } = useLocalization();
    const [businessOpen, setBusinessOpen] = useState(false);
    const [monthly, setMonthly] = useState(false);
    const [editingAlias, setEditingAlias] = useState(false);
    const [aliasDraft, setAliasDraft] = useState("");
    const tradingStatus = listingStatusLabel(listing.status);
    const movement = barChange(listing);
    const sector = sectors[listing.sector];
    const classification = listing.product ? `${sector.name} · ${productLabel(translate, listing.product)}` : sector.name;
    const profit = listing.reports ? wholeMoney(listing.profit) : "暂无数据";
    const emptyChart = listing.open > 0 ? "读取走势…" : listing.active ? "等待首个市场报价" : tradingStatus;
    const timeRange = <TimeRangeSwitch history={monthly} change={setMonthly} />;

    function saveAlias(alias: string) {
        trigger(marketGroup, "renameListing", listing.id, alias);
        setEditingAlias(false);
    }
    return (
        <>
            <div className="csm-company">
                <div className="csm-company-name">
                    <div className="csm-company-heading">
                        <h2>{listing.name}</h2>
                        {listing.ticker > 0 && <span className="csm-stock-code">{listing.ticker}</span>}
                        <div className="csm-company-actions">
                            <button type="button" aria-expanded={editingAlias} onClick={() => { setAliasDraft(listing.alias ?? ""); setEditingAlias(open => !open); }}>修改名称</button>
                            <button type="button" onClick={locate} disabled={locatePending}>地图定位</button>
                        </div>
                    </div>
                    {listing.alias && listing.gameName !== listing.name && <small className="csm-game-name">{listing.gameName}</small>}
                    <div className="csm-sector"><i className="csm-dot" style={{ backgroundColor: sector.color }} />{classification}</div>
                    {business && <BusinessBreakdown main={listing.sector} business={business} expanded={businessOpen}
                        toggle={() => setBusinessOpen(open => !open)} />}
                    {locateFailed && <small className="csm-location-status">暂无可定位的营业点</small>}
                    {editingAlias && <div className="csm-alias-form" role="group" aria-label="修改公司别名">
                        <input type="text" aria-label="公司别名" placeholder={listing.name} maxLength={aliasLimit}
                            value={aliasDraft} onChange={event => setAliasDraft(event.target.value)} />
                        <button type="button" onClick={() => saveAlias(aliasDraft.trim())}>保存</button>
                        <button type="button" onClick={() => saveAlias("")}>恢复游戏名称</button>
                    </div>}
                </div>
                <div className="csm-quote"><strong>{listing.open > 0 ? money(listing.price) : "—"}</strong>
                    <span className={listing.active ? direction(movement) : ""}>{listing.active ? `${percent(movement)} 周期涨跌` : tradingStatus}</span>
                </div>
            </div>
            {business && businessOpen && <BusinessChart listingId={listing.id} main={listing.sector} sectors={sectors} />}
            {monthly ? <MonthlyStockChart id={listing.id} format={money} controls={timeRange} />
                : <PriceChart history={bars} emptyText={emptyChart} controls={timeRange} />}
            <div className="csm-company-metrics">
                <div className="csm-fundamentals" aria-label="经营指标">
                    <div><small>本地营业点</small><strong>{count(listing.locations)}</strong></div>
                    <div><small>在岗 / 岗位</small><strong>{`${count(listing.workers)}\u00a0/\u00a0${count(listing.capacity)}`}</strong></div>
                    <div><small>原版利润样本</small><strong title={profit}>{listing.reports ? compactCurrency(listing.profit) ?? profit : profit}</strong></div>
                    <div><small>参考估值</small><strong>{listing.active ? money(listing.fairPrice) : "—"}</strong></div>
                </div>
                {listing.active && <ValuationFactors estimate={listing.valuation} dividendRate={listing.monthlyDividendRate} />}
                <ReliefPanel listingId={listing.id} format={wholeMoney} />
            </div>
        </>
    );
}

function ValuationFactors({ estimate, dividendRate }: { estimate?: ValuationEstimate; dividendRate?: number }) {
    if (!estimate) return <div className="csm-valuation">缺少有效利润样本 · 沿用上次估值</div>;

    const { locationChange, workerChange, utilization, margin, taxRate, neutralTaxRate, taxAdjustment } = estimate;
    const signedCount = (value: number) => value > 0 ? `+${count(value)}` : count(value);
    const taxEffect = Number((taxAdjustment * 100).toFixed(2));
    const rate = `${Number(taxRate.toFixed(2))}%`;
    const taxHint = `税率因子以 ${neutralTaxRate}% 为中性税率，表示税率在参考估值公式中的直接影响。利润样本单独计入，参考估值受价格上下限约束。`;
    const employment = utilization === undefined ? "在岗率 —" : `在岗率 ${Math.round(utilization * 100)}%`;
    const employmentChange = workerChange ? `（在岗 ${signedCount(workerChange)}）` : "";
    const marginBound = margin <= -1 ? "≤" : margin >= 1 ? "≥" : "";
    const taxLabel = taxAdjustment === 0 ? "中性" : `因子 ${percent(taxEffect)}`;

    return (
        <div className="csm-valuation" role="group" aria-label="估值依据">
            <span>估值依据</span>
            <span className="csm-valuation-factor">
                {locationChange === undefined ? "增长待对比" : locationChange === 0 ? "营业点持平" : `营业点 ${signedCount(locationChange)}`}
            </span>
            <span className="csm-valuation-factor">{`${employment}${employmentChange}`}</span>
            <span className="csm-valuation-factor">{`利润率 ${marginBound}${Number((margin * 100).toFixed(1))}%`}</span>
            <Tooltip tooltip={taxHint}>
                <span className="csm-valuation-factor">{`税率 ${rate}（${taxLabel}）`}</span>
            </Tooltip>
            {dividendRate !== undefined && <span className="csm-valuation-factor"
                title="跨月后按首份有效经营快照与当时的持仓派息。">{dividendRate > 0 ? `预计月息\u00a0${dividendRate.toFixed(2)}%` : "暂无分红资格"}</span>}
        </div>
    );
}

type OrderTicketProps = Pick<Snapshot, "cash" | "cashLimit" | "commissionBasisPoints" | "orderLimit" | "positionLimit"> & { listing?: Listing };

function commissionFor(notional: number, rate: number) {
    return Math.floor((notional * rate + basisPointScale / 2) / basisPointScale);
}

function affordableShares(budget: number, price: number, rate: number, orderLimit: number) {
    if (price <= 0) return 0;

    // 反解含佣金四舍五入的买入成本，多算一股用于识别单笔上限。
    const probe = price * (orderLimit + 1);
    const cents = Math.min(budget, probe + commissionFor(probe, rate));
    return Math.floor((cents * basisPointScale + basisPointScale / 2 - 1) / (price * (basisPointScale + rate)));
}

function OrderTicket({ listing, cash, cashLimit, commissionBasisPoints, orderLimit, positionLimit }: OrderTicketProps) {
    const [manualQuantity, setManualQuantity] = useState("1");
    const [allocation, setAllocation] = useState<Allocation | null>(null);
    const [buy, setBuy] = useState(true);
    const [pending, setPending] = useState<{ request: string; company: string } | null>(null);
    const pendingRef = useRef("");
    const [feedback, setFeedback] = useState("");
    const receipt = useValue(orderStatus);

    useEffect(() => {
        if (!pending) return;
        const prefix = `${pending.request}|`;
        if (receipt.startsWith(prefix)) {
            pendingRef.current = "";
            setPending(null);
            setFeedback(receipt.slice(prefix.length));
            return;
        }
        const timeout = window.setTimeout(() => {
            pendingRef.current = "";
            setPending(null);
            setFeedback(`${pending.company} 未收到回执，请核对持仓和余额后再下单。`);
        }, 6000);
        return () => window.clearTimeout(timeout);
    }, [pending, receipt]);

    const receiptText = pending ? `${pending.company} 订单已提交，等待回执。` : feedback;
    if (!listing) {
        return receiptText ? <div className="csm-ticket"><div className="csm-status" role="status">{receiptText}</div></div> : null;
    }

    const stock = listing;
    const remainingCapacity = positionLimit - stock.shares;
    const capacity = buy ? Math.min(orderLimit, remainingCapacity) : orderLimit;
    const requestedShares = allocation === null ? 0 : buy
        ? affordableShares(Math.floor(cash * (allocation / 100)), stock.price, commissionBasisPoints, orderLimit)
        : Math.floor(stock.shares * (allocation / 100));
    const quantity = allocation === null ? manualQuantity : String(Math.min(capacity, requestedShares));
    const shares = Number(quantity);
    const amount = shares * stock.price;
    const commission = commissionFor(amount, commissionBasisPoints);
    const settlement = buy ? amount + commission : amount - commission;
    const valid = /^\d+$/.test(quantity) && Number.isInteger(shares) && shares >= 1 && shares <= orderLimit;
    const quantityProblem = valid ? "" : allocation === null ? `请输入 1 至 ${count(orderLimit)} 股。` : "当前比例不足 1 股。";
    const problem = getOrderProblem(stock, buy, shares, quantityProblem, settlement, buy ? cash : cashLimit - cash, remainingCapacity);
    const profit = stock.price * stock.shares - stock.cost;
    const allocationNote = stock.active && shares > 0 && requestedShares > capacity
        ? capacity === orderLimit ? `单笔最多 ${count(orderLimit)} 股。` : `受持仓上限限制，本次最多买入 ${count(capacity)} 股。`
        : "";

    function changeSide(nextBuy: boolean) {
        if (nextBuy === buy) return;
        setBuy(nextBuy);
        setAllocation(null);
        setFeedback("");
    }

    function placeOrder() {
        if (problem || pendingRef.current) return;
        const request = `${buy ? "B" : "S"}:${Date.now() * 1000 + ++orderSequence % 1000}`;
        pendingRef.current = request;
        setPending({ request, company: stock.name });
        setFeedback("");
        trigger(marketGroup, "trade", stock.id, shares, stock.price, request);
    }

    return (
        <div className="csm-ticket">
            <div className="csm-position"><strong>交易</strong><span>持有 {count(stock.shares)} 股</span>
                {stock.shares > 0 && <><span>均价 {money(Math.round(stock.cost / stock.shares))}</span><span className={direction(profit)} title={signedMoney(profit)}>浮动盈亏 {displayGain(profit)}</span></>}
            </div>
            <div className="csm-order">
                <div className="csm-order-side">
                    <button type="button" aria-pressed={buy} disabled={Boolean(pending)} onClick={() => changeSide(true)}>买入</button>
                    <button type="button" aria-pressed={!buy} disabled={Boolean(pending)} onClick={() => changeSide(false)}>卖出</button>
                </div>
                <label>股数<input type="text" inputMode="numeric" maxLength={String(orderLimit).length} value={quantity}
                    disabled={Boolean(pending)} onChange={event => {
                        setManualQuantity(event.target.value);
                        setAllocation(null);
                        setFeedback("");
                    }} /></label>
                <div className="csm-order-total">
                    <div className="csm-order-total-line">
                        <small>{buy ? "预计支出" : "预计到账"}</small>
                        <strong>{valid && stock.active ? money(settlement) : "—"}</strong>
                    </div>
                    {valid && stock.active && <small className="csm-order-fee">{`${buy ? "含佣金" : "扣佣金"}\u00a0${money(commission)}`}</small>}
                </div>
                <button className="csm-submit" type="button" disabled={Boolean(problem || pending)} onClick={placeOrder}>{pending ? "等待回执" : `确认${buy ? "买入" : "卖出"}`}</button>
            </div>
            <div className="csm-allocations" role="group" aria-label={buy ? "按可用资金买入" : "按当前持仓卖出"}>
                {allocations.map(value => <button key={value} type="button" aria-pressed={allocation === value} disabled={Boolean(pending) || !stock.active}
                    onClick={() => { setAllocation(value); setFeedback(""); }}>{value === 100 ? "全仓" : `${value}%`}</button>)}
                {allocationNote && <small>{allocationNote}</small>}
            </div>
            <div className="csm-status" role="status">{receiptText || problem}</div>
            {feedback && problem && <div className="csm-status">{problem}</div>}
        </div>
    );
}

function getOrderProblem(listing: Listing, buy: boolean, shares: number, quantityProblem: string, settlement: number, available: number, remainingCapacity: number) {
    if (!listing.active) return listing.status === ListingStatus.Halted ? "这只股票当前暂停交易。" : "等到有效利润样本后开放交易。";
    if (buy && (remainingCapacity <= 0 || shares > remainingCapacity)) return "超过单只股票的持仓上限。";
    if (quantityProblem) return quantityProblem;
    if (!buy && shares > listing.shares) return "可卖出的股数不足。";
    if (settlement > available) return buy ? "含佣金后的可用资金不足。" : "卖出后会超过投资账户现金上限。";
    return "";
}

function PriceChart({ history, emptyText, controls }: { history: PriceBar[]; emptyText: string; controls: React.ReactNode }) {
    const [hover, setHover] = useState<number | null>(null);
    const current = history[hover ?? history.length - 1] ?? history[history.length - 1];
    if (!current) return <div className="csm-chart">
        <div className="csm-chart-head csm-history-head"><strong>价格走势</strong>{controls}</div>
        <div className="csm-chart-empty">{emptyText}</div>
    </div>;

    const high = Math.max(...history.map(bar => bar[1]));
    const low = Math.min(...history.map(bar => bar[2]));
    const padding = Math.max((high - low) * .12, 25);
    const top = high + padding;
    const bottom = low - padding;
    const height = 144;
    const width = 560;
    const scale = (price: number) => 7 + (top - price) * (height - 14) / (top - bottom);
    const slot = width / Math.max(history.length, 18);
    const bodyWidth = Math.max(3, Math.min(12, slot * .65));
    const right = width - slot / 2;
    const steps = [top, (top + bottom) / 2, bottom];
    const [open, peak, trough, close] = current;

    return (
        <figure className="csm-chart" onMouseLeave={() => setHover(null)} aria-label="模拟股价蜡烛图">
            <div className="csm-chart-head csm-history-head">
                <strong>价格走势</strong>
                <div className="csm-ohlc"><span>{`开\u00a0${money(open)}`}</span><span>{`高\u00a0${money(peak)}`}</span>
                    <span>{`低\u00a0${money(trough)}`}</span><span className={direction(close - open)}>{`收\u00a0${money(close)}`}</span></div>
                {controls}
            </div>
            <div className="csm-chart-body">
                <svg viewBox={`0 0 ${width} ${height}`} preserveAspectRatio="none" aria-hidden="true">
                    {steps.map(value => <line key={value} className="csm-grid-line" x1="0" x2={width} y1={scale(value)} y2={scale(value)} strokeWidth="1" />)}
                    {history.map(([openPrice, highest, lowest, closePrice], index) => {
                        const x = right - (history.length - 1 - index) * slot;
                        const y = scale(Math.max(openPrice, closePrice));
                        return <g key={index} className={`csm-candle ${direction(closePrice - openPrice)}`} onMouseEnter={() => setHover(index)}>
                            <line x1={x} x2={x} y1={scale(highest)} y2={scale(lowest)} strokeWidth="1.4" />
                            <rect className="csm-candle-body" x={x - bodyWidth / 2} y={y} width={bodyWidth} height={Math.max(1.5, scale(Math.min(openPrice, closePrice)) - y)} />
                            <rect x={x - slot / 2} y="0" width={slot} height={height} fill="transparent" />
                        </g>;
                    })}
                </svg>
                <div className="csm-axis">{steps.map(value => <span key={value}>{money(value)}</span>)}</div>
            </div>
            <figcaption><span>{`近 ${history.length} 个周期`}</span><span>最右侧为当前周期</span></figcaption>
        </figure>
    );
}

const register: ModRegistrar = registry => {
    registry.append("GameTopLeft", MarketEntry);
};

export const hasCSS = true;
export default register;
