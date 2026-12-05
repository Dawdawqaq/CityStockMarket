import { marketText, MarketLanguage, MarketText, useMarketText } from "./i18n";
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
import { CompanyManagement } from "./CompanyManagement";
import { SortHeader } from "./SortHeader";
import { IndustryDirectory, industryKey } from "./IndustryDirectory";
import { IpoPanel } from "./IpoPanel";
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
    neutralTaxRate?: number;
    taxAdjustment?: number;
}

const enum ValuationHint { None, Band, Exact }
const enum HaltReview { AwaitingSample, MissingBrand, LocalCompany, ConfirmingAbsence }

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
    fairPrice?: number;
    valuationBand?: number;
    income?: number;
    valuation?: ValuationEstimate;
    monthlyDividendRate?: number;
    locations: number;
    workers: number;
    capacity: number;
    profit: number;
    reports: number;
    active: boolean;
    status: ListingStatus;
    delistingWarning?: boolean;
    haltReview?: HaltReview;
    remainingClearanceSamples?: number;
    exemptFromSlots?: boolean;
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
    manualIpo?: boolean;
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
    valuationHint?: ValuationHint;
    liquidationRecoveryPercent?: number;
    hardListingLimit?: number;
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

const marketSortColumns = (t: MarketText) => [
    { field: "price", label: t("现价", "Price"), className: "csm-price" },
    { field: "change", label: t("周期涨跌", "Period change"), className: "csm-change" }
] as const;
type MarketSortField = ReturnType<typeof marketSortColumns>[number]["field"];
type MarketSortDirection = "ascending" | "descending";
type MarketSort = { field: MarketSortField; direction: MarketSortDirection };

const marketSectors = (t: MarketText) => [
    { name: t("制造", "Manufacturing"), color: "#ffca62" },
    { name: t("商业", "Commerce"), color: "#67baff" },
    { name: t("办公", "Office"), color: "#bb9aff" },
    { name: t("原料开采", "Extraction"), color: "#ee9b65" },
    { name: t("渔业", "Fishing"), color: "#61d4cc" },
    { name: t("仓储", "Warehousing"), color: "#a9bdcb", canList: false }
];
const marketGroup = "cityStockMarket";
const watchedIndustriesBinding = bindValue<string>(marketGroup, "watchedIndustries", "");
const cityScreen = 0;
const activeScreen = bindValue("game", "activeScreen", cityScreen);
const cityNameBinding = bindValue("toolbarBottom", "cityName", "");
const snapshotBinding = bindJsonValue<Snapshot>(marketGroup, "snapshot", {
    cash: 0, cashLimit: 0, commissionBasisPoints: 0, orderLimit: 0, positionLimit: 0, aliasLimit: 24, listings: []
});
const overviewBinding = bindJsonValue<Overview>(marketGroup, "overview", { sampled: false, localBrands: 0, listingLimit: 50, ipoThreshold: 0, selectionMode: 0, quotas: [], industries: [], businesses: [], production: [] });
const presentationBinding = bindJsonValue(marketGroup, "presentation", { exchange: "", index: "", view: 0, locale: "zh" });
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
const productLabel = (t: MarketText, translate: ReturnType<typeof useLocalization>["translate"], product: string) =>
    product ? translate(`Resources.TITLE[${product}]`, product) : t("未分类", "Uncategorized");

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

function listingStatusLabel(t: MarketText, listing: Listing) {
    if (listing.delistingWarning) return t("退市预警", "Delisting warning");
    switch (listing.status) {
        case ListingStatus.AwaitingSnapshot: return t("待采集", "Awaiting data");
        case ListingStatus.WarmingUp: return t("预热中", "Warming up");
        case ListingStatus.ProfitUnavailable: return t("缺样本", "Data unavailable");
        case ListingStatus.Halted: return t("停牌", "Halted");
        default: return "";
    }
}

const selectedCompanyStockBinding = bindValue(marketGroup, "selectedCompanyStock", "");
const openCompanyStockBinding = bindValue(marketGroup, "openCompanyStock", "");
const settingsPendingBinding = bindValue(marketGroup, "settingsPending", false);
const selectedEntityBinding = bindValue<unknown>("selectedInfo", "selectedEntity", null);
const selectedInfoPath = "game-ui/game/components/selected-info-panel";
let companyActionsSelector = "";

function CompanyStockButton({ label }: { label: string }) {
    const id = useValue(selectedCompanyStockBinding);
    const selection = useValue(selectedEntityBinding);
    const [actions, setActions] = useState<Element | null>(null);
    useEffect(() => {
        setActions(null);
        if (!id || !companyActionsSelector) return;
        let timer: number | undefined;
        let attempts = 0;
        const findActions = () => {
            const target = document.querySelector(companyActionsSelector);
            if (target) setActions(target);
            else if (++attempts < 20) timer = window.setTimeout(findActions, 50);
        };
        findActions();
        return () => { if (timer !== undefined) window.clearTimeout(timer); };
    }, [id, selection]);
    if (!id || !actions || !document.body.contains(actions)) return null;
    return createPortal(
        <Tooltip tooltip={label}>
            <button type="button" className="csm-company-stock-link" aria-label={label}
                onClick={() => trigger(marketGroup, "openSelectedCompanyStock", id)}>
                <img src={candlesIcon} alt="" />
            </button>
        </Tooltip>, actions);
}

function MarketEntry() {
    const t = marketText(useJsonValue(presentationBinding).locale);
    const screen = useValue(activeScreen);
    const [open, setOpen] = useState(false);
    const openCompanyStock = useValue(openCompanyStockBinding);
    const lastCompanyRequest = useRef(openCompanyStock);
    const [companyRequest, setCompanyRequest] = useState("");
    useEffect(() => {
        if (lastCompanyRequest.current === openCompanyStock) return;
        lastCompanyRequest.current = openCompanyStock;
        if (!openCompanyStock || screen !== cityScreen) return;
        setCompanyRequest(openCompanyStock);
        setOpen(true);
    }, [openCompanyStock, screen]);
    const close = useCallback(() => { setOpen(false); setCompanyRequest(""); }, []);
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
            <CompanyStockButton label={t("查看该品牌股票", "View this brand's stock")} />
            <Tooltip tooltip={t("股市", "Stock Market")}>
                <FloatingButton src={candlesIcon} selected={open} aria-label={t("股市", "Stock Market")} aria-expanded={open}
                    onSelect={() => setOpen(current => !current)} />
            </Tooltip>
            {open && <InputActionConsumer actions={closeActions} ignoreFocusState>
                {createPortal(<div className="csm-stage"><MarketLanguage.Provider value={t}><MarketWindow close={close} companyRequest={companyRequest} /></MarketLanguage.Provider></div>, document.body)}
            </InputActionConsumer>}
        </>
    );
}

function MarketWindow({ close, companyRequest }: { close: () => void; companyRequest: string }) {
    const t = useMarketText();
    const sectors = useMemo(() => marketSectors(t), [t]);
    const { translate } = useLocalization();
    const snapshot = useJsonValue(snapshotBinding);
    const chart = useJsonValue(chartBinding);
    const redUp = useValue(redUpBinding);
    const showNewsTicker = useValue(showNewsTickerBinding);
    const settingsPending = useValue(settingsPendingBinding);
    const overview = useJsonValue(overviewBinding);
    const cityName = (useValue(cityNameBinding) ?? "").trim();
    const presentation = useJsonValue(presentationBinding);
    const marketTitle = cityName ? `${cityName} ${presentation.exchange || t("证券交易所", "Stock Exchange")}` : presentation.exchange || t("城市股市", "City Stock Market");
    const indexTitle = `${cityName || t("城市", "City")} ${presentation.index || t("综指", "Index")}`;
    const branchFocus = useJsonValue(branchFocusBinding);
    const { cash, listings } = snapshot;
    const { industries, sampled, localBrands, listingLimit, ipoThreshold, selectionMode, quotas } = overview;
    const businessMix = useMemo(() => getBusinessMix(overview.businesses), [overview.businesses]);
    const [manualView, setView] = useState<"market" | "portfolio" | "treasury" | "index" | "ipo" | null>(null);
    const view = manualView ?? (presentation.view === 1 ? "index" : presentation.view === 2 ? "portfolio" : "market");
    const [indexSubView, setIndexSubView] = useState<"overview" | "industries">("overview");
    const [directoryWatchedOnly, setDirectoryWatchedOnly] = useState(false);
    const [directoryRequest, setDirectoryRequest] = useState(0);
    const watchedText = useValue(watchedIndustriesBinding);
    const watched = useMemo(() => new Set((watchedText ?? "").split(",").filter(Boolean)), [watchedText]);
    const watchedRows = useMemo(() => industries.filter(item => watched.has(industryKey(item.sector, item.product))), [industries, watched]);
    const [managedListingId, setManagedListingId] = useState("");
    const [managementRequest, setManagementRequest] = useState(0);
    const [sector, setSector] = useState(-1);
    const [product, setProduct] = useState<string | null>(null);
    const [selection, setSelection] = useState("");
    function openIndustryDirectory(watchedOnly = false) {
        setDirectoryWatchedOnly(watchedOnly);
        setDirectoryRequest(value => value + 1);
        setIndexSubView("industries");
        setView("index");
    }
    const appliedCompanyRequest = useRef("");
    useEffect(() => {
        if (!companyRequest || companyRequest === appliedCompanyRequest.current) return;
        const id = companyRequest.slice(companyRequest.indexOf("|") + 1);
        if (!listings.some(listing => listing.id === id)) return;
        appliedCompanyRequest.current = companyRequest;
        setView("market");
        setSector(-1);
        setProduct(null);
        setSelection(id);
    }, [companyRequest, listings]);
    const [sort, setSort] = useState<MarketSort | null>(null);
    const [pendingFocus, setPendingFocus] = useState<{ id: string; request: number; candidateName?: string } | null>(null);
    const [mapBrand, setMapBrand] = useState("");
    const [mapCandidateName, setMapCandidateName] = useState("");
    const [focusError, setFocusError] = useState("");
    const mapListing = listings.find(item => item.id === mapBrand);
    const mapTitle = mapListing?.name ?? mapCandidateName;
    const portfolio = view === "portfolio";
    const treasury = view === "treasury";
    const indexView = view === "index";
    const ipoView = view === "ipo";
    const warehouse = !portfolio && sectors[sector]?.canList === false;
    const sectorIndustries = portfolio || sector < 0 ? [] : industries.filter(item => item.sector === sector && item.product !== "*");
    const activeProduct = sectorIndustries.some(item => item.product === product) ? product : null;
    const selectedIndustry = industries.find(item => item.sector === sector && item.product === (activeProduct ?? "*"));
    const fishingStatus = sector === 4 && selectedIndustry?.localBrands === 0 && overview.fishingAvailable !== true
        ? overview.fishingAvailable === false ? t("当前渔业内容未启用。", "Fishing content is disabled.") : t("渔业内容状态暂未确认。", "Fishing content availability is unconfirmed.") : "";
    const filtered = warehouse ? [] : portfolio ? listings.filter(item => item.shares > 0)
        : listings.filter(item => sector === -1 || (item.sector === sector && (activeProduct === null || item.product === activeProduct)));
    const thresholdHint = ipoThreshold === 1 ? t("至少 1 人在岗", "at least one employee") : ipoThreshold === 2 ? t("有在岗人员，且至少 30 人在岗或 3 处营业点", "at least one employee and either 30 employees or three locations") : t("有在岗人员，且至少 10 人在岗或 2 处营业点", "at least one employee and either 10 employees or two locations");
    const selectionHint = selectionMode === 1 ? t("规模优先，按在岗排序，板块不限。", "Rank by employment across all sectors.") : t("细分均衡先补主业细分空缺，再按在岗补齐。{0}。", "Fill gaps by main product first, then rank by employment. {0}.", quotas.map((quota, index) => `${sectors[index].name} ${quota}`).join(" · "));
    const listingHint = t("新增上市目标上限 {0} 只。非仓储品牌须{1}。{2}已有股票保留。", "Target for new listings: {0}. Brands outside warehousing need {1}. {2} Existing listings are retained.", listingLimit, thresholdHint, selectionHint);
    // 从筛选结果确定详情对象，防止行情排名变化时切换交易标的。
    const selected = filtered.find(item => item.id === selection) ?? filtered[0];
    const selectedId = treasury || indexView || ipoView ? "" : selected?.id ?? "";
    useEffect(() => { trigger(marketGroup, "selectChart", selectedId); }, [selectedId]);
    useEffect(() => {
        if (!pendingFocus || branchFocus.request !== pendingFocus.request) return;
        if (branchFocus.succeeded) {
            setMapBrand(pendingFocus.id);
            setMapCandidateName(pendingFocus.candidateName ?? "");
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

    function locateBranch(id: string, cycle: boolean, candidateName?: string) {
        const request = ++branchRequest;
        setPendingFocus({ id, request, candidateName });
        trigger(marketGroup, "focusBranch", id, request, cycle);
    }

    const directoryEntry = <button className="csm-subsector-entry csm-button csm-ghost" type="button" onClick={() => openIndustryDirectory(false)}>
        {t("细分板块", "Industries")}<i aria-hidden="true" />
    </button>;

    return (
        <>
        {mapTitle && <section className="csm-window csm-map-preview" role="dialog" aria-label={t("营业点定位", "Locate a business")}>
            <strong>{mapTitle}{mapListing && <span className="csm-stock-code"> {mapListing.ticker}</span>}</strong>
            <small>{focusError === mapBrand ? t("暂无可定位的营业点", "No locations available") : t("营业点 {0} / {1}", "Location {0} / {1}", branchFocus.position, branchFocus.count)}</small>
            <div className="csm-map-actions">
                <button className="csm-button" type="button" disabled={Boolean(pendingFocus)} onClick={() => locateBranch(mapBrand, true, mapCandidateName)}>{t("下一处", "Next location")}</button>
                <button className="csm-button" type="button" onClick={() => { setPendingFocus(null); setMapBrand(""); setMapCandidateName(""); }}>{t("返回看板", "Back to market")}</button>
            </div>
        </section>}
        <section className={`csm-window${redUp ? " csm-red-up" : ""}`} data-view={view} role="dialog" aria-label={marketTitle} style={mapTitle ? { display: "none" } : undefined}>
            <header className="csm-header">
                <div className="csm-header-navigation">
                    <div className="csm-header-title">
                        <h1 title={marketTitle}>{marketTitle}</h1>
                    </div>
                    <nav className="csm-tabs" aria-label={t("股市视图", "Market views")}>
                        <button className="csm-button csm-segment" type="button" aria-pressed={view === "market"} onClick={() => setView("market")}>{t("行情", "Market")}</button>
                        <button className="csm-button csm-segment" type="button" aria-pressed={indexView} onClick={() => { setIndexSubView("overview"); setView("index"); }}>{t("综指", "Index")}</button>
                        <button className="csm-button csm-segment" type="button" aria-pressed={portfolio} onClick={() => setView("portfolio")}>{t("持仓", "Portfolio")}</button>
                        <button className="csm-button csm-segment" type="button" aria-pressed={treasury} onClick={() => setView("treasury")}>{t("资金划转", "Transfers")}</button>
                        <button className="csm-button csm-segment" type="button" aria-pressed={ipoView} onClick={() => { setManagedListingId(""); setManagementRequest(value => value + 1); setView("ipo"); }}>{t("企业管理", "Company management")}</button>
                    </nav>
                </div>
                <div className="csm-header-tools">
                    <div className="csm-balance"><span>{t("可用资金", "Available cash")}</span><strong title={money(cash)}>{displayMoney(cash)}</strong></div>
                    <button className="csm-close csm-button csm-ghost" type="button" onClick={close}>{t("关闭", "Close")}</button>
                </div>
            </header>
            <div className="csm-exchange-strip">
                {settingsPending ? <div className="csm-settings-pending" role="status">{t("市场规则将在下一轮经营采样后生效。暂停时请恢复模拟。", "Market settings apply after the next business sample. Resume simulation if paused.")}</div>
                    : showNewsTicker && <NewsTicker key={`${presentation.locale}:${snapshot.valuationHint}`} cityName={cityName} openListing={openNewsListing} />}
            </div>
            <main className="csm-exchange-body">
                {portfolio && <PortfolioSummary cash={cash} holdings={filtered} />}
                {ipoView ? <CompanyManagement key={managementRequest} initialListingId={managedListingId} listings={listings} sectors={sectors}
                    automatic={overview.manualIpo !== true} formatCash={wholeMoney} formatCount={count}
                    openHolding={id => { setSelection(id); setView("portfolio"); }} openMarket={openNewsListing}
                    ipo={<IpoPanel manual={overview.manualIpo === true} sectors={sectors} formatPrice={money} getProductName={key => productLabel(t, translate, key)}
                        aliasLimit={snapshot.aliasLimit} locate={(id, name) => locateBranch(id, false, name)} locatingId={pendingFocus?.id} focusError={focusError} />} /> : indexView ? <section className="csm-index-shell">
                        <nav className="csm-management-nav" aria-label={t("综指视图", "Index views")}>
                            <div className="csm-segmented">
                                <button className="csm-button csm-segment" type="button" aria-pressed={indexSubView === "overview"}
                                    onClick={() => setIndexSubView("overview")}>{t("大盘综指", "Market overview")}</button>
                                <button className="csm-button csm-segment" type="button" aria-pressed={indexSubView === "industries"}
                                    onClick={() => { setDirectoryWatchedOnly(false); setIndexSubView("industries"); }}>
                                    {t("细分板块", "Industries")}
                                </button>
                            </div>
                        </nav>
                        {indexSubView === "overview" ? (
                            <MarketIndexPanel title={indexTitle} summary={overview.marketSummary} sectors={sectors}
                                formatCash={wholeMoney} formatCompactCash={displayWholeMoney} openListing={openNewsListing}
                                openIndustry={openIndustry} openIndustries={() => openIndustryDirectory(false)}
                                getProductName={key => productLabel(t, translate, key)} />
                        ) : (
                            <IndustryDirectory key={directoryRequest} industries={industries} listings={listings} production={overview.production}
                                sectors={sectors} watched={watched} initiallyWatched={directoryWatchedOnly}
                                getProductName={key => productLabel(t, translate, key)} formatCount={count} formatChange={percent}
                                openIndustry={openIndustry} setWatched={(nextSector, nextProduct, favorite) =>
                                    trigger(marketGroup, "setIndustryWatch", nextSector, nextProduct, favorite)} />
                        )}
                    </section> : treasury
                    ? <TreasuryPanel cash={cash} state={snapshot.treasury} dividend={snapshot.dividend} dividendsEnabled={snapshot.dividendsEnabled !== false} />
                    : <div className="csm-body">
                    <aside className={`csm-list${portfolio ? " csm-holdings" : ""}`} aria-label={portfolio ? t("我的持仓", "My portfolio") : warehouse ? t("仓储筛选", "Warehouse filters") : t("上市公司", "Listed companies")}>
                        {!portfolio && <div className="csm-legend" aria-label={t("行业图例和筛选", "Sector filters and legend")}>
                            <button className="csm-button csm-segment" type="button" aria-pressed={sector === -1} onClick={() => changeSector(-1)}>{t("全部", "All")}</button>
                            {sectors.map((item, index) => (industries.some(group => group.sector === index) || listings.some(stock => stock.sector === index)) &&
                                <button className="csm-button csm-segment" key={item.name} type="button" aria-pressed={sector === index} onClick={() => changeSector(index)}>
                                    <i className="csm-dot" style={{ backgroundColor: item.color }} />{item.name}
                                </button>
                            )}
                        </div>}
                        {!portfolio && watchedRows.length > 0 && <div className="csm-subsector-shortcuts">
                            {watchedRows.slice(0, 3).map(item => {
                                const name = productLabel(t, translate, item.product);
                                const label = `${sectors[item.sector].name} · ${name}`;
                                return <button className="csm-button csm-segment" key={industryKey(item.sector, item.product)} type="button" title={label} aria-label={label}
                                    aria-pressed={sector === item.sector && activeProduct === item.product} onClick={() => openIndustry(item.sector, item.product)}>
                                    <i className="csm-dot" style={{ backgroundColor: sectors[item.sector].color }} />{name}
                                </button>;
                            })}
                            {watchedRows.length > 3 && <button className="csm-button csm-chip" type="button" aria-label={t("查看全部已关注细分", "View all watched industries")}
                                onClick={() => openIndustryDirectory(true)}>{`+${watchedRows.length - 3}`}</button>}
                        </div>}
                        {!portfolio && sector < 0 && <div className="csm-industry csm-industry-directory-row">
                            <div className="csm-industry-toolbar">
                                {sampled ? <IndustryCounts brands={localBrands} listed={listings.length} hint={listingHint} /> : <small>{t("等待本市企业数据", "Waiting for local business data")}</small>}
                            </div>
                            {directoryEntry}
                        </div>}
                        {sectorIndustries.length > 0 && selectedIndustry && <IndustryFilter key={sector} industries={sectorIndustries}
                            selected={selectedIndustry} value={activeProduct} hint={listingHint} warehouse={warehouse} onChange={setProduct} />}
                        {!warehouse && <div className="csm-row csm-labels csm-table-head">
                            <div className="csm-brand">{t("公司", "Company")}</div>
                            {portfolio ? <>
                                <div className="csm-holding-metric csm-number">{t("市值 / 成本均价", "Value / Avg. cost")}</div>
                                <div className="csm-holding-metric csm-number">{t("浮动盈亏", "Unrealized P/L")}</div>
                            </> : marketSortColumns(t).map(({ field, label, className }) =>
                                <SortHeader key={field} className={className} label={label} resets direction={sort?.field === field ? sort.direction : undefined}
                                    onClick={() => setSort(current => nextMarketSort(current, field))} />)}
                        </div>}
                        <div className="csm-list-scroll">
                            {filtered.map(item => (
                                <button key={item.id} className="csm-row csm-stock csm-table-row" type="button" aria-pressed={selected?.id === item.id} onClick={() => setSelection(item.id)}
                                    title={`${item.name} · ${sectors[item.sector].name}${item.active ? "" : ` · ${listingStatusLabel(t, item)}`}`}>
                                    <div className="csm-brand"><i className="csm-dot" style={{ backgroundColor: sectors[item.sector].color }} />
                                        <div className="csm-brand-name">
                                            <div className="csm-brand-heading">
                                                <div className="csm-brand-title">{item.name}</div>
                                                {item.ticker > 0 && <span className="csm-stock-code">{item.ticker}</span>}
                                                {(businessMix.get(item.id)?.shares[item.sector] ?? 1) < .5 && <span className="csm-mixed-brand csm-badge">{t("综合", "Diversified")}</span>}
                                            </div>
                                            {portfolio && <small>{t("{0} 股", "{0} shares", count(item.shares))}</small>}
                                        </div>
                                    </div>
                                    {portfolio ? <PositionMetrics listing={item} /> : <>
                                        <div className="csm-price csm-number">{item.open > 0 ? money(item.price) : "—"}</div>
                                        <div className={`csm-change ${item.active ? direction(barChange(item)) : ""} csm-number`}>
                                            {item.active ? percent(barChange(item)) : <span className="csm-badge" data-tone={item.status === ListingStatus.Halted ? "warning" : undefined}>{listingStatusLabel(t, item)}</span>}
                                        </div>
                                    </>}
                                </button>
                            ))}
                            {!warehouse && filtered.length === 0 && <p className="csm-empty">{portfolio ? t("你的账户还没有持仓。", "You do not hold any shares yet.") : fishingStatus ||
                                (sectorIndustries.length > 0 ? t("当前分类暂无上市股票。", "No listed stocks in this category.") : t("解除暂停，等待本市企业上市。", "Resume simulation to wait for local listings."))}</p>}
                        </div>
                    </aside>
                    <div className="csm-detail">
                        <div className="csm-detail-content">
                            {warehouse && <WarehouseOverview industry={selectedIndustry} />}
                            {!portfolio && activeProduct && <ResourceOverview product={activeProduct} data={overview.production.find(item => item.product === activeProduct)} />}
                            {!warehouse && (selected ? <CompanyDetail key={selected.id} listing={selected} business={businessMix.get(selected.id)}
                                    aliasLimit={snapshot.aliasLimit} hint={snapshot.valuationHint ?? ValuationHint.Band} locate={() => locateBranch(selected.id, false)} locatePending={Boolean(pendingFocus)}
                                    locateFailed={focusError === selected.id}
                                    manage={() => { setManagedListingId(selected.id); setManagementRequest(value => value + 1); setView("ipo"); }}
                                    bars={chart.id === selected.id ? chart.bars : []} /> : <div className="csm-empty">
                                    {portfolio ? t("从行情页选择一家公司即可买入。", "Choose a company on the Market tab to buy shares.") : t("选中一只上市股票可查看走势图。", "Choose a listed stock to view its chart.")}
                                </div>)}
                        </div>
                        {!warehouse && <OrderTicket listing={selected} cash={cash} cashLimit={snapshot.cashLimit} commissionBasisPoints={snapshot.commissionBasisPoints}
                                orderLimit={snapshot.orderLimit} positionLimit={snapshot.positionLimit} liquidationRecoveryPercent={snapshot.liquidationRecoveryPercent}
                                atListingLimit={listings.length >= (snapshot.hardListingLimit ?? 60)} />}
                    </div>
                </div>}
            </main>
        </section>
        </>
    );
}

const transferPresets = [100_000, 500_000, 1_000_000];

function TreasuryPanel({ cash, state, dividend, dividendsEnabled }: { cash: number; state?: TreasuryState; dividend?: DividendResult; dividendsEnabled: boolean }) {
    const t = useMarketText();
    const receipt = useValue(treasuryStatus);
    const [amount, setAmount] = useState("");
    const [message, setMessage] = useState("");
    useEffect(() => setMessage(""), [t]);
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
            setMessage(t("未收到划转回执，请先核对两边的余额。", "No transfer receipt received. Check both balances before retrying."));
        }, 6000);
        return () => window.clearTimeout(timeout);
    }, [pending, receipt]);

    if (!state?.ready) return <p className="csm-empty" role="status">{t("正在读取市财政。", "Reading city treasury…")}</p>;
    if (state.unlimited) return <section className="csm-treasury" aria-label={t("无限金钱投资池", "Unlimited-money investment pool")}>
        <h2>{t("独立投资池", "Independent investment pool")}</h2>
        <p>{t("无限金钱档使用独立投资池。可在「选项 → 城市股市」设置新账户的初始资金。", "Unlimited-money saves use an independent pool. Set starting cash for new accounts under Options → City Stock Market.")}</p>
        <div className="csm-stat-group"><div className="csm-treasury-metric"><span>{t("投资账户可用资金", "Available investment cash")}</span><strong>{money(cash)}</strong></div></div>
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

    const returnableTip = t("可划回金额来自可用现金。持仓要卖出结算后才能划回，旧版赠送本金保留在投资账户。",
        "Only eligible cash can be returned. Sell shares to settle them into cash. Legacy starting funds stay in the investment account.");
    const treasuryWarn = !pending ? (message || (amount && !valid ? t("请输入有效的整数金额。", "Enter a valid whole amount.") : "")) : "";

    return <section className="csm-treasury" aria-label={t("市财政与投资账户", "Treasury and investment account")}>
        <h2>{t("市财政与投资账户", "Treasury and investment account")}</h2>
        <div className="csm-treasury-balances csm-stat-group">
            <div className="csm-treasury-metric"><span>{t("市财政", "City treasury")}</span><strong>{wholeMoney(state.cityCash)}</strong></div>
            <div className="csm-treasury-metric"><span>{t("投资账户可用资金", "Available investment cash")}</span><strong>{money(cash)}</strong></div>
            <div className="csm-treasury-metric">
                <span className="csm-inline-stat">
                    <span>{t("可划回市财政", "Returnable to treasury")}</span>
                    <Tooltip tooltip={returnableTip}><span className="csm-listing-help" role="img" aria-label={returnableTip} tabIndex={0}>?</span></Tooltip>
                </span>
                <strong>{wholeMoney(state.returnable)}</strong>
            </div>
        </div>
        <div className="csm-transfer-grid">
            <div className="csm-transfer-form csm-surface">
                <label className="csm-treasury-field">{t("划转金额（整数）", "Transfer amount (whole currency)")}<input className="csm-input" type="text" inputMode="numeric" maxLength={String(state.max).length} value={amount} disabled={pending !== 0}
                        onChange={event => { setAmount(event.target.value); setMessage(""); }} />
                </label>
                <div className="csm-transfer-presets" role="group" aria-label={t("快捷金额", "Quick amounts")}>
                    {transferPresets.map(preset => <button className="csm-button csm-ghost" key={preset} type="button" aria-pressed={value === preset}
                        disabled={pending !== 0 || preset > Math.max(maxDeposit, maxReturn)}
                        onClick={() => { setAmount(String(preset)); setMessage(""); }}>{wholeMoney(preset)}</button>)}
                </div>
                <div className="csm-treasury-actions">
                    <div>
                        <button className="csm-button csm-button--primary" data-action="deposit" type="button" onClick={() => transfer(true)} disabled={!valid || pending !== 0 || value > maxDeposit}>{t("从国库划入", "Transfer from treasury")}</button>
                        <small>{t("最多 {0}", "Up to {0}", wholeMoney(maxDeposit))}</small>
                    </div>
                    <div>
                        <button className="csm-button csm-button--primary" data-action="return" type="button" onClick={() => transfer(false)} disabled={!valid || pending !== 0 || value > maxReturn}>{t("划回国库", "Return to treasury")}</button>
                        <small>{t("最多 {0}", "Up to {0}", wholeMoney(maxReturn))}</small>
                    </div>
                </div>
                <div className={`csm-status${pending ? " csm-feedback-ok" : treasuryWarn ? " csm-feedback-warn" : ""}`} role="status">
                    {pending ? t("正在划转…", "Transferring…") : treasuryWarn}
                </div>
            </div>
            <div className="csm-transfer-history">
                <section className="csm-account-receipt csm-surface" aria-label={t("最近一次资金划转", "Last transfer")}>
                    <h3>{t("最近一次资金划转", "Last transfer")}</h3>
                    <div role="status">{transferResult || t("本会话尚未划转", "No transfers this session")}</div>
                </section>
                <DividendReceipt dividend={dividend} enabled={dividendsEnabled} />
            </div>
        </div>
    </section>;
}

function DividendReceipt({ dividend, enabled }: { dividend?: DividendResult; enabled: boolean }) {
    const t = useMarketText();
    const status = !dividend ? (enabled ? t("本会话尚未结算", "No settlements this session") : t("月度分红已关闭", "Monthly dividends are off"))
        : dividend.amount > 0 ? (dividend.cashLimited ? t("已入账 · 部分派息受账户上限限制", "Credited · Payment partly limited by cash cap") : t("已入账", "Credited"))
        : dividend.cashLimited ? t("账户已达上限", "Account balance cap reached") : dividend.eligible > 0 ? t("派息低于入账精度", "Payment below the smallest currency unit") : t("无符合条件的持仓", "No eligible holdings");
    return <section className="csm-account-receipt csm-surface" aria-label={t("最近一次分红结算", "Last dividend settlement")}>
        <div className="csm-receipt-head">
            <h3>{t("最近一次分红结算", "Last dividend settlement")}</h3>
            <span className="csm-badge" data-tone={dividend?.cashLimited ? "warning" : dividend && dividend.amount > 0 ? "active" : undefined}>{status}</span>
        </div>
        <div role="status">
            {dividend ? <>
                <small>{t("{0} · 派息 {1} 只", "{0} · {1} stocks paid", labelMonth(t, dividend.month), count(dividend.stocks))}</small>
                <strong>{t("实际到账 {0}", "Credited {0}", money(dividend.amount))}</strong>
            </> : <small>{enabled ? t("跨月后按持仓与有效经营快照结算派息。", "Settles after month rollover using holdings and valid snapshots.") : t("可在模组设置中重新开启月度分红。", "Re-enable monthly dividends in mod settings.")}</small>}
        </div>
    </section>;
}

function PortfolioSummary({ cash, holdings }: { cash: number; holdings: Listing[] }) {
    const t = useMarketText();
    let marketValue = 0;
    let cost = 0;
    for (const listing of holdings) {
        marketValue += listing.price * listing.shares;
        cost += listing.cost;
    }
    const profit = marketValue - cost;

    return (
        <section className="csm-portfolio-summary csm-stat-group" aria-label={t("投资账户概况", "Portfolio summary")}>
            <div><small>{t("总资产", "Total assets")}</small><strong className="csm-net-worth" title={money(cash + marketValue)}>{displayMoney(cash + marketValue)}</strong></div>
            <div><small>{t("持仓市值", "Market value")}</small><strong title={money(marketValue)}>{displayMoney(marketValue)}</strong></div>
            <div><small>{t("浮动盈亏", "Unrealized P/L")}</small><strong className={direction(profit)} title={signedMoney(profit)}>{displayGain(profit)}</strong></div>
        </section>
    );
}

function IndustryCounts({ brands, listed, hint, local = false }: { brands: number; listed: number; hint: string; local?: boolean }) {
    const t = useMarketText();
    return (
        <div className="csm-industry-counts">
            <small>{t("{0} {1} · 上市 {2}", "{0} {1} · Listed {2}", local ? t("经营品牌", "Operating brands") : t("品牌", "Brands"), count(brands), count(listed))}</small>
            <Tooltip tooltip={hint}>
                <span className="csm-listing-help" role="img" aria-label={hint} tabIndex={0}>?</span>
            </Tooltip>
        </div>
    );
}

function IndustryFilter({ industries, selected, value, hint, warehouse, onChange }: { industries: Industry[]; selected: Industry; value: string | null;
    hint: string; warehouse: boolean; onChange: (value: string | null) => void }) {
    const t = useMarketText();
    const { translate } = useLocalization();
    const [expanded, setExpanded] = useState(false);
    const options = expanded ? industries.map(item => ({ ...item, label: productLabel(t, translate, item.product) }))
        .sort((first, second) => first.label.localeCompare(second.label)) : [];

    function select(product: string | null) {
        onChange(product);
        setExpanded(false);
    }

    return (
        <div className="csm-industry" role="group" aria-label={t("细分行业", "Product categories")}>
            <div className="csm-industry-toolbar">
                <button type="button" className="csm-industry-toggle csm-button csm-ghost csm-ghost-outlined" aria-label={t("选择细分品类", "Choose a product category")} aria-expanded={expanded} onClick={() => setExpanded(open => !open)}>
                    <span>{value === null ? t("全部品类", "All categories") : productLabel(t, translate, selected.product)}</span><i aria-hidden="true" />
                </button>
                {!warehouse && <IndustryCounts brands={selected.localBrands} listed={selected.listedBrands}
                    hint={t("{0} 经营品牌包含本板块内的兼营品牌。", "{0} Operating brands include secondary businesses in this sector.", hint)} local />}
            </div>
            {!warehouse && <small>{t("营业点 {0} · 在岗 {1}", "Locations {0} · Staff {1}", count(selected.locations), count(selected.workers))}</small>}
            {expanded && <div className="csm-industry-options">
                <button className="csm-button csm-industry-option" type="button" aria-pressed={value === null} onClick={() => select(null)}>{t("全部品类", "All categories")}</button>
                {options.map(item => <button className="csm-button csm-industry-option" key={item.product} type="button" aria-pressed={item.product === value} onClick={() => select(item.product)}>
                    <span>{item.label}</span><small>{warehouse ? t("仓储点 {0}", "Warehouses {0}", count(item.locations)) : t("上市 {0} / 经营品牌 {1}", "Listed {0} / Operating brands {1}", count(item.listedBrands), count(item.localBrands))}</small>
                </button>)}
            </div>}
        </div>
    );
}

function WarehouseOverview({ industry }: { industry?: Industry }) {
    const t = useMarketText();
    return <section className="csm-resource-overview csm-warehouse-overview csm-surface" aria-label={t("仓储经营概览", "Warehouse overview")}>
        <h2>{t("仓储不上市", "Warehouses are not listed")}</h2>
        <p>{t("在左侧选择细分资源，查看全市供需及本地仓储点分布。", "Choose a product on the left to view city supply, demand and local warehouses.")}</p>
        {industry && <div className="csm-fundamentals csm-stat-group" aria-label={t("本地仓储统计", "Local warehouse data")}>
            <div><small>{t("本地仓储点", "Local warehouses")}</small><strong>{count(industry.locations)}</strong></div>
            <div><small>{t("经营品牌", "Operating brands")}</small><strong>{count(industry.localBrands)}</strong></div>
            <div><small>{t("在岗", "Staff")}</small><strong>{count(industry.workers)}</strong></div>
        </div>}
    </section>;
}

function ResourceOverview({ product, data }: { product: string; data?: Production }) {
    const t = useMarketText();
    const { translate } = useLocalization();
    const name = productLabel(t, translate, product);
    if (!data) return <div className="csm-resource-overview csm-surface"><small>{t("{0} · 原版生产数据暂不可用", "{0} · Game production data unavailable", name)}</small></div>;

    const balance = data.production - data.consumption;
    const fields = [
        { label: t("产量", "Production"), value: data.production }, { label: t("产能", "Capacity"), value: data.capacity },
        { label: t("消耗", "Consumption"), value: data.consumption }, { label: balance < 0 ? t("短缺", "Shortfall") : t("盈余", "Surplus"), value: Math.abs(balance) }
    ];
    const unit = data.weighted ? Unit.Weight : Unit.IntegerRounded;
    return <div className="csm-resource-overview csm-surface">
        <small>{t("{0} · 全市生产数据", "{0} · City production data", name)}</small>
        <div className="csm-fundamentals csm-stat-group">
            {fields.map(field => <div key={field.label}><small>{field.label}</small><strong><LocalizedNumber value={field.value} unit={unit} /></strong></div>)}
        </div>
    </div>;
}

function PositionMetrics({ listing }: { listing: Listing }) {
    const t = useMarketText();
    const marketValue = listing.price * listing.shares;
    const profit = marketValue - listing.cost;
    const averageCost = money(Math.round(listing.cost / listing.shares));

    return (
        <>
            <div className="csm-holding-metric csm-number" title={t("市值 {0} · 成本均价 {1}", "Market value {0} · Average cost {1}", money(marketValue), averageCost)}>
                <span>{displayMoney(marketValue)}</span><small>{averageCost}</small>
            </div>
            <div className={`csm-holding-metric ${direction(profit)} csm-number`} title={signedMoney(profit)}>
                <span>{displayGain(profit)}</span><small>{positionReturn(profit, listing.cost)}</small>
            </div>
        </>
    );
}

function BusinessBreakdown({ main, business, expanded, toggle }: {
    main: number; business: BusinessMix; expanded: boolean; toggle: () => void;
}) {
    const t = useMarketText();
    const sectors = useMemo(() => marketSectors(t), [t]);
    const other = business.shares.map((share, index) => ({ share, index }))
        .filter(item => item.index !== main && item.share > 0)
        .sort((first, second) => second.share - first.share);
    const rate = (value: number) => `${Math.round(value * 100)}%`;
    const lines = other.map(item => `${sectors[item.index].name} ${rate(item.share)}`);
    return <div className="csm-business-mix" aria-label={t("业务构成", "Business mix")}>
        <span>{t("主营 {0}{1}{2}", "Main business {0}{1}{2}", rate(business.shares[main]), lines.length ? t(" · 兼营 {0}", " · Secondary {0}", lines.join(" · ")) : "", business.byLocations ? t("（按营业点）", " (by location)") : "")}</span>
        <button type="button" className="csm-business-toggle csm-button csm-ghost" aria-expanded={expanded} onClick={toggle}>{t("细分构成", "Breakdown")}<i aria-hidden="true" /></button>
    </div>;
}

function CompanyDetail({ listing, bars, business, aliasLimit, hint, locate, locatePending, locateFailed, manage }: {
    listing: Listing; bars: PriceBar[]; business?: BusinessMix; aliasLimit: number; hint: ValuationHint; locate: () => void; locatePending: boolean; locateFailed: boolean; manage: () => void;
}) {
    const t = useMarketText();
    const sectors = useMemo(() => marketSectors(t), [t]);
    const { translate } = useLocalization();
    const [businessOpen, setBusinessOpen] = useState(false);
    const [monthly, setMonthly] = useState(false);
    const [editingAlias, setEditingAlias] = useState(false);
    const [aliasDraft, setAliasDraft] = useState("");
    const tradingStatus = listingStatusLabel(t, listing);
    const movement = barChange(listing);
    const sector = sectors[listing.sector];
    const classification = listing.product ? `${sector.name} · ${productLabel(t, translate, listing.product)}` : sector.name;
    const profit = listing.reports ? wholeMoney(listing.profit) : t("暂无数据", "No data");
    const emptyChart = listing.open > 0 ? t("读取走势…", "Loading chart…") : listing.active ? t("等待首个市场报价", "Waiting for the first quote") : tradingStatus;
    const valueLabel = hint === ValuationHint.None ? t("原版营收样本", "Daily Revenue")
        : hint === ValuationHint.Band ? t("估值评级", "Valuation") : t("参考估值", "Fair value");
    const value = hint === ValuationHint.None ? (listing.income === undefined ? "—" : displayWholeMoney(listing.income))
        : hint === ValuationHint.Band ? (listing.valuationBand === undefined ? "—" : listing.valuationBand < 0
            ? t("偏低", "Undervalued") : listing.valuationBand > 0 ? t("偏高", "Overvalued") : t("合理", "Fair"))
            : listing.fairPrice === undefined ? "—" : money(listing.fairPrice);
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
                    </div>
                    {listing.alias && listing.gameName !== listing.name && <small className="csm-game-name">{listing.gameName}</small>}
                    <div className="csm-company-context">
                        <div className="csm-sector"><i className="csm-dot" style={{ backgroundColor: sector.color }} />{classification}</div>
                        <div className="csm-company-actions">
                            <button className="csm-button csm-ghost" type="button" aria-expanded={editingAlias} onClick={() => { setAliasDraft(listing.alias ?? ""); setEditingAlias(open => !open); }}>{t("修改名称", "Rename")}</button>
                            <button className="csm-button csm-ghost" type="button" onClick={locate} disabled={locatePending}>{t("地图定位", "Locate")}</button>
                            <button className="csm-button csm-ghost" type="button" onClick={manage}>{t("管理企业", "Manage company")}</button>
                        </div>
                    </div>
                    {business && <BusinessBreakdown main={listing.sector} business={business} expanded={businessOpen}
                        toggle={() => setBusinessOpen(open => !open)} />}
                    {locateFailed && <small className="csm-location-status">{t("暂无可定位的营业点", "No locations available")}</small>}
                    {editingAlias && <div className="csm-alias-form" role="group" aria-label={t("修改公司别名", "Change company alias")}>
                        <input className="csm-input" type="text" aria-label={t("公司别名", "Company alias")} placeholder={listing.name} maxLength={aliasLimit}
                            value={aliasDraft} onChange={event => setAliasDraft(event.target.value)} />
                        <button className="csm-button--primary csm-button" type="button" onClick={() => saveAlias(aliasDraft.trim())}>{t("保存", "Save")}</button>
                        <button className="csm-button" type="button" onClick={() => saveAlias("")}>{t("恢复游戏名称", "Restore game name")}</button>
                    </div>}
                </div>
                <div className="csm-quote"><strong>{listing.open > 0 ? money(listing.price) : "—"}</strong>
                    <span className={listing.active ? direction(movement) : "csm-badge"} data-tone={listing.status === ListingStatus.Halted ? "warning" : undefined}>{listing.active ? t("{0} 周期涨跌", "{0} this period", percent(movement)) : tradingStatus}</span>
                </div>
            </div>
            {business && businessOpen && <BusinessChart listingId={listing.id} main={listing.sector} sectors={sectors} />}
            {monthly ? <MonthlyStockChart id={listing.id} format={money} controls={timeRange} />
                : <PriceChart history={bars} emptyText={emptyChart} controls={timeRange} />}
            <div className="csm-company-metrics csm-surface">
                <div className="csm-fundamentals csm-stat-group" aria-label={t("经营指标", "Business metrics")}>
                    <div><small>{t("本地营业点", "Local locations")}</small><strong>{count(listing.locations)}</strong></div>
                    <div><small>{t("在岗 / 岗位", "Staff / Jobs")}</small><strong>{`${count(listing.workers)}\u00a0/\u00a0${count(listing.capacity)}`}</strong></div>
                    <div><small>{t("原版利润样本", "Game profit sample")}</small><strong title={profit}>{listing.reports ? compactCurrency(listing.profit) ?? profit : profit}</strong></div>
                    <div><small>{valueLabel}</small><strong>{value}</strong></div>
                </div>
                {listing.active && <ValuationFactors hint={hint} estimate={listing.valuation} dividendRate={listing.monthlyDividendRate} />}
            </div>
        </>
    );
}

function ValuationFactors({ hint, estimate, dividendRate }: { hint: ValuationHint; estimate?: ValuationEstimate; dividendRate?: number }) {
    const t = useMarketText();
    if (!estimate) return <div className="csm-valuation">{t("缺少有效利润样本", "No valid profit sample")}</div>;

    const { locationChange, workerChange, utilization, margin, taxRate, neutralTaxRate, taxAdjustment } = estimate;
    const signedCount = (value: number) => value > 0 ? `+${count(value)}` : count(value);
    const taxEffect = Number(((taxAdjustment ?? 0) * 100).toFixed(2));
    const rate = `${Number(taxRate.toFixed(2))}%`;
    const taxHint = t("税率因子以 {0}% 为中性税率，表示税率在参考估值公式中的直接影响。利润样本单独计入，参考估值受价格上下限约束。", "The factor measures the direct effect of tax on fair value relative to the neutral rate of {0}%. Profit is counted separately. Fair value is subject to the price limits.", neutralTaxRate ?? 10);
    const employment = utilization === undefined ? t("在岗率 —", "Staffing —") : t("在岗率 {0}%", "Staffing {0}%", Math.round(utilization * 100));
    const employmentChange = workerChange ? t("（在岗 {0}）", " (staff {0})", signedCount(workerChange)) : "";
    const marginBound = margin <= -1 ? "≤" : margin >= 1 ? "≥" : "";
    const taxLabel = taxAdjustment === 0 ? t("中性", "Neutral") : t("因子 {0}", "Factor {0}", percent(taxEffect));

    const label = hint === ValuationHint.None ? t("经营摘要", "Fundamentals") : t("估值依据", "Valuation factors");
    return (
        <div className="csm-valuation" role="group" aria-label={label}>
            <span>{label}</span>
            <span className="csm-valuation-factor csm-badge">
                {locationChange === undefined ? t("增长待对比", "Growth comparison pending") : locationChange === 0 ? t("营业点持平", "Locations unchanged") : t("营业点 {0}", "Locations {0}", signedCount(locationChange))}
            </span>
            <span className="csm-valuation-factor csm-badge">{`${employment}${employmentChange}`}</span>
            <span className="csm-valuation-factor csm-badge">{t("利润率 {0}{1}%", "Margin {0}{1}%", marginBound, Number((margin * 100).toFixed(1)))}</span>
            {taxAdjustment !== undefined ? <Tooltip tooltip={taxHint}>
                <span className="csm-valuation-factor csm-badge">{t("税率 {0}（{1}）", "Tax {0} ({1})", rate, taxLabel)}</span>
            </Tooltip> : <span className="csm-valuation-factor csm-badge">{t("税率 {0}", "Tax {0}", rate)}</span>}
            {dividendRate !== undefined && <span className="csm-valuation-factor csm-badge"
                title={t("跨月后按首份有效经营快照与当时的持仓派息。", "Dividends use the first valid business snapshot and the holdings at settlement after the month changes.")}>{dividendRate > 0 ? t("预计月息 {0}%", "Est. monthly yield {0}%", dividendRate.toFixed(2)) : t("暂无分红资格", "Not eligible for dividends")}</span>}
        </div>
    );
}

type OrderTicketProps = Pick<Snapshot, "cash" | "cashLimit" | "commissionBasisPoints" | "orderLimit" | "positionLimit" | "liquidationRecoveryPercent">
    & { listing?: Listing; atListingLimit: boolean };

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

function OrderTicket({ listing, cash, cashLimit, commissionBasisPoints, orderLimit, positionLimit,
    liquidationRecoveryPercent = 80, atListingLimit }: OrderTicketProps) {
    const t = useMarketText();
    const [manualQuantity, setManualQuantity] = useState("1");
    const [allocation, setAllocation] = useState<Allocation | null>(null);
    const [buy, setBuy] = useState(true);
    const [pending, setPending] = useState<{ request: string; company: string } | null>(null);
    const pendingRef = useRef("");
    const [feedback, setFeedback] = useState("");
    useEffect(() => setFeedback(""), [t]);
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
            setFeedback(t("{0} 未收到回执，请核对持仓和余额后再下单。", "No receipt for {0}. Check holdings and cash before ordering again.", pending.company));
        }, 6000);
        return () => window.clearTimeout(timeout);
    }, [pending, receipt]);

    const receiptText = pending ? t("{0} 订单已提交，等待回执。", "{0} order submitted. Waiting for receipt.", pending.company) : feedback;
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
    const quantityProblem = valid ? "" : allocation === null ? t("请输入 1 至 {0} 股。", "Enter 1 to {0} shares.", count(orderLimit)) : t("当前比例不足 1 股。", "Allocation buys less than one share.");
    const problem = getOrderProblem(t, stock, buy, shares, quantityProblem, settlement, buy ? cash : cashLimit - cash, remainingCapacity);
    const profit = stock.price * stock.shares - stock.cost;
    const allocationNote = stock.active && shares > 0 && requestedShares > capacity
        ? capacity === orderLimit ? t("单笔最多 {0} 股。", "Maximum {0} shares per order.", count(orderLimit)) : t("受持仓上限限制，本次最多买入 {0} 股。", "Position limit allows up to {0} more shares.", count(capacity))
        : "";

    function changeSide(nextBuy: boolean) {
        if (nextBuy === buy) return;
        setBuy(nextBuy);
        setAllocation(null);
        setFeedback("");
    }


    function submit(action: "B" | "S" | "L", quantity: number) {
        if (pendingRef.current) return;
        const request = `${action}:${Date.now() * 1000 + ++orderSequence % 1000}:${commissionBasisPoints}`
            + (action === "L" ? `:${liquidationRecoveryPercent}` : "");
        pendingRef.current = request;
        setPending({ request, company: stock.name });
        setFeedback("");
        trigger(marketGroup, action === "L" ? "liquidateHalted" : "trade", stock.id, quantity, stock.price, request);
    }

    function placeOrder() {
        if (!problem) submit(buy ? "B" : "S", shares);
    }

    if (stock.delistingWarning && stock.shares > 0 && stock.price > 0 && stock.status === ListingStatus.Halted) {
        const unitPrice = Math.max(1, Math.floor((stock.price * liquidationRecoveryPercent + 50) / 100));
        const notional = unitPrice * stock.shares;
        const fee = commissionFor(notional, commissionBasisPoints);
        const proceeds = notional - fee;
        const change = proceeds - stock.cost;
        const unavailable = proceeds > cashLimit - cash;
        return <section className="csm-ticket" aria-label={t("场外清算", "Position liquidation")}>
            <div className="csm-position">
                <strong>{t("场外清算", "Position liquidation")}</strong>
                <span>{t("残值 {0}%", "Recovery {0}%", liquidationRecoveryPercent)}</span>
                <span>{t("{0} 股 · 每股 {1}", "{0} shares · {1} each", count(stock.shares), money(unitPrice))}</span>
            </div>
            <div className="csm-order">
                <div className="csm-order-total">
                    <small>{t("预计到账 {0} · 佣金 {1}", "Est. proceeds {0} · Fee {1}", money(proceeds), money(fee))}</small>
                    <small className={direction(change)}>{t("清算盈亏 {0}", "P/L on liquidation {0}", signedMoney(change))}</small>
                </div>
                <button className="csm-submit csm-button csm-button--primary" data-action="liquidate" type="button" disabled={Boolean(pending) || unavailable}
                    onClick={() => submit("L", stock.shares)}>{t("确认清算全部持仓", "Confirm full liquidation")}</button>
            </div>
            <div className="csm-status" role="status">{receiptText || (unavailable
                ? t("清算会超过投资账户现金上限。", "Liquidation would exceed the investment account cash cap.")
                : t("也可以继续持有，等待品牌重新营业。", "You can keep holding and wait for the brand to reopen."))}</div>
            {atListingLimit && stock.exemptFromSlots && <small>{t("账本已达 60 只硬上限，清算可释放一个名额。", "The 60-stock book is full. Liquidation frees one slot.")}</small>}
        </section>;
    }

    if (stock.status === ListingStatus.Halted && stock.shares > 0) {
        const reason = stock.haltReview === HaltReview.MissingBrand
            ? t("品牌资料未加载，暂时无法确认是否已离城。", "The brand data is unavailable. Its departure cannot be confirmed yet.")
            : stock.haltReview === HaltReview.LocalCompany
                ? t("城内仍有该品牌的企业实体，可能在换址或离场，清算计时尚未开始。", "A local company entity still exists. It may be moving or closing. The countdown has not started.")
                : stock.haltReview === HaltReview.ConfirmingAbsence && stock.remainingClearanceSamples != null
                    ? t("正在确认品牌离城，还需 {0} 轮有效采样。", "Confirming the brand's departure. {0} valid samples remaining.", stock.remainingClearanceSamples)
                    : t("等待有效经营采样，确认品牌离城后开始计时。", "Waiting for a valid business sample to confirm departure before starting the countdown.");
        return <section className="csm-ticket" aria-label={t("场外清算", "Position liquidation")}>
            <div className="csm-position">
                <strong className="csm-badge" data-tone="warning">{t("场外清算暂未开放", "Liquidation not yet available")}</strong>
                <span>{t("持有 {0} 股", "Holding {0} shares", count(stock.shares))}</span>
            </div>
            <div className="csm-status">{reason}</div>
            <div className="csm-status">{t("达到退市预警后，可自行确认折价清算全部持仓，也可等待复牌。", "Once a delisting warning appears, you can liquidate the entire position at a discount or wait for trading to resume.")}</div>
            {receiptText && <div className="csm-status" role="status">{receiptText}</div>}
        </section>;
    }

    return (
        <div className="csm-ticket">
            <div className="csm-position"><strong>{t("交易", "Trade")}</strong><span>{t("持有 ", "Holding ")}{count(stock.shares)}{t(" 股", " shares")}</span>
                {stock.shares > 0 && <><span>{t("均价 ", "Avg. cost ")}{money(Math.round(stock.cost / stock.shares))}</span><span className={direction(profit)} title={signedMoney(profit)}>{t("浮动盈亏 ", "Unrealized P/L ")}{displayGain(profit)}</span></>}
            </div>
            <div className="csm-order">
                <div className="csm-order-side csm-segmented">
                    <button className="csm-button csm-segment" data-side="buy" type="button" aria-pressed={buy} disabled={Boolean(pending)} onClick={() => changeSide(true)}>{t("买入", "Buy")}</button>
                    <button className="csm-button csm-segment" data-side="sell" type="button" aria-pressed={!buy} disabled={Boolean(pending)} onClick={() => changeSide(false)}>{t("卖出", "Sell")}</button>
                </div>
                <label>{t("股数", "Shares")}<input className="csm-input" type="text" inputMode="numeric" maxLength={String(orderLimit).length} value={quantity}
                    disabled={Boolean(pending)} onChange={event => {
                        setManualQuantity(event.target.value);
                        setAllocation(null);
                        setFeedback("");
                    }} /></label>
                <div className="csm-order-total">
                    <div className="csm-order-total-line">
                        <small>{buy ? t("预计支出", "Est. total cost") : t("预计到账", "Est. proceeds")}</small>
                        <strong>{valid && stock.active ? money(settlement) : "—"}</strong>
                    </div>
                    {valid && stock.active && <small className="csm-order-fee">{`${buy ? t("含佣金", "Incl. fee") : t("扣佣金", "Less fee")}\u00a0${money(commission)}`}</small>}
                </div>
                <button className="csm-submit csm-button csm-button--primary" data-action={buy ? "buy" : "sell"} type="button" disabled={Boolean(problem || pending)} onClick={placeOrder}>{pending ? t("等待回执", "Waiting for receipt") : t("确认{0}", "Confirm {0}", buy ? t("买入", "Buy") : t("卖出", "Sell"))}</button>
            </div>
            <div className="csm-allocations" role="group" aria-label={buy ? t("按可用资金买入", "Buy with available cash") : t("按当前持仓卖出", "Sell current holdings")}>
                {allocations.map(value => <button className="csm-button csm-ghost" key={value} type="button" aria-pressed={allocation === value} disabled={Boolean(pending) || !stock.active}
                    onClick={() => { setAllocation(value); setFeedback(""); }}>{value === 100 ? t("全仓", "All") : `${value}%`}</button>)}
                {allocationNote && <small>{allocationNote}</small>}
            </div>
            <div className="csm-order-feedback" role="status">
                {receiptText ? <div className="csm-feedback-ok">{receiptText}</div>
                    : problem ? <div className="csm-feedback-warn">{problem}</div> : null}
                {receiptText && problem && <div className="csm-feedback-warn">{problem}</div>}
            </div>
        </div>
    );
}

function getOrderProblem(t: MarketText, listing: Listing, buy: boolean, shares: number, quantityProblem: string, settlement: number, available: number, remainingCapacity: number) {
    if (!listing.active) return listing.status === ListingStatus.Halted ? t("这只股票当前暂停交易。", "This stock is halted.") : t("等到有效利润样本后开放交易。", "Trading opens once valid profit data arrives.");
    if (buy && (remainingCapacity <= 0 || shares > remainingCapacity)) return t("超过单只股票的持仓上限。", "Position limit reached for this stock.");
    if (quantityProblem) return quantityProblem;
    if (!buy && shares > listing.shares) return t("可卖出的股数不足。", "You do not have enough shares to sell.");
    if (settlement > available) return buy ? t("含佣金后的可用资金不足。", "Available cash is too low after fees.") : t("卖出后会超过投资账户现金上限。", "Sale proceeds would exceed the account cash cap.");
    return "";
}

function PriceChart({ history, emptyText, controls }: { history: PriceBar[]; emptyText: string; controls: React.ReactNode }) {
    const t = useMarketText();
    const [hover, setHover] = useState<number | null>(null);
    const current = history[hover ?? history.length - 1] ?? history[history.length - 1];
    if (!current) return <div className="csm-chart">
        <div className="csm-chart-head csm-history-head"><strong>{t("价格走势", "Price history")}</strong>{controls}</div>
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
        <figure className="csm-chart" onMouseLeave={() => setHover(null)} aria-label={t("模拟股价蜡烛图", "Simulated stock candlestick chart")}>
            <div className="csm-chart-head csm-history-head"><strong>{t("价格走势", "Price history")}</strong>{controls}</div>
            <div className="csm-ohlc"><span>{t("开 {0}", "O {0}", money(open))}</span><span>{t("高 {0}", "H {0}", money(peak))}</span>
                    <span>{t("低 {0}", "L {0}", money(trough))}</span><span className={direction(close - open)}>{t("收 {0}", "C {0}", money(close))}</span></div>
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
            <figcaption><span>{t("近 {0} 个周期", "Last {0} periods", history.length)}</span><span>{t("最右侧为当前周期", "Current period on the right")}</span></figcaption>
        </figure>
    );
}

const register: ModRegistrar = registry => {
    const panelClass = registry.registry?.get(`${selectedInfoPath}/selected-info-panel.module.scss`)?.classes?.selectedInfoPanel?.split(" ")[0];
    const actionsClass = registry.registry?.get(`${selectedInfoPath}/selected-info-sections/shared-sections/actions-section/actions-section.module.scss`)?.classes?.actionsSection?.split(" ")[0];
    companyActionsSelector = panelClass && actionsClass ? `.${panelClass} .${actionsClass}` : "";
    registry.append("GameTopLeft", MarketEntry);
};

export const hasCSS = true;
export default register;
